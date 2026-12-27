package com.muhaasib.ocr

import java.math.BigDecimal
import java.math.RoundingMode
import java.time.LocalDate

/**
 * Pure Kotlin deterministic invoice text parser running entirely on-device.
 * Extracts supplier header fields, GSTIN, invoice number, date, landed-cost charges,
 * printed grand total, and candidate line items using conservative heuristics.
 * All monetary values use [BigDecimal] (never Float/Double).
 */
object InvoiceTextParser {

    private val gstinRegex = Regex("""\b([0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z])\b""")
    private val invoiceNoRegex = Regex(
        """(?:inv(?:oice)?\.?\s*(?:no\.?|number|#)|bill\s*(?:no\.?|number|#))\s*[:\-]?\s*([A-Z0-9][A-Z0-9/\-]{1,40})""",
        RegexOption.IGNORE_CASE,
    )
    private val dateIsoRegex = Regex("""\b(20\d{2})[/\-.](\d{1,2})[/\-.](\d{1,2})\b""")
    private val dateDmyRegex = Regex("""\b(\d{1,2})[/\-.](\d{1,2})[/\-.](20\d{2})\b""")
    private val phoneRegex = Regex("""(?:\+91[\s\-]?)?\b([6-9]\d{9})\b""")
    private val hsnRegex = Regex("""\b(\d{4}|\d{6}|\d{8})\b""")
    private val gstPercentRegex = Regex("""\b(0|5|12|18|28)(?:\.0+)?\s*%""")
    private val amountTokenRegex = Regex("""(?:₹|Rs\.?|INR)?\s*([0-9]{1,3}(?:,[0-9]{2,3})+(?:\.[0-9]{1,2})?|[0-9]+(?:\.[0-9]{1,2})?)""", RegexOption.IGNORE_CASE)

    private val freightLabelRegex = Regex("""\b(?:freight|shipping|transport|delivery\s*charges?)\b""", RegexOption.IGNORE_CASE)
    private val discountLabelRegex = Regex("""\b(?:discount|disc\.?|less\s*disc)\b""", RegexOption.IGNORE_CASE)
    private val grandTotalLabelRegex = Regex("""\b(?:grand\s*total|net\s*(?:total|payable|amount)|invoice\s*total|bill\s*total|total\s*payable|amount\s*payable)\b""", RegexOption.IGNORE_CASE)
    private val subtotalNoiseRegex = Regex("""\b(?:sub\s*total|subtotal|taxable|cgst|sgst|igst|round\s*off|gstin|hsn\s*summary|terms|bank\s*details|ifsc|account\s*no|authorized|signatory|thank\s*you|page\s+\d|invoice\s*no|bill\s*no|date|description|particulars|qty\s+rate)\b""", RegexOption.IGNORE_CASE)

    // Matches tabular line rows ending in numeric columns: "<desc> [HSN] <qty> <rate> [gst%] <amount>"
    private val lineItemRegex = Regex(
        """^(?:\d{1,3}[.)]\s+)?([A-Za-z][A-Za-z0-9\s\-/&().,+*]{2,80}?)\s+(\d+(?:\.\d{1,3})?)\s*(pcs|pc|nos|no|kg|g|gm|ltr|l|box|pkt|pack|set|m|mtr|unit)?\s+(?:x\s*)?(?:₹|Rs\.?)?\s*(\d{1,3}(?:,\d{2,3})+(?:\.\d{1,2})?|\d+(?:\.\d{1,2})?)(?:\s+(\d{1,2}(?:\.\d{1,2})?)\s*%)?\s+(?:₹|Rs\.?)?\s*(\d{1,3}(?:,\d{2,3})+(?:\.\d{1,2})?|\d+(?:\.\d{1,2})?)\s*$""",
        RegexOption.IGNORE_CASE,
    )

    fun parse(rawText: String): ParsedInvoiceHeader = parsePlainText(rawText)

    fun parsePlainText(rawText: String): ParsedInvoiceHeader {
        val normalizedLines = rawText
            .lineSequence()
            .map { it.trim().replace(Regex("""\s+"""), " ") }
            .filter { it.isNotEmpty() }
            .toList()

        if (normalizedLines.isEmpty()) {
            return ParsedInvoiceHeader()
        }

        val fullText = normalizedLines.joinToString("\n")
        val supplierGstin = gstinRegex.find(fullText.uppercase())?.groupValues?.getOrNull(1)
        val supplierInvoiceNo = invoiceNoRegex.find(fullText)?.groupValues?.getOrNull(1)?.trim()
        val supplierPhone = phoneRegex.find(fullText)?.groupValues?.getOrNull(1)
        val purchaseDateIso = InvoiceTemplates.extractDateIso(fullText) ?: extractDateIso(fullText)
        val supplierName = extractSupplierName(normalizedLines)

        var freight: BigDecimal? = null
        var discount: BigDecimal? = null
        var printedTotal: BigDecimal? = null
        val extractedLines = mutableListOf<ExtractedInvoiceLine>()

        for (line in normalizedLines) {
            when {
                grandTotalLabelRegex.containsMatchIn(line) -> {
                    extractLastAmount(line)?.let { printedTotal = it }
                    continue
                }
                freightLabelRegex.containsMatchIn(line) -> {
                    extractLastAmount(line)?.let { freight = it }
                    continue
                }
                discountLabelRegex.containsMatchIn(line) && !lineItemRegex.matches(line) -> {
                    extractLastAmount(line)?.let { discount = it }
                    continue
                }
                subtotalNoiseRegex.containsMatchIn(line) -> continue
            }

            parseLineItem(line, extractedLines.size + 1)?.let { extractedLines.add(it) }
        }

        return ParsedInvoiceHeader(
            supplierName = supplierName,
            supplierGstin = supplierGstin,
            supplierPhone = supplierPhone,
            supplierInvoiceNo = supplierInvoiceNo,
            purchaseDateIso = purchaseDateIso,
            freight = freight,
            purchaseDiscount = discount,
            printedBillTotal = printedTotal,
            lines = extractedLines,
        )
    }

    private fun extractSupplierName(lines: List<String>): String? {
        for (line in lines.take(6)) {
            val lower = line.lowercase()
            if (lower.contains("tax invoice") || lower.contains("cash memo") ||
                lower.contains("gstin") || lower.contains("invoice no") ||
                lower.contains("bill no") || lower.contains("date:") ||
                lower.contains("original for") || line.length < 3
            ) {
                continue
            }
            if (line.any { it.isLetter() }) {
                return line.take(120)
            }
        }
        return null
    }

    private fun extractDateIso(text: String): String? {
        dateIsoRegex.find(text)?.let { m ->
            val y = m.groupValues[1].toIntOrNull() ?: return@let
            val mo = m.groupValues[2].toIntOrNull() ?: return@let
            val d = m.groupValues[3].toIntOrNull() ?: return@let
            runCatching { LocalDate.of(y, mo, d).toString() }.getOrNull()?.let { return it }
        }
        dateDmyRegex.find(text)?.let { m ->
            val d = m.groupValues[1].toIntOrNull() ?: return@let
            val mo = m.groupValues[2].toIntOrNull() ?: return@let
            val y = m.groupValues[3].toIntOrNull() ?: return@let
            runCatching { LocalDate.of(y, mo, d).toString() }.getOrNull()?.let { return it }
        }
        return null
    }

    private fun parseLineItem(line: String, lineNumber: Int): ExtractedInvoiceLine? {
        val match = lineItemRegex.matchEntire(line) ?: return null
        val rawDesc = match.groupValues[1].trim()
        val qty = parseMoney(match.groupValues[2]) ?: return null
        if (qty <= BigDecimal.ZERO) return null
        val unit = match.groupValues[3].trim().lowercase().takeIf { it.isNotEmpty() }
        val rate = parseMoney(match.groupValues[4]) ?: return null
        val gstFromGroup = match.groupValues[5].takeIf { it.isNotEmpty() }?.let(::parseMoney)
        val total = parseMoney(match.groupValues[6]) ?: return null

        // Strip trailing 4/6/8-digit HSN code embedded inside description if present.
        var cleanDesc = rawDesc
        val hsnMatch = hsnRegex.findAll(rawDesc)
            .map { it.groupValues[1] }
            .lastOrNull { token -> token.length in setOf(4, 6, 8) && rawDesc.endsWith(token) }
        if (hsnMatch != null) {
            cleanDesc = rawDesc.removeSuffix(hsnMatch).trim().trimEnd('-', ',', '|', ':').trim()
        }
        if (cleanDesc.length < 2) return null

        val gstRate = gstFromGroup ?: gstPercentRegex.find(line)?.groupValues?.getOrNull(1)?.let(::parseMoney)
        // Guard against misreading a phone number or GST header as a line item.
        if (total < BigDecimal.ZERO || rate < BigDecimal.ZERO) return null

        return ExtractedInvoiceLine(
            lineNumber = lineNumber,
            rawDescription = cleanDesc,
            qty = qty,
            purchaseRate = rate.setScale(2, RoundingMode.HALF_UP),
            lineDiscount = BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP),
            hsnCode = hsnMatch,
            gstRate = gstRate?.setScale(2, RoundingMode.HALF_UP),
            lineTotal = total.setScale(2, RoundingMode.HALF_UP),
            unit = unit,
        )
    }

    private fun extractLastAmount(line: String): BigDecimal? =
        amountTokenRegex.findAll(line)
            .mapNotNull { parseMoney(it.groupValues[1]) }
            .lastOrNull()

    private fun parseMoney(raw: String): BigDecimal? =
        runCatching { BigDecimal(raw.replace(",", "").trim()) }.getOrNull()
}
