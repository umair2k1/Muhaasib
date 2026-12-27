package com.muhaasib.ocr

/**
 * Detects column header bands on printed supplier invoices across Tally, Marg, Busy,
 * Vyapar, Bajaj/DMS, and simple cash/credit memos/estimates.
 * Handles 1-row and 2-row wrapped headers (e.g. `Rate` + `(Incl. of Tax)`, `Trade` + `Disc.`).
 */
enum class ColumnRole {
    SR_NO,
    DESCRIPTION,
    HSN,
    GST_RATE,
    QTY_NET,
    QTY,
    UNIT,
    PACK,
    MRP,
    DEALER_PRICE,
    RATE_INCL,
    RATE,
    TRADE_DISC,
    SPECIAL_DISC,
    OTHER_DISC,
    SCH_DISC,
    SCH_VAL,
    CASH_DISC,
    DISC,
    TAXABLE_AMOUNT,
    TOTAL_TAX,
    AMOUNT,
}

data class ColumnBand(
    val role: ColumnRole,
    val label: String,
    val left: Int,
    val right: Int,
    val centerX: Int,
)

data class DetectedTableGrid(
    val headerRowStartIndex: Int,
    val headerRowEndIndex: Int,
    val bands: List<ColumnBand>,
) {
    fun hasRole(role: ColumnRole): Boolean = bands.any { it.role == role }

    fun bandFor(role: ColumnRole): ColumnBand? = bands.firstOrNull { it.role == role }

    /**
     * Splits a body row's spans into a map of [ColumnRole] -> concatenated text.
     * Uses horizontal center overlap against the midpoint-bounded [bands].
     */
    fun sliceRow(row: OcrRow): Map<ColumnRole, String> {
        if (bands.isEmpty()) return emptyMap()
        val buckets = linkedMapOf<ColumnRole, MutableList<OcrSpan>>()
        for (span in row.spans) {
            val role = assignRole(span) ?: continue
            buckets.getOrPut(role) { mutableListOf() }.add(span)
        }
        return buckets.mapValues { (_, list) ->
            list.sortedBy { it.box.left }.joinToString(" ") { it.text }.trim()
        }
    }

    /**
     * Splits a body row into per-role span lists (preserving order for embedded values like `4.625 KG`).
     */
    fun sliceRowSpans(row: OcrRow): Map<ColumnRole, List<OcrSpan>> {
        if (bands.isEmpty()) return emptyMap()
        val buckets = linkedMapOf<ColumnRole, MutableList<OcrSpan>>()
        for (span in row.spans) {
            val role = assignRole(span) ?: continue
            buckets.getOrPut(role) { mutableListOf() }.add(span)
        }
        return buckets.mapValues { (_, list) -> list.sortedBy { it.box.left } }
    }

    private fun assignRole(span: OcrSpan): ColumnRole? {
        val cx = span.box.centerX
        // Direct containment first.
        bands.firstOrNull { cx >= it.left && cx < it.right }?.let { return it.role }

        // Fallback: max horizontal overlap.
        var bestBand: ColumnBand? = null
        var bestOverlap = 0
        for (band in bands) {
            val overlap = minOf(span.box.right, band.right) - maxOf(span.box.left, band.left)
            if (overlap > bestOverlap) {
                bestOverlap = overlap
                bestBand = band
            }
        }
        if (bestBand != null) return bestBand.role

        // Final nearest-band fallback.
        return bands.minByOrNull { kotlin.math.abs(it.centerX - cx) }?.role
    }
}

object HeaderColumnGrid {

    private data class RawHeaderCol(
        val role: ColumnRole,
        val label: String,
        val box: OcrBox,
    )

    private val headerStartKeywords = setOf(
        "description", "particulars", "product", "item", "goods",
        "hsn", "qty", "quantity", "rate", "price", "amount", "amt",
        "srno", "sr", "sl", "sno", "sn", "pack", "mrp", "disc", "dis",
    )

    private val wrappedHeaderContinuationKeywords = listOf(
        "incl", "tax", "disc", "val", "net", "no", "no.", "of", "code", "sac", "amt",
        "amount", "gst", "rate", "%", "name", "goods", "wt", "weight", "unit",
    )

    private val stopBeforeHeaderKeywords = listOf(
        "invoice no", "gstin", "buyer", "party", "place of supply", "balance:",
        "grand total", "sub total", "total:", "hsn summary", "bank name", "terms",
    )

    fun detect(rows: List<OcrRow>): DetectedTableGrid? {
        var bestGrid: DetectedTableGrid? = null
        var bestScore = 0

        for (i in rows.indices) {
            val row = rows[i]
            val lower = row.text.lowercase()
            if (row.spans.size < 3) continue
            if (lower.contains("hsn/sac") && lower.contains("taxable value")) continue // bottom HSN summary table
            if (lower.contains("gst summary")) continue

            val tokenHits = tokenizeHeaderWords(lower).count { it in headerStartKeywords }
            if (tokenHits < 3) continue
            if (stopBeforeHeaderKeywords.any { lower.contains(it) } && tokenHits < 4) continue

            // Check if the immediately following row is a wrapped second header line (e.g. `(Incl. of Tax)`, `Disc.`).
            val endIndex = if (i + 1 < rows.size && isWrappedHeaderContinuation(row, rows[i + 1])) {
                i + 1
            } else {
                i
            }

            val mergedCells = buildHeaderCells(rows.subList(i, endIndex + 1))
            val mapped = mapCellsToRoles(mergedCells)
            val score = scoreHeader(mapped)
            if (score > bestScore && isValidTableHeader(mapped)) {
                bestScore = score
                bestGrid = DetectedTableGrid(
                    headerRowStartIndex = i,
                    headerRowEndIndex = endIndex,
                    bands = buildBands(mapped, rows.subList(i, endIndex + 1)),
                )
            }
        }
        return bestGrid
    }

    private fun isWrappedHeaderContinuation(headerRow: OcrRow, nextRow: OcrRow): Boolean {
        val gap = nextRow.top - headerRow.bottom
        if (gap > headerRow.height * 2) return false
        val lower = nextRow.text.lowercase()
        // A body line starts with a serial number and has numbers like prices/quantities.
        val hasDecimalAmount = Regex("""\b\d+\.\d{2}\b""").containsMatchIn(lower)
        if (hasDecimalAmount) return false
        val hasDigitsOnlyLineNo = Regex("""^\d{1,2}\s+[a-z]{3,}""").containsMatchIn(lower)
        if (hasDigitsOnlyLineNo) return false

        val words = tokenizeHeaderWords(lower)
        if (words.isEmpty()) return false
        val matching = words.count { w -> wrappedHeaderContinuationKeywords.any { k -> w.contains(k) } }
        return matching >= 1 && (matching * 2 >= words.size || lower.contains("incl. of tax") || lower.contains("disc"))
    }

    private fun buildHeaderCells(headerRows: List<OcrRow>): List<OcrSpan> {
        val firstRowCells = OcrLayout.mergeAdjacentSpans(headerRows.first(), maxGapHeightPercent = 70)
            .toMutableList()
        if (headerRows.size == 1) return firstRowCells

        // Attach wrapped second-row tokens to the closest horizontally overlapping first-row cell.
        val secondRowCells = OcrLayout.mergeAdjacentSpans(headerRows[1], maxGapHeightPercent = 70)
        for (sub in secondRowCells) {
            val matchIdx = findBestHeaderAnchorIndex(firstRowCells, sub)
            if (matchIdx != null) {
                val anchor = firstRowCells[matchIdx]
                firstRowCells[matchIdx] = OcrSpan(
                    text = "${anchor.text} ${sub.text}".trim(),
                    box = OcrBox(
                        left = minOf(anchor.box.left, sub.box.left),
                        top = minOf(anchor.box.top, sub.box.top),
                        right = maxOf(anchor.box.right, sub.box.right),
                        bottom = maxOf(anchor.box.bottom, sub.box.bottom),
                    ),
                )
            } else {
                firstRowCells.add(sub)
            }
        }
        return firstRowCells.sortedBy { it.box.left }
    }

    private fun findBestHeaderAnchorIndex(anchors: List<OcrSpan>, sub: OcrSpan): Int? {
        var bestIdx: Int? = null
        var bestOverlap = 0
        for (idx in anchors.indices) {
            val a = anchors[idx].box
            val overlap = minOf(a.right, sub.box.right) - maxOf(a.left, sub.box.left)
            if (overlap > bestOverlap) {
                bestOverlap = overlap
                bestIdx = idx
            }
        }
        if (bestIdx != null) return bestIdx

        // Allow small drift if centerX is close to an anchor.
        val nearest = anchors.indices.minByOrNull { kotlin.math.abs(anchors[it].box.centerX - sub.box.centerX) }
            ?: return null
        val dist = kotlin.math.abs(anchors[nearest].box.centerX - sub.box.centerX)
        return if (dist <= maxOf(anchors[nearest].box.width, sub.box.width)) nearest else null
    }

    private fun mapCellsToRoles(cells: List<OcrSpan>): List<RawHeaderCol> {
        val result = mutableListOf<RawHeaderCol>()
        val usedRoles = mutableSetOf<ColumnRole>()

        for (cell in cells) {
            val role = classifyHeaderLabel(cell.text, usedRoles) ?: continue
            // Avoid duplicating unique roles; keep DISC flexible if needed via specific roles first.
            if (role in usedRoles) continue
            usedRoles.add(role)
            result.add(RawHeaderCol(role = role, label = cell.text, box = cell.box))
        }
        return result.sortedBy { it.box.left }
    }

    internal fun classifyHeaderLabel(rawLabel: String, usedRoles: Set<ColumnRole> = emptySet()): ColumnRole? {
        val norm = rawLabel
            .lowercase()
            .replace(Regex("""[^a-z0-9%./#]+"""), " ")
            .trim()
        if (norm.isEmpty()) return null

        return when {
            norm == "#" || norm == "..n." || norm == ".n." || norm == "n." || norm == "n" ||
                norm == "s/n" || norm == "s.n." || norm == "s.n" ||
                norm == "s.no." || norm == "s.no" || norm == "sno" || norm == "srno" ||
                norm.startsWith("sr no") || norm.startsWith("sr.no") || norm.startsWith("sl no") ||
                norm.startsWith("sl.no") || norm == "sl" || norm == "sr" || norm == "s n" -> ColumnRole.SR_NO

            norm.contains("description") || norm.contains("particular") ||
                norm.contains("product name") || norm.contains("item name") ||
                norm == "product" || norm == "item" || norm == "goods" -> ColumnRole.DESCRIPTION

            norm.contains("hsn") || norm.contains("sac") -> ColumnRole.HSN

            norm.contains("rate w gst") || norm.contains("rate w/gst") || norm.contains("rate with gst") ||
                norm == "d.p." || norm == "d.p" || norm == "dp" -> ColumnRole.DEALER_PRICE

            norm.contains("rate w/o") || norm.contains("rate wo") || norm.contains("rate without") -> ColumnRole.RATE

            norm.contains("incl") && (norm.contains("tax") || norm.contains("rate")) -> ColumnRole.RATE_INCL

            norm.contains("gst rate") || norm.contains("gst%") || norm == "gst" ||
                (norm.contains("gst") && norm.contains("%")) -> ColumnRole.GST_RATE

            norm.contains("taxable") -> ColumnRole.TAXABLE_AMOUNT

            norm.contains("total tax") || norm.contains("tax amt") || norm.contains("tax amount") -> ColumnRole.TOTAL_TAX

            norm.contains("trade") && norm.contains("disc") -> ColumnRole.TRADE_DISC
            norm.contains("special") && norm.contains("disc") -> ColumnRole.SPECIAL_DISC
            norm.contains("other") && norm.contains("disc") -> ColumnRole.OTHER_DISC
            norm.contains("cash") && norm.contains("disc") -> ColumnRole.CASH_DISC
            norm.contains("sch") && (norm.contains("val") || norm.contains("amt")) -> ColumnRole.SCH_VAL
            norm.contains("sch") && (norm.contains("disc") || norm.contains("%") || norm == "sch") -> ColumnRole.SCH_DISC

            norm.contains("disc") || norm.startsWith("dis.") || norm == "dis" || norm == "dis%" -> ColumnRole.DISC

            norm.contains("mrp") || norm.contains("m.r.p") -> ColumnRole.MRP

            norm.contains("qty net") || norm.contains("net qty") -> ColumnRole.QTY_NET

            norm.contains("qty") || norm.contains("quantity") -> ColumnRole.QTY

            norm == "pack" || norm == "pkg" -> ColumnRole.PACK

            norm == "unit" || norm == "per" || norm == "uom" -> ColumnRole.UNIT

            norm.contains("line amount") || norm.contains("line amt") ||
                norm.contains("amount") || norm.startsWith("amt") -> ColumnRole.AMOUNT

            norm == "rate" || norm == "price" -> {
                if (ColumnRole.RATE in usedRoles) null else ColumnRole.RATE
            }

            else -> null
        }
    }

    private fun isValidTableHeader(cols: List<RawHeaderCol>): Boolean {
        val roles = cols.map { it.role }.toSet()
        val hasDesc = ColumnRole.DESCRIPTION in roles
        val hasAmount = ColumnRole.AMOUNT in roles
        val hasQty = ColumnRole.QTY in roles
        val hasRateLike = ColumnRole.RATE in roles || ColumnRole.DEALER_PRICE in roles ||
            ColumnRole.RATE_INCL in roles || ColumnRole.MRP in roles
        return hasDesc && hasAmount && (hasQty || hasRateLike)
    }

    private fun scoreHeader(cols: List<RawHeaderCol>): Int {
        var score = cols.size * 10
        val roles = cols.map { it.role }.toSet()
        if (ColumnRole.DESCRIPTION in roles) score += 20
        if (ColumnRole.QTY in roles) score += 20
        if (ColumnRole.AMOUNT in roles) score += 20
        if (ColumnRole.RATE in roles) score += 15
        if (ColumnRole.HSN in roles) score += 10
        if (ColumnRole.GST_RATE in roles) score += 10
        return score
    }

    private fun buildBands(cols: List<RawHeaderCol>, headerRows: List<OcrRow>): List<ColumnBand> {
        val minRowLeft = headerRows.minOf { r -> r.spans.minOf { it.box.left } }
        val maxRowRight = headerRows.maxOf { r -> r.spans.maxOf { it.box.right } }
        val pad = maxOf(24, (maxRowRight - minRowLeft) / 40)

        return cols.mapIndexed { idx, col ->
            val left = if (idx == 0) {
                (minOf(col.box.left, minRowLeft) - pad).coerceAtLeast(0)
            } else {
                val prev = cols[idx - 1]
                // Description column tends to stretch rightward; numeric columns right-align.
                if (prev.role == ColumnRole.DESCRIPTION && col.box.left - prev.box.right > pad) {
                    col.box.left - (pad / 2)
                } else {
                    (prev.box.centerX + col.box.centerX) / 2
                }
            }
            val right = if (idx == cols.lastIndex) {
                maxOf(col.box.right, maxRowRight) + pad * 2
            } else {
                val next = cols[idx + 1]
                if (col.role == ColumnRole.DESCRIPTION && next.box.left - col.box.right > pad) {
                    next.box.left - (pad / 2)
                } else {
                    (col.box.centerX + next.box.centerX) / 2
                }
            }
            ColumnBand(
                role = col.role,
                label = col.label,
                left = left,
                right = right.coerceAtLeast(left + 1),
                centerX = col.box.centerX,
            )
        }
    }

    private fun tokenizeHeaderWords(lower: String): List<String> =
        lower.split(Regex("""[^a-z0-9%]+""")).filter { it.isNotEmpty() }
}
