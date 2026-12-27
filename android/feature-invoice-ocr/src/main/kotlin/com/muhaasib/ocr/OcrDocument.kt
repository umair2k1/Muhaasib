package com.muhaasib.ocr

/**
 * Geometry-preserving representation of an OCR document extracted on-device.
 * Keeps pixel bounding boxes for every word/span so table headers and body columns
 * can be reconstructed accurately even across warped photos, multi-column ERP bills,
 * and dot-matrix printouts.
 *
 * Pure Kotlin (no Android framework imports) for deterministic JVM unit testing.
 */
data class OcrBox(
    val left: Int,
    val top: Int,
    val right: Int,
    val bottom: Int,
) {
    val width: Int get() = (right - left).coerceAtLeast(0)
    val height: Int get() = (bottom - top).coerceAtLeast(0)
    val centerX: Int get() = (left + right) / 2
    val centerY: Int get() = (top + bottom) / 2
}

data class OcrSpan(
    val text: String,
    val box: OcrBox,
)

data class OcrRow(
    val spans: List<OcrSpan>,
    val top: Int,
    val bottom: Int,
    val centerY: Int,
) {
    val text: String
        get() = spans.joinToString(" ") { it.text }.trim()

    val height: Int
        get() = (bottom - top).coerceAtLeast(1)

    fun textInXRange(minX: Int, maxX: Int): String =
        spans
            .filter { it.box.centerX in minX until maxX }
            .joinToString(" ") { it.text }
            .trim()
}

data class OcrPage(
    val width: Int,
    val height: Int,
    val spans: List<OcrSpan>,
) {
    val rows: List<OcrRow> by lazy { OcrLayout.clusterRows(spans) }
}

data class OcrDocument(
    val pages: List<OcrPage>,
    val rawText: String,
) {
    val allRows: List<OcrRow> by lazy { pages.flatMap { it.rows } }
}

object OcrLayout {

    /**
     * Groups bounding-boxed spans into horizontal visual rows ordered top-to-bottom,
     * with spans inside each row ordered left-to-right.
     *
     * Uses vertical overlap and a median-height-relative center threshold so gentle
     * camera tilt does not shatter one invoice line into multiple rows.
     */
    fun clusterRows(spans: List<OcrSpan>): List<OcrRow> {
        val cleaned = spans
            .mapNotNull { span ->
                val t = span.text.trim().replace(Regex("""\s+"""), " ")
                if (t.isEmpty()) null else span.copy(text = t)
            }
            .sortedWith(compareBy({ it.box.centerY }, { it.box.left }))

        if (cleaned.isEmpty()) return emptyList()

        val heights = cleaned.map { it.box.height.coerceAtLeast(1) }.sorted()
        val medianHeight = heights[heights.size / 2].coerceAtLeast(8)
        val centerThreshold = (medianHeight * 55) / 100

        val groups = mutableListOf<MutableList<OcrSpan>>()
        for (span in cleaned) {
            var bestGroup: MutableList<OcrSpan>? = null
            var bestDelta = Int.MAX_VALUE

            // Search recent rows (spans are sorted by centerY).
            val startIdx = (groups.size - 8).coerceAtLeast(0)
            for (idx in startIdx until groups.size) {
                val group = groups[idx]
                // Compare against the nearest-X span when available to tolerate mild skew.
                val reference = group.minByOrNull { kotlin.math.abs(it.box.centerX - span.box.centerX) }
                    ?: group.last()
                val refCenter = reference.box.centerY
                val avgCenter = group.sumOf { it.box.centerY } / group.size
                val delta = minOf(
                    kotlin.math.abs(span.box.centerY - avgCenter),
                    kotlin.math.abs(span.box.centerY - refCenter),
                )
                val overlap = minOf(span.box.bottom, reference.box.bottom) - maxOf(span.box.top, reference.box.top)
                val minH = minOf(span.box.height, reference.box.height).coerceAtLeast(1)
                val sufficientOverlap = overlap > 0 && (overlap * 100) / minH >= 40

                if ((delta <= centerThreshold || sufficientOverlap) && delta < bestDelta) {
                    bestDelta = delta
                    bestGroup = group
                }
            }

            if (bestGroup != null) {
                bestGroup.add(span)
            } else {
                groups.add(mutableListOf(span))
            }
        }

        return groups
            .map { group ->
                val sorted = group.sortedBy { it.box.left }
                val top = sorted.minOf { it.box.top }
                val bottom = sorted.maxOf { it.box.bottom }
                val center = sorted.sumOf { it.box.centerY } / sorted.size
                OcrRow(spans = sorted, top = top, bottom = bottom, centerY = center)
            }
            .sortedBy { it.centerY }
    }

    /**
     * Merges adjacent spans within a row whose horizontal gap is small relative to the row height
     * (useful when ML Kit emits word-level elements inside a multi-word header like "Rate w/o Gst").
     */
    fun mergeAdjacentSpans(row: OcrRow, maxGapHeightPercent: Int = 85): List<OcrSpan> {
        if (row.spans.size <= 1) return row.spans
        val maxGap = (row.height * maxGapHeightPercent) / 100
        val merged = mutableListOf<OcrSpan>()
        var current = row.spans.first()
        for (i in 1 until row.spans.size) {
            val next = row.spans[i]
            val gap = next.box.left - current.box.right
            if (gap <= maxGap) {
                current = OcrSpan(
                    text = "${current.text} ${next.text}".trim(),
                    box = OcrBox(
                        left = minOf(current.box.left, next.box.left),
                        top = minOf(current.box.top, next.box.top),
                        right = maxOf(current.box.right, next.box.right),
                        bottom = maxOf(current.box.bottom, next.box.bottom),
                    ),
                )
            } else {
                merged.add(current)
                current = next
            }
        }
        merged.add(current)
        return merged
    }
}
