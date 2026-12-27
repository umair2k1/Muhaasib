package com.muhaasib.ocr

/**
 * Matches on-device OCR-extracted invoice lines to local catalogue products/variants.
 * Conservative by design: anything below 90% confidence (fuzzy or unmatched) is explicitly
 * flagged [MatchedInvoiceLine.isUncertain] = true so humans must verify/re-match before posting.
 */
object InvoiceCatalogueMatcher {

    private val nonAlnumRegex = Regex("""[^a-z0-9]+""")
    private val stopWords = setOf("the", "and", "for", "with", "pcs", "pc", "nos", "no", "pack", "box", "set", "new", "gst")
    private const val MIN_FUZZY_SCORE = 50
    private const val CERTAIN_CONFIDENCE_THRESHOLD = 90

    fun matchLines(
        extractedLines: List<ExtractedInvoiceLine>,
        candidates: List<CatalogueCandidate>,
    ): List<MatchedInvoiceLine> = extractedLines.map { line -> matchLine(line, candidates) }

    fun matchLine(
        line: ExtractedInvoiceLine,
        candidates: List<CatalogueCandidate>,
    ): MatchedInvoiceLine {
        if (candidates.isEmpty() || line.rawDescription.isBlank()) {
            return unmatched(line)
        }

        val normalizedDesc = normalize(line.rawDescription)
        val descTokens = tokenize(line.rawDescription)
        val descAlnum = normalizedDesc.replace(" ", "")

        // 1. Exact barcode match embedded in description
        for (candidate in candidates) {
            for (rawBarcode in candidate.barcodes) {
                val bc = normalizeCode(rawBarcode)
                if (bc.length >= 6 && (descAlnum == bc || descTokens.contains(bc))) {
                    return matched(line, candidate, MatchKind.EXACT_BARCODE, 100)
                }
            }
        }

        // 2. Exact SKU match
        for (candidate in candidates) {
            val sku = candidate.sku?.let(::normalizeCode).orEmpty()
            if (sku.length >= 3 && (descAlnum == sku || descTokens.contains(sku))) {
                return matched(line, candidate, MatchKind.EXACT_SKU, 98)
            }
        }

        // 3. Exact normalized name (product + optional variant)
        for (candidate in candidates) {
            val fullName = normalize(displayName(candidate))
            val productOnly = normalize(candidate.productName)
            if (normalizedDesc == fullName) {
                return matched(line, candidate, MatchKind.EXACT_NAME, 95)
            }
            if (candidate.productVariantId == null && normalizedDesc == productOnly) {
                return matched(line, candidate, MatchKind.EXACT_NAME, 93)
            }
        }

        // 4. Fuzzy token overlap — always flagged uncertain (< 90%)
        var bestCandidate: CatalogueCandidate? = null
        var bestScore = 0
        for (candidate in candidates) {
            val score = tokenSimilarityPercent(descTokens, tokenize(displayName(candidate)))
            if (score > bestScore) {
                bestScore = score
                bestCandidate = candidate
            }
        }

        return if (bestCandidate != null && bestScore >= MIN_FUZZY_SCORE) {
            matched(line, bestCandidate, MatchKind.FUZZY_MATCH, bestScore.coerceAtMost(89))
        } else {
            unmatched(line)
        }
    }

    private fun matched(
        line: ExtractedInvoiceLine,
        candidate: CatalogueCandidate,
        kind: MatchKind,
        confidencePercent: Int,
    ): MatchedInvoiceLine = MatchedInvoiceLine(
        extracted = line,
        matchedProductId = candidate.productId,
        matchedProductVariantId = candidate.productVariantId,
        matchedProductName = candidate.productName,
        matchedVariantName = candidate.variantName,
        matchStatus = kind,
        matchConfidencePercent = confidencePercent,
        isUncertain = kind == MatchKind.FUZZY_MATCH || confidencePercent < CERTAIN_CONFIDENCE_THRESHOLD,
    )

    private fun unmatched(line: ExtractedInvoiceLine): MatchedInvoiceLine = MatchedInvoiceLine(
        extracted = line,
        matchedProductId = null,
        matchedProductVariantId = null,
        matchedProductName = null,
        matchedVariantName = null,
        matchStatus = MatchKind.UNMATCHED,
        matchConfidencePercent = 0,
        isUncertain = true,
    )

    private fun displayName(candidate: CatalogueCandidate): String =
        if (!candidate.variantName.isNullOrBlank()) {
            "${candidate.productName} ${candidate.variantName}"
        } else {
            candidate.productName
        }

    private fun normalize(value: String): String =
        value.lowercase().replace(nonAlnumRegex, " ").trim()

    private fun normalizeCode(value: String): String =
        value.lowercase().replace(nonAlnumRegex, "")

    private fun tokenize(value: String): Set<String> =
        normalize(value)
            .split(' ')
            .filter { it.length >= 2 && it !in stopWords }
            .toSet()

    private fun tokenSimilarityPercent(a: Set<String>, b: Set<String>): Int {
        if (a.isEmpty() || b.isEmpty()) return 0
        val intersection = a.intersect(b).size
        if (intersection == 0) return 0
        val union = a.union(b).size
        val jaccard = (intersection * 100) / union
        val containment = (intersection * 100) / minOf(a.size, b.size)
        return ((jaccard * 6) + (containment * 4)) / 10
    }
}
