package com.muhaasib.ocr

import java.math.BigDecimal
import java.math.RoundingMode

/**
 * Verifies deterministic or AI-extracted invoice lines using Muhaasib's confirmed Option A math
 * (mirroring backend `PurchaseInvoiceAllocator`):
 * - `lineSubtotal = round2(qty * purchaseRate - lineDiscount)`
 * - `cgst = sgst = round2(lineSubtotal * gstRate / 200)` when GST applies
 * - `computedGrandTotal = sum(lineSubtotal) + sum(lineTax) + freight - purchaseDiscount + otherAdjustments`
 *
 * Strictly uses [BigDecimal] with [RoundingMode.HALF_UP] — never Float/Double.
 */
data class MathVerificationResult(
    val verified: Boolean,
    val discrepancy: BigDecimal?,
    val computedTaxableTotal: BigDecimal,
    val computedTaxTotal: BigDecimal,
    val computedGrandTotal: BigDecimal,
    val printedGrandTotal: BigDecimal?,
    val notes: List<String> = emptyList(),
)

object InvoiceMathVerifier {

    private val TWO = BigDecimal("2")
    private val HUNDRED = BigDecimal("100")
    private val DEFAULT_TOLERANCE = BigDecimal("0.05")

    fun round2(value: BigDecimal): BigDecimal = value.setScale(2, RoundingMode.HALF_UP)

    fun verify(
        lines: List<ExtractedInvoiceLine>,
        freight: BigDecimal? = null,
        purchaseDiscount: BigDecimal? = null,
        otherAdjustments: BigDecimal? = null,
        printedBillTotal: BigDecimal? = null,
        isInterState: Boolean = false,
        tolerance: BigDecimal = DEFAULT_TOLERANCE,
    ): MathVerificationResult {
        if (lines.isEmpty()) {
            return MathVerificationResult(
                verified = false,
                discrepancy = printedBillTotal,
                computedTaxableTotal = BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP),
                computedTaxTotal = BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP),
                computedGrandTotal = BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP),
                printedGrandTotal = printedBillTotal?.let(::round2),
                notes = listOf("no_lines_extracted"),
            )
        }

        var taxableTotal = BigDecimal.ZERO
        var taxTotal = BigDecimal.ZERO
        val notes = mutableListOf<String>()

        for (line in lines) {
            val qty = line.qty
            val rate = line.purchaseRate
            if (qty == null || qty <= BigDecimal.ZERO || rate == null || rate < BigDecimal.ZERO) {
                notes.add("line_${line.lineNumber}_missing_qty_or_rate")
                return MathVerificationResult(
                    verified = false,
                    discrepancy = null,
                    computedTaxableTotal = round2(taxableTotal),
                    computedTaxTotal = round2(taxTotal),
                    computedGrandTotal = round2(taxableTotal + taxTotal),
                    printedGrandTotal = printedBillTotal?.let(::round2),
                    notes = notes,
                )
            }
            val discount = (line.lineDiscount ?: BigDecimal.ZERO).max(BigDecimal.ZERO)
            val gross = round2(qty.multiply(rate))
            if (discount > gross.add(tolerance)) {
                notes.add("line_${line.lineNumber}_discount_exceeds_gross")
                return MathVerificationResult(
                    verified = false,
                    discrepancy = null,
                    computedTaxableTotal = round2(taxableTotal),
                    computedTaxTotal = round2(taxTotal),
                    computedGrandTotal = round2(taxableTotal + taxTotal),
                    printedGrandTotal = printedBillTotal?.let(::round2),
                    notes = notes,
                )
            }
            val subtotal = round2(gross.subtract(discount).max(BigDecimal.ZERO))
            val gstRate = (line.gstRate ?: BigDecimal.ZERO).max(BigDecimal.ZERO)
            val lineTax = if (gstRate > BigDecimal.ZERO) {
                if (isInterState) {
                    round2(subtotal.multiply(gstRate).divide(HUNDRED, 6, RoundingMode.HALF_UP))
                } else {
                    val halfRate = gstRate.divide(TWO, 6, RoundingMode.HALF_UP)
                    val cgst = round2(subtotal.multiply(halfRate).divide(HUNDRED, 6, RoundingMode.HALF_UP))
                    val sgst = round2(subtotal.multiply(halfRate).divide(HUNDRED, 6, RoundingMode.HALF_UP))
                    cgst.add(sgst)
                }
            } else {
                BigDecimal.ZERO
            }
            taxableTotal = taxableTotal.add(subtotal)
            taxTotal = taxTotal.add(lineTax)
        }

        val computedGrand = round2(
            taxableTotal
                .add(taxTotal)
                .add(freight ?: BigDecimal.ZERO)
                .subtract(purchaseDiscount ?: BigDecimal.ZERO)
                .add(otherAdjustments ?: BigDecimal.ZERO),
        )
        val roundedPrinted = printedBillTotal?.let(::round2)
        val discrepancy = roundedPrinted?.let { round2(computedGrand.subtract(it)) }
        val verified = if (roundedPrinted != null && discrepancy != null) {
            discrepancy.abs() <= tolerance
        } else {
            // Without a printed grand total, cannot verify footer balance.
            notes.add("printed_grand_total_missing")
            false
        }

        if (!verified && discrepancy != null && discrepancy.abs() > tolerance) {
            notes.add("grand_total_mismatch")
        }

        return MathVerificationResult(
            verified = verified,
            discrepancy = discrepancy,
            computedTaxableTotal = round2(taxableTotal),
            computedTaxTotal = round2(taxTotal),
            computedGrandTotal = computedGrand,
            printedGrandTotal = roundedPrinted,
            notes = notes,
        )
    }

    /**
     * Snaps a raw tax percentage (computed from `totalTax / taxableAmt`) to the nearest Indian GST slab.
     */
    fun snapToGstSlab(rawPercent: BigDecimal): BigDecimal {
        val slabs = listOf(
            BigDecimal.ZERO,
            BigDecimal("3"),
            BigDecimal("5"),
            BigDecimal("12"),
            BigDecimal("18"),
            BigDecimal("28"),
        )
        return slabs.minByOrNull { it.subtract(rawPercent).abs() } ?: BigDecimal.ZERO
    }
}
