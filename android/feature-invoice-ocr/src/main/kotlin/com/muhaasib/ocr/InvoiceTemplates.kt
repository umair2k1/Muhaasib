package com.muhaasib.ocr

import java.math.BigDecimal
import java.math.RoundingMode
import java.time.LocalDate
import java.time.Month

/**
 * Registry of deterministic, geometry-aware invoice templates covering all 6 printed
 * supplier bill families observed in Muhaasib:
 * 1. Tally Tax Invoice (A: Jain Corp / Khatri, B: Jain Distributors inline GST, C: Namo E Tail Sch/Cash Disc, D: H M Appliances UNBILLED)
 * 2. Marg / Local ERP Debit Memo (A: Aryan cascading 3 discounts, B: Ravi Sales single Dis.%, C: Mahavir D.P. + excl. Rate)
 * 3. Busy Accounting Tax Invoice (Bhagwati Metals — decimal Kgs, invoice-level CGST/SGST)
 * 4. Vyapar / MyBillBook Modern Tax Invoice (Apsara Kitchenware — MRP, Price, Disc%, Taxable Amt, Total Tax, Amount)
 * 5. Bajaj / DMS Distributor Tax Invoice (Bhagwati Electric — Rate w Gst [blank MRP], Rate w/o Gst, Sch%, Sch val)
 * 6. Simple Cash/Credit Memo & Estimate (Om Sai Ram No:13 undiscounted-Amount Dis.% quirk, Mahalaxmi-Anjali freight/dot-matrix,
 *    Credit Memo 982 Qty Net skip + wrapped descriptions, Estimate CR/15 & CR/29 PACKING + buyer-at-top guard)
 *
 * Confirmed Option A math: preserves tax-exclusive Rate (or MRP when Rate is MRP) + lineDiscount + gstRate,
 * and leaves `mrp = null` on dealer-price columns (`D.P.`, `Rate w Gst`, Namo dealer `Rate`).
 * Strictly uses [BigDecimal] with [RoundingMode.HALF_UP] — never Float/Double.
 */
object InvoiceTemplates {

    private val HUNDRED = BigDecimal("100")
    private val TWO = BigDecimal("2")
    private val ZERO_2 = BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP)

    private val gstinRegex = Regex("""\b([0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z])\b""")
    private val phoneRegex = Regex("""(?:\+91[\s\-]?)?\b([6-9]\d{9})\b""")
    private val hsnTokenRegex = Regex("""\b(\d{4}|\d{6}|\d{8})\b""")
    private val percentRegex = Regex("""(?<![\d.])(\d{1,3}(?:\.\d{1,2})?)\s*%""")
    private val parenPercentRegex = Regex("""\(\s*(\d{1,3}(?:\.\d{1,2})?)\s*%\s*\)""")
    private val barePercentTokenRegex = Regex("""(?<![\d.,A-Za-z₹])(\d{1,3}(?:\.\d{1,2})?)(?![\d.,%A-Za-z₹])""")
    private val currencyMarkerRegex = Regex("""(?:₹|\brs\.?|\binr\b)""", RegexOption.IGNORE_CASE)
    private val freightLabelBoundaryRegex = Regex("""\b(?:freig(?:ht)?|shipping|transport(?:ation)?(?:\s+charges?)?)\b""", RegexOption.IGNORE_CASE)
    private val freightMetadataNoiseRegex = Regex("""\b(?:veh(?:icle)?|lr|gr|eway|e-way|docket|cn|challan|phone|ph|mob(?:ile)?|tel|contact|transporter|gstin|id)\b""", RegexOption.IGNORE_CASE)
    private val explicitCurrencyAmountRegex = Regex("""(?:₹|rs\.?|inr)\s*([0-9]{1,3}(?:,[0-9]{2,3})+(?:\.[0-9]{1,2})?|[0-9]+(?:\.[0-9]{1,2})?)(?!\s*%)""", RegexOption.IGNORE_CASE)
    private val plateTokenRegex = Regex("""\b[A-Z]{2}[\s\-]?\d{1,2}[\s\-]?[A-Z]{1,3}[\s\-]?\d{3,4}\b""", RegexOption.IGNORE_CASE)
    private val activeIgstRegex = Regex("""\bigst\b\s*(?:@?\s*(?:[1-9]\d*(?:\.\d{1,2})?|0?\.[1-9]\d*)\s*%|[:\-]?\s*(?:₹|rs\.?|inr)?\s*(?:[1-9]\d*(?:,\d{2,3})*(?:\.\d{1,2})?|0?\.[1-9]\d*)(?!\s*%))""", RegexOption.IGNORE_CASE)
    private val activeCgstSgstRegex = Regex("""\b(?:cgst|sgst)\b\s*(?:@?\s*(?:[1-9]\d*(?:\.\d{1,2})?|0?\.[1-9]\d*)\s*%|[:\-]?\s*(?:₹|rs\.?|inr)?\s*(?:[1-9]\d*(?:,\d{2,3})*(?:\.\d{1,2})?|0?\.[1-9]\d*)(?!\s*%))""", RegexOption.IGNORE_CASE)
    private val decimalNumberRegex = Regex("""(\(\s*-\s*\)|-\s*)?(?:₹|rs\.?|inr)?\s*([0-9]{1,3}(?:,[0-9]{2,3})+(?:\.[0-9]{1,3})?|[0-9]+(?:\.[0-9]{1,3})?)(?!\s*%)""", RegexOption.IGNORE_CASE)
    private val dateIsoRegex = Regex("""\b(20\d{2})[/\-.](\d{1,2})[/\-.](\d{1,2})\b""")
    private val dateDmyNumericRegex = Regex("""\b(\d{1,2})[/\-.](\d{1,2})[/\-.](20\d{2})\b""")
    private val dateDmyMonthRegex = Regex("""\b(\d{1,2})[\s/\-.,]+(jan|feb|mar|apr|may|jun|jul|aug|sep|sept|oct|nov|dec)[a-z]*[\s/\-.,]+(20\d{2}|\d{2})\b""", RegexOption.IGNORE_CASE)

    private val knownGstins: Map<String, String> = mapOf(
        "27AALPJ3962F1ZK" to "tally_a",
        "27BNYPK5187L1ZW" to "tally_a",
        "27BGGPJ7164M1ZV" to "tally_b",
        "27AAHCN7251N1ZW" to "tally_c",
        "27AJHPD1112A1Z7" to "marg_a",
        "27AAJFR4904M1ZS" to "marg_b",
        "27AENPV1030Q1ZW" to "marg_c",
        "27AELPR6553G1Z1" to "busy_tax",
        "27AHVPA6669D1ZZ" to "vyapar_modern",
        "27CLJPA9370D1Z4" to "bajaj_dms",
    )

    private val invoiceNoInlineRegexes = listOf(
        Regex("""(?:inv(?:oice)?\.?\s*(?:no\.?|number|#)|bill\s*(?:no\.?|number|#))\s*[:\-]?\s*([A-Z0-9][A-Z0-9/\-]{1,40})""", RegexOption.IGNORE_CASE),
        Regex("""ref\.?\s*n(?:o)?\.?\s*[:\-]?\s*([A-Z0-9][A-Z0-9/\-]{1,40})""", RegexOption.IGNORE_CASE),
        Regex("""credit\s*memo\s*(?:no\.?)?\s*[:\-]?\s*([A-Z0-9][A-Z0-9/\-]{0,40})""", RegexOption.IGNORE_CASE),
        Regex("""\bno\.?\s*[:\-]\s*([A-Z0-9][A-Z0-9/\-]{0,30}(?:\s*/\s*[A-Z0-9]+)?)""", RegexOption.IGNORE_CASE),
    )

    private val footerStopKeywords = listOf(
        "sub total", "subtotal", "gross amount", "net amount", "net payable", "grand total",
        "invoice total", "bill total", "total payable", "amount payable", "calculated total",
        "total amount", "total item", "total weight", "total quantity", "total qty",
        "output cgst", "output sgst", "output igst", "add : cgst", "add: cgst", "add : sgst", "add: sgst",
        "add : igst", "add: igst",
        "add : freig", "add: freig", "add : packing", "add: packing", "less : round", "less: round",
        "less: disc", "less : disc", "less disc",
        "less rounded", "round off", "rounded off", "r/off", "cgst expense", "sgst expense",
        "amount chargeable", "bill amount", "bill balance", "old bal", "pre.bal", "pre bal",
        "in words", "declaration", "terms & condition", "company's bank", "bank details",
        "bank name", "hsn/sac", "gst summary", "tax analysis", "ratewise summary", "you saved",
        "no.of items", "subject to", "authorized signatory", "authorised signatory",
        "bill will be issue", "rupees ", "inr ", "rs ",
    )

    private val headerSkipSupplierWords = listOf(
        "tax invoice", "tax sales", "cash / credit memo", "cash/credit memo", "cash memo",
        "credit memo", "debit memo", "estimate", "original copy", "original for", "duplicate for",
        "gstin", "invoice no", "bill no", "date:", "dated:", "shri ganeshay namah", "page ",
        "rough estimate", "m/s.", "m/s ", "party :", "party:", "buyer", "ship to", "bill to",
    )

    private val unitMap = mapOf(
        "pc" to "pcs", "pcs" to "pcs", "pcs." to "pcs", "piec" to "pcs", "piece" to "pcs",
        "no" to "pcs", "nos" to "pcs", "nos." to "pcs", "unit" to "pcs", "units" to "pcs", "set" to "pcs",
        "kg" to "kg", "kgs" to "kg", "kgs." to "kg", "kg." to "kg",
        "g" to "g", "gm" to "g", "gms" to "g", "gram" to "g",
        "l" to "L", "ltr" to "L", "ltr." to "L", "litre" to "L",
        "ml" to "ml",
        "m" to "m", "mtr" to "m", "mtr." to "m",
        "box" to "box", "boxes" to "box",
        "pack" to "pack", "pkt" to "pack", "px" to "pack",
        "bag" to "bag",
    )

    private data class FooterSummary(
        val freight: BigDecimal? = null,
        val packing: BigDecimal? = null,
        val roundOff: BigDecimal? = null,
        val footerDiscount: BigDecimal? = null,
        val invoiceGstRate: BigDecimal? = null,
        val printedBillTotal: BigDecimal? = null,
        val isInterState: Boolean = false,
    )

    fun parse(document: OcrDocument): ParsedInvoiceHeader {
        val rows = document.allRows
        val rawText = document.rawText.ifBlank { rows.joinToString("\n") { it.text } }
        if (rows.isEmpty()) {
            return InvoiceTextParser.parsePlainText(rawText)
        }

        val fullUpper = rawText.uppercase()
        val gstin = gstinRegex.find(fullUpper)?.groupValues?.getOrNull(1)
        val phone = phoneRegex.find(rawText)?.groupValues?.getOrNull(1)
        val dateIso = extractDateIso(rawText)
        val grid = HeaderColumnGrid.detect(rows)
        val templateId = identifyTemplate(rawText, gstin, grid)

        // If no table header grid was detected, fall back cleanly to regex plain-text parser.
        if (grid == null) {
            val fallback = InvoiceTextParser.parsePlainText(rawText)
            val verification = InvoiceMathVerifier.verify(
                lines = fallback.lines,
                freight = fallback.freight,
                purchaseDiscount = fallback.purchaseDiscount,
                otherAdjustments = fallback.otherAdjustments,
                printedBillTotal = fallback.printedBillTotal,
                isInterState = detectInterStateFromText(rawText),
            )
            return fallback.copy(
                supplierGstin = fallback.supplierGstin ?: gstin,
                purchaseDateIso = fallback.purchaseDateIso ?: dateIso,
                templateId = templateId,
                mathVerified = verification.verified,
                mathDiscrepancy = verification.discrepancy,
            )
        }

        val isBuyerTopTemplate = isBuyerAtTop(rows, grid.headerRowStartIndex, rawText)
        val supplierName = if (isBuyerTopTemplate) null else extractSupplierName(rows, grid.headerRowStartIndex)
        val invoiceNo = extractInvoiceNo(rows, grid.headerRowStartIndex, rawText)
        val hsnGstMap = parseHsnSummaryGstMap(rows, grid.headerRowEndIndex + 1)

        val (bodyRows, footerStartIdx) = splitBodyAndFooter(rows, grid.headerRowEndIndex + 1)
        val footer = extractFooter(rows, footerStartIdx, templateId)

        val isDotMatrix = templateId == "memo_mahalaxmi"
        val isUnbilled = templateId in setOf("tally_d", "memo_om_sai_ram", "memo_mahalaxmi", "credit_memo_weight", "estimate_pack") ||
            (gstin == null && !grid.hasRole(ColumnRole.HSN) && !grid.hasRole(ColumnRole.GST_RATE) && footer.invoiceGstRate == null)

        val parsedLines = parseBodyRows(
            templateId = templateId,
            grid = grid,
            bodyRows = bodyRows,
            hsnGstMap = hsnGstMap,
            invoiceGstRate = if (isUnbilled) BigDecimal.ZERO else (footer.invoiceGstRate ?: hsnGstMap.values.distinct().singleOrNull()),
            isUnbilled = isUnbilled,
            isDotMatrix = isDotMatrix,
        )

        // Handle Om Sai Ram No:13 quirk: footer Disc. equals sum of undiscounted-Amount line discounts.
        val appliedLineDiscountSum = parsedLines
            .mapNotNull { it.lineDiscount }
            .fold(BigDecimal.ZERO) { acc, d -> acc.add(d) }
        val purchaseDiscount = when {
            footer.footerDiscount == null -> null
            templateId == "memo_om_sai_ram" && appliedLineDiscountSum > BigDecimal.ZERO -> {
                val residual = InvoiceMathVerifier.round2(footer.footerDiscount.subtract(appliedLineDiscountSum))
                if (residual.abs() <= BigDecimal("0.05")) null else residual.max(BigDecimal.ZERO)
            }
            templateId in setOf("marg_a", "marg_b", "marg_c", "bajaj_dms") -> null // already represented per-line
            appliedLineDiscountSum > BigDecimal.ZERO &&
                InvoiceMathVerifier.round2(footer.footerDiscount.subtract(appliedLineDiscountSum)).abs() <= BigDecimal("0.05") -> null
            else -> footer.footerDiscount.takeIf { it > BigDecimal.ZERO }
        }

        val otherAdjRaw = (footer.roundOff ?: BigDecimal.ZERO).add(footer.packing ?: BigDecimal.ZERO)
        val otherAdjustments = otherAdjRaw.takeIf { it.compareTo(BigDecimal.ZERO) != 0 }
            ?.let(InvoiceMathVerifier::round2)

        val classification = if (isUnbilled || invoiceNo.isNullOrBlank()) "UNBILLED" else "INVOICED"
        val finalLines = if (classification == "UNBILLED") {
            parsedLines.map { it.copy(isTaxCreditable = false) }
        } else {
            parsedLines
        }

        val verification = InvoiceMathVerifier.verify(
            lines = finalLines,
            freight = footer.freight,
            purchaseDiscount = purchaseDiscount,
            otherAdjustments = otherAdjustments,
            printedBillTotal = footer.printedBillTotal,
            isInterState = footer.isInterState,
        )

        return ParsedInvoiceHeader(
            supplierName = supplierName,
            supplierGstin = gstin,
            supplierPhone = phone,
            supplierInvoiceNo = invoiceNo,
            purchaseDateIso = dateIso,
            documentClassification = classification,
            freight = footer.freight?.takeIf { it > BigDecimal.ZERO },
            purchaseDiscount = purchaseDiscount,
            otherAdjustments = otherAdjustments,
            printedBillTotal = footer.printedBillTotal,
            lines = finalLines,
            templateId = templateId,
            mathVerified = verification.verified,
            mathDiscrepancy = verification.discrepancy,
        )
    }

    internal fun identifyTemplate(
        rawText: String,
        gstin: String?,
        grid: DetectedTableGrid?,
    ): String? {
        if (gstin != null) {
            knownGstins[gstin]?.let { return it }
        }
        if (grid == null) return null

        val lower = rawText.lowercase()
        val hasRole = { r: ColumnRole -> grid.hasRole(r) }

        return when {
            hasRole(ColumnRole.DEALER_PRICE) && (hasRole(ColumnRole.SCH_DISC) || hasRole(ColumnRole.SCH_VAL)) -> "bajaj_dms"
            hasRole(ColumnRole.MRP) && hasRole(ColumnRole.TAXABLE_AMOUNT) && hasRole(ColumnRole.TOTAL_TAX) -> "vyapar_modern"
            hasRole(ColumnRole.TRADE_DISC) || hasRole(ColumnRole.SPECIAL_DISC) || hasRole(ColumnRole.OTHER_DISC) -> "marg_a"
            hasRole(ColumnRole.DEALER_PRICE) -> "marg_c"
            hasRole(ColumnRole.SCH_DISC) || hasRole(ColumnRole.CASH_DISC) -> "tally_c"
            hasRole(ColumnRole.RATE_INCL) && hasRole(ColumnRole.GST_RATE) -> "tally_b"
            hasRole(ColumnRole.RATE_INCL) -> "tally_a"
            lower.contains("debit memo") && hasRole(ColumnRole.GST_RATE) -> "marg_b"
            lower.contains("om sai ram") || (lower.contains("cash / credit memo") && hasRole(ColumnRole.DISC)) -> "memo_om_sai_ram"
            lower.contains("mahalaxmi-anjali") || lower.contains("ref.n") || lower.contains("add : freig") -> "memo_mahalaxmi"
            hasRole(ColumnRole.QTY_NET) || (lower.contains("credit memo") && lower.contains("total weight")) -> "credit_memo_weight"
            hasRole(ColumnRole.PACK) && lower.contains("estimate") -> "estimate_pack"
            lower.contains("tax sales") && gstin == null && !hasRole(ColumnRole.HSN) -> "tally_d"
            hasRole(ColumnRole.HSN) && !hasRole(ColumnRole.GST_RATE) && !hasRole(ColumnRole.DISC) &&
                !hasRole(ColumnRole.RATE_INCL) && (lower.contains("add : cgst") || lower.contains("add: cgst") || lower.contains("busy")) -> "busy_tax"
            else -> null
        }
    }

    private fun parseBodyRows(
        templateId: String?,
        grid: DetectedTableGrid,
        bodyRows: List<OcrRow>,
        hsnGstMap: Map<String, BigDecimal>,
        invoiceGstRate: BigDecimal?,
        isUnbilled: Boolean,
        isDotMatrix: Boolean,
    ): List<ExtractedInvoiceLine> {
        val result = mutableListOf<ExtractedInvoiceLine>()

        for (row in bodyRows) {
            val rowText = row.text.trim()
            if (rowText.isEmpty()) continue
            val lower = rowText.lowercase()
            // Skip inline GST rows inside Tally tables (e.g., "OUTPUT CGST @9%  9%  412.09").
            if (isInlineTaxOrAdjustmentRow(lower)) continue

            val cols = grid.sliceRow(row)
            val qtyCell = cols[ColumnRole.QTY].orEmpty()
            val amountCell = cols[ColumnRole.AMOUNT].orEmpty()
            val descCell = cols[ColumnRole.DESCRIPTION].orEmpty()
            val rateCell = cols[ColumnRole.RATE].orEmpty()
            val dpCell = cols[ColumnRole.DEALER_PRICE].orEmpty()
            val rateInclCell = cols[ColumnRole.RATE_INCL].orEmpty()
            val mrpCell = cols[ColumnRole.MRP].orEmpty()

            val (qty, unitFromQty) = parseQtyAndUnit(qtyCell, isDotMatrix)
            val amount = parseAmount(amountCell, isDotMatrix)
            val hasLineNumbers = qty != null && qty > BigDecimal.ZERO && amount != null

            if (!hasLineNumbers) {
                // Multi-line wrapped description continuation (e.g., `/LAGAN/TASLA (H)/*N30`, `(GANGOTRI)`).
                if (result.isNotEmpty() && isWrappedDescriptionContinuation(descCell.ifBlank { rowText }, amount, qty)) {
                    val prev = result.last()
                    val extra = descCell.ifBlank { rowText }.trim()
                    result[result.lastIndex] = prev.copy(rawDescription = "${prev.rawDescription} $extra".trim())
                }
                continue
            }

            val cleanDesc = cleanDescription(descCell, cols[ColumnRole.SR_NO].orEmpty())
            if (cleanDesc.length < 2) continue

            val hsn = cols[ColumnRole.HSN]?.let { hsnTokenRegex.find(it)?.groupValues?.getOrNull(1) }
            val unitRaw = cols[ColumnRole.UNIT]?.trim()?.takeIf { it.isNotEmpty() } ?: unitFromQty
            val normalizedUnit = normalizeUnit(unitRaw)
            val inlineGst = cols[ColumnRole.GST_RATE]?.let { parsePercent(it, isDotMatrix) }
            val resolvedGst = if (isUnbilled) {
                BigDecimal.ZERO
            } else {
                inlineGst
                    ?: hsn?.let { hsnGstMap[it] }
                    ?: invoiceGstRate
                    ?: BigDecimal.ZERO
            }

            val line = when (templateId) {
                "tally_a", "tally_b" -> {
                    val rateExcl = parseAmount(rateCell, isDotMatrix) ?: BigDecimal.ZERO
                    val mrp = parseAmount(rateInclCell, isDotMatrix)
                    val discPct = parsePercent(cols[ColumnRole.DISC].orEmpty(), isDotMatrix) ?: BigDecimal.ZERO
                    val gross = InvoiceMathVerifier.round2(qty.multiply(rateExcl))
                    val lineDisc = if (discPct > BigDecimal.ZERO) {
                        InvoiceMathVerifier.round2(gross.multiply(discPct).divide(HUNDRED, 6, RoundingMode.HALF_UP))
                    } else {
                        ZERO_2
                    }
                    ExtractedInvoiceLine(
                        lineNumber = result.size + 1,
                        rawDescription = cleanDesc,
                        qty = qty,
                        purchaseRate = InvoiceMathVerifier.round2(rateExcl),
                        lineDiscount = lineDisc,
                        hsnCode = hsn,
                        gstRate = InvoiceMathVerifier.round2(resolvedGst),
                        lineTotal = InvoiceMathVerifier.round2(amount),
                        unit = normalizedUnit,
                        mrp = mrp?.let(InvoiceMathVerifier::round2),
                        isTaxCreditable = true,
                    )
                }

                "tally_c" -> {
                    // Namo E Tail: Rate is tax-incl. dealer price -> leave MRP blank!
                    val dealerRate = parseAmount(rateCell, isDotMatrix) ?: BigDecimal.ZERO
                    val gross = InvoiceMathVerifier.round2(qty.multiply(dealerRate))
                    val schPct = parsePercent(cols[ColumnRole.SCH_DISC].orEmpty(), isDotMatrix) ?: BigDecimal.ZERO
                    val cashPct = parsePercent(cols[ColumnRole.CASH_DISC].orEmpty(), isDotMatrix) ?: BigDecimal.ZERO
                    var running = gross
                    if (schPct > BigDecimal.ZERO) {
                        running = running.subtract(InvoiceMathVerifier.round2(running.multiply(schPct).divide(HUNDRED, 6, RoundingMode.HALF_UP)))
                    }
                    if (cashPct > BigDecimal.ZERO) {
                        running = running.subtract(InvoiceMathVerifier.round2(running.multiply(cashPct).divide(HUNDRED, 6, RoundingMode.HALF_UP)))
                    }
                    val lineDisc = InvoiceMathVerifier.round2(gross.subtract(running).max(BigDecimal.ZERO))
                    ExtractedInvoiceLine(
                        lineNumber = result.size + 1,
                        rawDescription = cleanDesc,
                        qty = qty,
                        purchaseRate = InvoiceMathVerifier.round2(dealerRate),
                        lineDiscount = lineDisc,
                        hsnCode = hsn,
                        gstRate = InvoiceMathVerifier.round2(resolvedGst),
                        lineTotal = InvoiceMathVerifier.round2(amount),
                        unit = normalizedUnit,
                        mrp = null,
                        isTaxCreditable = true,
                    )
                }

                "tally_d" -> {
                    val rate = parseAmount(rateCell, isDotMatrix) ?: BigDecimal.ZERO
                    val discPct = parsePercent(cols[ColumnRole.DISC].orEmpty(), isDotMatrix) ?: BigDecimal.ZERO
                    val gross = InvoiceMathVerifier.round2(qty.multiply(rate))
                    val lineDisc = if (discPct > BigDecimal.ZERO) {
                        InvoiceMathVerifier.round2(gross.multiply(discPct).divide(HUNDRED, 6, RoundingMode.HALF_UP))
                    } else {
                        ZERO_2
                    }
                    ExtractedInvoiceLine(
                        lineNumber = result.size + 1,
                        rawDescription = cleanDesc,
                        qty = qty,
                        purchaseRate = InvoiceMathVerifier.round2(rate),
                        lineDiscount = lineDisc,
                        hsnCode = null,
                        gstRate = ZERO_2,
                        lineTotal = InvoiceMathVerifier.round2(amount),
                        unit = normalizedUnit,
                        mrp = null,
                        isTaxCreditable = false,
                    )
                }

                "marg_a" -> {
                    // Aryan Distributors: Rate = MRP (tax-incl.); cascading Trade -> Special -> Other Disc.
                    val mrpRate = parseAmount(rateCell, isDotMatrix) ?: BigDecimal.ZERO
                    val gross = InvoiceMathVerifier.round2(qty.multiply(mrpRate))
                    val tdPct = parsePercent(cols[ColumnRole.TRADE_DISC].orEmpty(), isDotMatrix) ?: BigDecimal.ZERO
                    val sdPct = parsePercent(cols[ColumnRole.SPECIAL_DISC].orEmpty(), isDotMatrix) ?: BigDecimal.ZERO
                    val odPct = parsePercent(cols[ColumnRole.OTHER_DISC].orEmpty(), isDotMatrix) ?: BigDecimal.ZERO
                    val td = InvoiceMathVerifier.round2(gross.multiply(tdPct).divide(HUNDRED, 6, RoundingMode.HALF_UP))
                    val afterTd = gross.subtract(td)
                    val sd = InvoiceMathVerifier.round2(afterTd.multiply(sdPct).divide(HUNDRED, 6, RoundingMode.HALF_UP))
                    val afterSd = afterTd.subtract(sd)
                    val od = InvoiceMathVerifier.round2(afterSd.multiply(odPct).divide(HUNDRED, 6, RoundingMode.HALF_UP))
                    val totalDisc = InvoiceMathVerifier.round2(td.add(sd).add(od))
                    ExtractedInvoiceLine(
                        lineNumber = result.size + 1,
                        rawDescription = cleanDesc,
                        qty = qty,
                        purchaseRate = InvoiceMathVerifier.round2(mrpRate),
                        lineDiscount = totalDisc,
                        hsnCode = hsn,
                        gstRate = InvoiceMathVerifier.round2(resolvedGst),
                        lineTotal = InvoiceMathVerifier.round2(amount),
                        unit = normalizedUnit,
                        mrp = InvoiceMathVerifier.round2(mrpRate),
                        isTaxCreditable = true,
                    )
                }

                "marg_b" -> {
                    // Ravi Sales: Rate = MRP (tax-incl.); single Dis.% backs out GST.
                    val mrpRate = parseAmount(rateCell, isDotMatrix) ?: BigDecimal.ZERO
                    val gross = InvoiceMathVerifier.round2(qty.multiply(mrpRate))
                    val discPct = parsePercent(cols[ColumnRole.DISC].orEmpty(), isDotMatrix) ?: BigDecimal.ZERO
                    val lineDisc = InvoiceMathVerifier.round2(gross.multiply(discPct).divide(HUNDRED, 6, RoundingMode.HALF_UP))
                    ExtractedInvoiceLine(
                        lineNumber = result.size + 1,
                        rawDescription = cleanDesc,
                        qty = qty,
                        purchaseRate = InvoiceMathVerifier.round2(mrpRate),
                        lineDiscount = lineDisc,
                        hsnCode = hsn,
                        gstRate = InvoiceMathVerifier.round2(resolvedGst),
                        lineTotal = InvoiceMathVerifier.round2(amount),
                        unit = normalizedUnit,
                        mrp = InvoiceMathVerifier.round2(mrpRate),
                        isTaxCreditable = true,
                    )
                }

                "marg_c" -> {
                    // Mahavir Agencies: D.P. is dealer price (leave MRP blank!), Rate is tax-excl. net.
                    val rateExcl = parseAmount(rateCell, isDotMatrix)
                        ?: parseAmount(dpCell, isDotMatrix)?.let { dp ->
                            val div = BigDecimal.ONE.add(resolvedGst.divide(HUNDRED, 6, RoundingMode.HALF_UP))
                            dp.divide(div, 2, RoundingMode.HALF_UP)
                        }
                        ?: BigDecimal.ZERO
                    val discPct = parsePercent(cols[ColumnRole.DISC].orEmpty(), isDotMatrix) ?: BigDecimal.ZERO
                    val gross = InvoiceMathVerifier.round2(qty.multiply(rateExcl))
                    val lineDisc = InvoiceMathVerifier.round2(gross.multiply(discPct).divide(HUNDRED, 6, RoundingMode.HALF_UP))
                    ExtractedInvoiceLine(
                        lineNumber = result.size + 1,
                        rawDescription = cleanDesc,
                        qty = qty,
                        purchaseRate = InvoiceMathVerifier.round2(rateExcl),
                        lineDiscount = lineDisc,
                        hsnCode = hsn,
                        gstRate = InvoiceMathVerifier.round2(resolvedGst),
                        lineTotal = InvoiceMathVerifier.round2(amount),
                        unit = normalizedUnit,
                        mrp = null,
                        isTaxCreditable = true,
                    )
                }

                "vyapar_modern" -> {
                    // Apsara Kitchenware: MRP, Price (incl. tax), Disc%, Taxable Amt, Total Tax (e.g. "₹97.14 (5%)"), Amount.
                    val mrp = parseAmount(mrpCell, isDotMatrix) ?: parseAmount(rateCell, isDotMatrix) ?: BigDecimal.ZERO
                    val taxableAmt = parseAmount(cols[ColumnRole.TAXABLE_AMOUNT].orEmpty(), isDotMatrix)
                    val totalTaxCell = cols[ColumnRole.TOTAL_TAX].orEmpty()
                    val gstFromParens = parenPercentRegex.find(totalTaxCell)?.groupValues?.getOrNull(1)
                        ?.let(::parseDecimalSafe)
                        ?.takeIf { it in BigDecimal.ZERO..HUNDRED }
                    val gstFromRatio = if (gstFromParens == null && taxableAmt != null && taxableAmt > BigDecimal.ZERO) {
                        parseAmount(totalTaxCell, isDotMatrix)?.let { taxVal ->
                            InvoiceMathVerifier.snapToGstSlab(
                                taxVal.multiply(HUNDRED).divide(taxableAmt, 4, RoundingMode.HALF_UP),
                            )
                        }
                    } else {
                        null
                    }
                    val gst = gstFromParens ?: gstFromRatio ?: resolvedGst
                    val divisor = BigDecimal.ONE.add(gst.divide(HUNDRED, 6, RoundingMode.HALF_UP))
                    val rateExcl = mrp.divide(divisor, 2, RoundingMode.HALF_UP)
                    val grossExcl = InvoiceMathVerifier.round2(qty.multiply(rateExcl))
                    val lineDisc = if (taxableAmt != null) {
                        InvoiceMathVerifier.round2(grossExcl.subtract(taxableAmt).max(BigDecimal.ZERO))
                    } else {
                        val discPct = parsePercent(cols[ColumnRole.DISC].orEmpty(), isDotMatrix) ?: BigDecimal.ZERO
                        InvoiceMathVerifier.round2(grossExcl.multiply(discPct).divide(HUNDRED, 6, RoundingMode.HALF_UP))
                    }
                    ExtractedInvoiceLine(
                        lineNumber = result.size + 1,
                        rawDescription = cleanDesc,
                        qty = qty,
                        purchaseRate = rateExcl,
                        lineDiscount = lineDisc,
                        hsnCode = hsn,
                        gstRate = InvoiceMathVerifier.round2(gst),
                        lineTotal = InvoiceMathVerifier.round2(amount),
                        unit = normalizedUnit,
                        mrp = InvoiceMathVerifier.round2(mrp),
                        isTaxCreditable = true,
                    )
                }

                "bajaj_dms" -> {
                    // Bhagwati Electric: Rate w Gst (dealer price -> blank MRP!), Rate w/o Gst, Sch%, Sch val, Line Amount.
                    val rateWoGst = parseAmount(rateCell, isDotMatrix) ?: BigDecimal.ZERO
                    val schVal = parseAmount(cols[ColumnRole.SCH_VAL].orEmpty(), isDotMatrix)
                    val schPct = parsePercent(cols[ColumnRole.SCH_DISC].orEmpty(), isDotMatrix) ?: BigDecimal.ZERO
                    val gross = InvoiceMathVerifier.round2(qty.multiply(rateWoGst))
                    val lineDisc = when {
                        schVal != null && schVal > BigDecimal.ZERO -> InvoiceMathVerifier.round2(schVal)
                        schPct > BigDecimal.ZERO -> InvoiceMathVerifier.round2(gross.multiply(schPct).divide(HUNDRED, 6, RoundingMode.HALF_UP))
                        else -> ZERO_2
                    }
                    ExtractedInvoiceLine(
                        lineNumber = result.size + 1,
                        rawDescription = cleanDesc,
                        qty = qty,
                        purchaseRate = InvoiceMathVerifier.round2(rateWoGst),
                        lineDiscount = lineDisc,
                        hsnCode = hsn,
                        gstRate = InvoiceMathVerifier.round2(resolvedGst),
                        lineTotal = InvoiceMathVerifier.round2(amount),
                        unit = normalizedUnit,
                        mrp = null,
                        isTaxCreditable = true,
                    )
                }

                "memo_om_sai_ram" -> {
                    // Om Sai Ram No:13 quirk: Amount stays undiscounted even when Dis% > 0; footer deducts total Disc.
                    val price = parseAmount(rateCell, isDotMatrix) ?: BigDecimal.ZERO
                    val discPct = parsePercent(cols[ColumnRole.DISC].orEmpty(), isDotMatrix) ?: BigDecimal.ZERO
                    val gross = InvoiceMathVerifier.round2(qty.multiply(price))
                    val lineDisc = if (discPct > BigDecimal.ZERO) {
                        InvoiceMathVerifier.round2(gross.multiply(discPct).divide(HUNDRED, 6, RoundingMode.HALF_UP))
                    } else {
                        ZERO_2
                    }
                    ExtractedInvoiceLine(
                        lineNumber = result.size + 1,
                        rawDescription = cleanDesc,
                        qty = qty,
                        purchaseRate = InvoiceMathVerifier.round2(price),
                        lineDiscount = lineDisc,
                        hsnCode = null,
                        gstRate = ZERO_2,
                        lineTotal = InvoiceMathVerifier.round2(amount),
                        unit = normalizedUnit,
                        mrp = null,
                        isTaxCreditable = false,
                    )
                }

                else -> {
                    // Generic / Busy / Mahalaxmi-Anjali / Credit Memo 982 / Estimate CR/15 & CR/29.
                    val rate = parseAmount(rateCell, isDotMatrix)
                        ?: parseAmount(rateInclCell, isDotMatrix)
                        ?: parseAmount(dpCell, isDotMatrix)
                        ?: BigDecimal.ZERO
                    val discPct = parsePercent(cols[ColumnRole.DISC].orEmpty(), isDotMatrix) ?: BigDecimal.ZERO
                    val gross = InvoiceMathVerifier.round2(qty.multiply(rate))
                    val lineDisc = if (discPct > BigDecimal.ZERO) {
                        InvoiceMathVerifier.round2(gross.multiply(discPct).divide(HUNDRED, 6, RoundingMode.HALF_UP))
                    } else {
                        ZERO_2
                    }
                    val mrp = parseAmount(mrpCell, isDotMatrix) ?: parseAmount(rateInclCell, isDotMatrix)
                    ExtractedInvoiceLine(
                        lineNumber = result.size + 1,
                        rawDescription = cleanDesc,
                        qty = qty,
                        purchaseRate = InvoiceMathVerifier.round2(rate),
                        lineDiscount = lineDisc,
                        hsnCode = if (isUnbilled) null else hsn,
                        gstRate = if (isUnbilled) ZERO_2 else InvoiceMathVerifier.round2(resolvedGst),
                        lineTotal = InvoiceMathVerifier.round2(amount),
                        unit = normalizedUnit,
                        mrp = if (isUnbilled) null else mrp?.let(InvoiceMathVerifier::round2),
                        isTaxCreditable = !isUnbilled,
                    )
                }
            }

            result.add(line)
        }
        return result
    }

    private fun isInlineTaxOrAdjustmentRow(lower: String): Boolean =
        lower.startsWith("output cgst") || lower.startsWith("output sgst") || lower.startsWith("output igst") ||
            lower.startsWith("cgst @") || lower.startsWith("sgst @") || lower.startsWith("igst @") ||
            lower == "cgst" || lower == "sgst" || lower == "igst" ||
            lower.startsWith("less :") || lower.startsWith("less:") || lower.startsWith("less ") ||
            lower.startsWith("round off") || lower.startsWith("rounded off") || lower.startsWith("r/off") ||
            lower.startsWith("add : cgst") || lower.startsWith("add : sgst") || lower.startsWith("add: cgst") ||
            lower.startsWith("add: sgst") || lower.startsWith("add : freig") || lower.startsWith("add : packing")

    private fun isWrappedDescriptionContinuation(text: String, amount: BigDecimal?, qty: BigDecimal?): Boolean {
        if (amount != null || qty != null) return false
        val t = text.trim()
        if (t.length < 2 || t.length > 80) return false
        val lower = t.lowercase()
        if (footerStopKeywords.any { lower.contains(it) }) return false
        return t.any { it.isLetter() }
    }

    private fun splitBodyAndFooter(rows: List<OcrRow>, startIdx: Int): Pair<List<OcrRow>, Int> {
        val body = mutableListOf<OcrRow>()
        for (i in startIdx until rows.size) {
            val lower = rows[i].text.lowercase().trim()
            if (isFooterBoundary(lower, i, rows)) {
                return body to i
            }
            body.add(rows[i])
        }
        return body to rows.size
    }

    private fun isFooterBoundary(lower: String, rowIdx: Int, rows: List<OcrRow>): Boolean {
        if (footerStopKeywords.any { lower.contains(it) }) return true
        if (Regex("""^(?:disc(?:ount)?\.?\s*[:\-]?|less\s*[:\-]?\s*disc(?:ount)?\.?)\s""").containsMatchIn(lower)) return true
        if (Regex("""^(?:add\s*[:\-]?\s*)?(?:freig(?:ht)?|shipping|transport(?:ation)?(?:\s+charges?)?)\b""").containsMatchIn(lower)) return true
        // Tally's "Total  3 NOS  ₹ 8,935.00" or "Total  1 PC  2,950.00" line.
        if (Regex("""^total\b""").containsMatchIn(lower) && !lower.contains("total item")) return true
        // Dot-matrix Mahalaxmi-Anjali: standalone subtotal followed by Less Rounded Off.
        if (rowIdx + 1 < rows.size && rows[rowIdx + 1].text.lowercase().contains("round")) {
            val hasAlpha = lower.any { it.isLetter() }
            if (!hasAlpha && decimalNumberRegex.containsMatchIn(lower)) return true
        }
        return false
    }

    private fun extractFooter(rows: List<OcrRow>, startIdx: Int, templateId: String?): FooterSummary {
        var freight: BigDecimal? = null
        var packing: BigDecimal? = null
        var roundOff: BigDecimal? = null
        var footerDiscount: BigDecimal? = null
        var printedTotal: BigDecimal? = null
        var cgstRate: BigDecimal? = null
        var sgstRate: BigDecimal? = null
        var igstRate: BigDecimal? = null
        var sawRoundOff = false

        val isDotMatrix = templateId == "memo_mahalaxmi"

        for (i in startIdx until rows.size) {
            val text = rows[i].text.trim()
            val lower = text.lowercase()
            if (lower.contains("hsn/sac") && lower.contains("taxable")) break
            if (lower.contains("ratewise summary") || lower.contains("gst summary")) break
            if (lower.contains("bank name") || lower.contains("declaration") || lower.contains("terms &")) break

            // Capture invoice-level tax rate (e.g., Busy Metals "Add : CGST @ 2.50 %  291.83").
            val rowTaxAmt = extractLastAmount(text, isDotMatrix)
            val rowTaxNonZero = rowTaxAmt == null || rowTaxAmt.compareTo(BigDecimal.ZERO) != 0
            if (lower.contains("cgst") && !lower.contains("total") && rowTaxNonZero) {
                percentRegex.find(lower)?.groupValues?.getOrNull(1)?.let(::parseDecimalSafe)
                    ?.takeIf { it in BigDecimal.ZERO..HUNDRED }
                    ?.let { cgstRate = it }
            }
            if (lower.contains("sgst") && !lower.contains("total") && rowTaxNonZero) {
                percentRegex.find(lower)?.groupValues?.getOrNull(1)?.let(::parseDecimalSafe)
                    ?.takeIf { it in BigDecimal.ZERO..HUNDRED }
                    ?.let { sgstRate = it }
            }
            if (lower.contains("igst") && !lower.contains("total") && rowTaxNonZero) {
                percentRegex.find(lower)?.groupValues?.getOrNull(1)?.let(::parseDecimalSafe)
                    ?.takeIf { it in BigDecimal.ZERO..HUNDRED }
                    ?.let { igstRate = it }
            }

            when {
                freightLabelBoundaryRegex.containsMatchIn(text) -> {
                    extractFreightAmount(text, isDotMatrix)?.let { freight = it.abs() }
                }

                lower.contains("packing") -> {
                    extractLastAmount(text, isDotMatrix)?.let { packing = it.abs() }
                }

                lower.contains("round") || lower.contains("r/off") -> {
                    extractLastAmount(text, isDotMatrix)?.let { raw ->
                        val isNegative = lower.contains("less") || lower.contains("(-)") || raw < BigDecimal.ZERO
                        roundOff = if (isNegative) raw.abs().negate() else raw.abs()
                        sawRoundOff = true
                    }
                }

                (lower.startsWith("disc") || lower.contains(" disc.") || lower.contains(" discount") ||
                    lower.contains("less: disc") || lower.contains("less : disc") || lower.contains("less disc")) &&
                    !lower.contains("trade disc") && !lower.contains("other disc") && !lower.contains("special disc") -> {
                    extractLastAmount(text, isDotMatrix)?.let { amt ->
                        footerDiscount = amt.abs()
                    }
                }

                lower.contains("grand total") || lower.contains("net amount") || lower.contains("net payable") ||
                    lower.contains("invoice total") || lower.contains("bill total") ||
                    lower.contains("total payable") || lower.contains("amount payable") ||
                    lower.contains("bill balance") || lower.contains("calculated total") ||
                    Regex("""\btotal\s*:""").containsMatchIn(lower) ||
                    Regex("""\btotal\s+amount\b""").containsMatchIn(lower) ||
                    (Regex("""^total\b""").containsMatchIn(lower) && !lower.contains("total tax") && !lower.contains("total item") && !lower.contains("total qty") && !lower.contains("total quantity") && !lower.contains("total weight")) -> {
                    extractLastAmount(text, isDotMatrix)?.let { amt ->
                        if (amt > BigDecimal.ZERO) printedTotal = amt
                    }
                }

                // Dot-matrix fallback: standalone total right after a Round Off row.
                sawRoundOff && printedTotal == null && !text.any { it.isLetter() } -> {
                    extractLastAmount(text, isDotMatrix)?.let { amt ->
                        if (amt > BigDecimal.ZERO) printedTotal = amt
                    }
                }
            }
        }

        val isInterState = igstRate != null && igstRate!! > BigDecimal.ZERO && cgstRate == null && sgstRate == null
        val invoiceGstRate = when {
            igstRate != null && igstRate!! > BigDecimal.ZERO -> igstRate
            cgstRate != null && sgstRate != null -> cgstRate!!.add(sgstRate!!)
            cgstRate != null -> cgstRate!!.multiply(TWO)
            sgstRate != null -> sgstRate!!.multiply(TWO)
            else -> null
        }

        return FooterSummary(
            freight = freight?.let(InvoiceMathVerifier::round2),
            packing = packing?.let(InvoiceMathVerifier::round2),
            roundOff = roundOff?.let(InvoiceMathVerifier::round2),
            footerDiscount = footerDiscount?.let(InvoiceMathVerifier::round2),
            invoiceGstRate = invoiceGstRate?.let(InvoiceMathVerifier::round2),
            printedBillTotal = printedTotal?.let(InvoiceMathVerifier::round2),
            isInterState = isInterState,
        )
    }

    private fun parseHsnSummaryGstMap(rows: List<OcrRow>, startIdx: Int): Map<String, BigDecimal> {
        var summaryStart = -1
        for (i in startIdx until rows.size) {
            val lower = rows[i].text.lowercase()
            if ((lower.contains("hsn/sac") || lower.contains("hsn")) &&
                (lower.contains("taxable") || lower.contains("central tax") || lower.contains("cgst"))
            ) {
                summaryStart = i + 1
                break
            }
        }
        if (summaryStart < 0) return emptyMap()

        val map = mutableMapOf<String, BigDecimal>()
        for (i in summaryStart until rows.size) {
            val text = rows[i].text.trim()
            val lower = text.lowercase()
            if (lower.startsWith("total") || lower.contains("tax amount (in words)") || lower.contains("declaration")) break
            val hsn = hsnTokenRegex.find(text)?.groupValues?.getOrNull(1) ?: continue
            val pcts = percentRegex.findAll(text)
                .mapNotNull { parseDecimalSafe(it.groupValues[1]) }
                .filter { it in BigDecimal.ZERO..BigDecimal("28") }
                .toList()
            if (pcts.isEmpty()) continue
            val totalRate = when {
                pcts.size >= 2 -> pcts[0].add(pcts[1]) // CGST% + SGST%
                else -> {
                    val single = pcts[0]
                    // Guard against single IGST vs half CGST.
                    if (lower.contains("igst")) single else single.multiply(TWO)
                }
            }
            if (totalRate <= BigDecimal("28")) {
                map[hsn] = InvoiceMathVerifier.round2(totalRate)
            }
        }
        return map
    }

    private fun isBuyerAtTop(rows: List<OcrRow>, headerRowIdx: Int, rawText: String): Boolean {
        val topText = rows.take(headerRowIdx.coerceAtMost(5)).joinToString("\n") { it.text }.lowercase()
        val fullLower = rawText.lowercase()
        if (fullLower.contains("om sai ram") || fullLower.contains("mahalaxmi-anjali")) return false
        val hasGstin = gstinRegex.containsMatchIn(rawText.uppercase())
        if (hasGstin) return false
        return topText.contains("estimate") || topText.contains("credit memo") ||
            topText.contains("m/s.") || topText.contains("m/s ")
    }

    private fun extractSupplierName(rows: List<OcrRow>, headerRowIdx: Int): String? {
        val limit = headerRowIdx.coerceAtMost(8)
        for (i in 0 until limit) {
            val raw = rows[i].text.trim().replace("|", "").replace(Regex("""\s+"""), " ").trim()
            val lower = raw.lowercase()
            if (raw.length < 3 || !raw.any { it.isLetter() }) continue
            if (headerSkipSupplierWords.any { lower.contains(it) }) continue
            if (lower.startsWith("jn ") || lower.startsWith("no ") || lower.startsWith("no:")) continue
            return raw.take(120)
        }
        return null
    }

    private fun extractInvoiceNo(rows: List<OcrRow>, headerRowIdx: Int, rawText: String): String? {
        val topRows = rows.take((headerRowIdx + 1).coerceAtMost(rows.size))
        val topText = topRows.joinToString("\n") { it.text }

        // Check Tally split-line pattern: row says "Invoice No" (often beside "Dated") and next row holds the actual number.
        for (i in 0 until (topRows.size - 1)) {
            val curLower = topRows[i].text.lowercase()
            if (curLower.contains("invoice no") || curLower.contains("invoice no.")) {
                val inline = invoiceNoInlineRegexes.first().find(topRows[i].text)?.groupValues?.getOrNull(1)
                if (inline != null && inline.any(Char::isDigit) && inline.lowercase() !in setOf("dated", "date", "delivery", "no")) {
                    return inline.trim()
                }
                val invoiceSpan = topRows[i].spans.firstOrNull { it.text.lowercase().contains("invoice") }
                    ?: topRows[i].spans.firstOrNull()
                if (invoiceSpan != null) {
                    val nextRowCandidate = topRows[i + 1].spans
                        .filter { kotlin.math.abs(it.box.left - invoiceSpan.box.left) <= 180 }
                        .minByOrNull { kotlin.math.abs(it.box.left - invoiceSpan.box.left) }
                        ?.text
                        ?.trim()
                    if (nextRowCandidate != null && nextRowCandidate.any(Char::isDigit) &&
                        extractDateIso(nextRowCandidate) == null
                    ) {
                        return nextRowCandidate.take(50)
                    }
                }
            }
        }

        for (regex in invoiceNoInlineRegexes) {
            val candidate = regex.find(topText)?.groupValues?.getOrNull(1)?.trim()
                ?.replace(Regex("""\s+"""), "")
            if (candidate != null && candidate.any { it.isDigit() } &&
                candidate.lowercase() !in setOf("dated", "date", "delivery", "note")
            ) {
                return candidate.take(50)
            }
        }
        return invoiceNoInlineRegexes.firstNotNullOfOrNull { r ->
            r.find(rawText)?.groupValues?.getOrNull(1)?.trim()?.takeIf { it.any(Char::isDigit) }
        }
    }

    internal fun extractDateIso(text: String): String? {
        dateIsoRegex.find(text)?.let { m ->
            val y = m.groupValues[1].toIntOrNull() ?: return@let
            val mo = m.groupValues[2].toIntOrNull() ?: return@let
            val d = m.groupValues[3].toIntOrNull() ?: return@let
            runCatching { LocalDate.of(y, mo, d).toString() }.getOrNull()?.let { return it }
        }
        dateDmyMonthRegex.find(text)?.let { m ->
            val d = m.groupValues[1].toIntOrNull() ?: return@let
            val month = parseMonthAbbr(m.groupValues[2]) ?: return@let
            val rawYear = m.groupValues[3].toIntOrNull() ?: return@let
            val y = if (rawYear < 100) 2000 + rawYear else rawYear
            runCatching { LocalDate.of(y, month, d).toString() }.getOrNull()?.let { return it }
        }
        dateDmyNumericRegex.find(text)?.let { m ->
            val d = m.groupValues[1].toIntOrNull() ?: return@let
            val mo = m.groupValues[2].toIntOrNull() ?: return@let
            val y = m.groupValues[3].toIntOrNull() ?: return@let
            runCatching { LocalDate.of(y, mo, d).toString() }.getOrNull()?.let { return it }
        }
        return null
    }

    private fun parseMonthAbbr(token: String): Month? = when (token.lowercase().take(3)) {
        "jan" -> Month.JANUARY
        "feb" -> Month.FEBRUARY
        "mar" -> Month.MARCH
        "apr" -> Month.APRIL
        "may" -> Month.MAY
        "jun" -> Month.JUNE
        "jul" -> Month.JULY
        "aug" -> Month.AUGUST
        "sep" -> Month.SEPTEMBER
        "oct" -> Month.OCTOBER
        "nov" -> Month.NOVEMBER
        "dec" -> Month.DECEMBER
        else -> null
    }

    private fun cleanDescription(descCell: String, srNoCell: String): String {
        var cleaned = descCell.trim()
        // Strip accidental leading serial number merged into description.
        if (srNoCell.isBlank()) {
            cleaned = cleaned.replace(Regex("""^\d{1,3}[.)]?\s+"""), "")
        }
        return cleaned.replace(Regex("""\s+"""), " ").trim()
    }

    internal fun detectInterStateFromText(rawText: String): Boolean {
        if (!activeIgstRegex.containsMatchIn(rawText)) return false
        return !activeCgstSgstRegex.containsMatchIn(rawText)
    }

    private fun extractFreightAmount(text: String, isDotMatrix: Boolean): BigDecimal? {
        val labelMatch = freightLabelBoundaryRegex.find(text) ?: return null
        val afterLabel = text.substring(labelMatch.range.last + 1)
        if (afterLabel.isBlank()) return null
        val cleaned = if (isDotMatrix) fixDotMatrixDigits(afterLabel) else afterLabel
        val explicitCurrency = explicitCurrencyAmountRegex.findAll(cleaned).lastOrNull()
        if (explicitCurrency != null) {
            return parseDecimalSafe(explicitCurrency.groupValues[1])?.abs()
        }
        if (freightMetadataNoiseRegex.containsMatchIn(text)) return null
        val withoutPlates = plateTokenRegex.replace(cleaned, " ")
        val candidate = decimalNumberRegex.findAll(withoutPlates).lastOrNull { match ->
            val start = match.range.first
            val end = match.range.last
            val charBefore = if (start > 0) withoutPlates[start - 1] else ' '
            val charAfter = if (end + 1 < withoutPlates.length) withoutPlates[end + 1] else ' '
            val attachedToAlphaNum = charBefore.isLetterOrDigit() || charAfter.isLetterOrDigit()
            val rawNum = match.groupValues[2]
            val digitsOnly = rawNum.filter { it.isDigit() }
            val looksLikePhone = !rawNum.contains('.') && digitsOnly.length >= 10
            !attachedToAlphaNum && !looksLikePhone
        } ?: return null
        return parseDecimalSafe(candidate.groupValues[2])?.abs()
    }

    internal fun parseQtyAndUnit(raw: String, isDotMatrix: Boolean): Pair<BigDecimal?, String?> {
        if (raw.isBlank()) return null to null
        val cleaned = if (isDotMatrix) fixDotMatrixDigits(raw) else raw
        val match = Regex("""([0-9]{1,3}(?:,[0-9]{2,3})+(?:\.[0-9]{1,3})?|[0-9]+(?:\.[0-9]{1,3})?)\s*([A-Za-z.]{1,6})?""").find(cleaned)
            ?: return null to null
        val qty = parseDecimalSafe(match.groupValues[1]) ?: return null to null
        val unit = match.groupValues[2].trim().takeIf { it.isNotEmpty() }
        return qty to unit
    }

    private fun normalizeUnit(raw: String?): String? {
        if (raw.isNullOrBlank()) return null
        val key = raw.trim().lowercase().trimEnd('.')
        return unitMap[key] ?: unitMap[raw.trim().lowercase()] ?: key.take(8)
    }

    private fun parseAmount(raw: String, isDotMatrix: Boolean): BigDecimal? {
        if (raw.isBlank()) return null
        val cleaned = if (isDotMatrix) fixDotMatrixDigits(raw) else raw
        val match = decimalNumberRegex.find(cleaned) ?: return null
        val negative = match.groupValues[1].isNotBlank()
        val num = parseDecimalSafe(match.groupValues[2]) ?: return null
        return if (negative) num.negate() else num
    }

    private fun extractLastAmount(raw: String, isDotMatrix: Boolean): BigDecimal? {
        if (raw.isBlank()) return null
        val cleaned = if (isDotMatrix) fixDotMatrixDigits(raw) else raw
        val match = decimalNumberRegex.findAll(cleaned).lastOrNull() ?: return null
        val negative = match.groupValues[1].isNotBlank()
        val num = parseDecimalSafe(match.groupValues[2]) ?: return null
        return if (negative) num.negate() else num
    }

    internal fun parsePercent(raw: String, isDotMatrix: Boolean): BigDecimal? {
        if (raw.isBlank()) return null
        val cleaned = if (isDotMatrix) fixDotMatrixDigits(raw) else raw
        val pctMatch = percentRegex.find(cleaned)
        if (pctMatch != null) {
            return parseDecimalSafe(pctMatch.groupValues[1])
                ?.takeIf { it >= BigDecimal.ZERO && it <= HUNDRED }
        }
        if (cleaned.contains('%')) return null
        if (currencyMarkerRegex.containsMatchIn(cleaned) || cleaned.any { it.isLetter() }) return null
        val bareMatch = barePercentTokenRegex.find(cleaned) ?: return null
        return parseDecimalSafe(bareMatch.groupValues[1])
            ?.takeIf { it >= BigDecimal.ZERO && it <= HUNDRED }
    }

    private fun parseDecimalSafe(raw: String): BigDecimal? =
        runCatching { BigDecimal(raw.replace(",", "").trim()) }.getOrNull()

    private fun fixDotMatrixDigits(raw: String): String =
        raw.replace(Regex("""(?<=\d)[Oo](?=[\d.])|(?<=[\d.])[Oo](?=\d)"""), "0")
            .replace(Regex("""(?<=\d)[lI](?=[\d.])|(?<=[\d.])[lI](?=\d)"""), "1")
}
