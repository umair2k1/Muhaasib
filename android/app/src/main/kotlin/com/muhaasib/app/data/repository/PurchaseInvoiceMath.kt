package com.muhaasib.app.data.repository

import java.math.BigDecimal
import java.math.RoundingMode

data class PurchaseInvoiceLineMathInput(
    val qty: BigDecimal,
    val purchaseRate: BigDecimal,
    val lineDiscount: BigDecimal = BigDecimal.ZERO,
    val gstRate: BigDecimal = BigDecimal.ZERO,
    val isTaxCreditable: Boolean = true,
)

data class AllocatedInvoiceLinePreview(
    val lineNumber: Int,
    val lineGross: BigDecimal,
    val lineDiscount: BigDecimal,
    val lineSubtotal: BigDecimal,
    val taxAmount: BigDecimal,
    val creditableTax: BigDecimal,
    val lineNonCreditableTax: BigDecimal,
    val allocatedFreight: BigDecimal,
    val allocatedPurchaseDiscount: BigDecimal,
    val allocatedNonCreditableTax: BigDecimal,
    val allocatedOtherAdjustments: BigDecimal,
    val totalNonCreditableTax: BigDecimal,
    val totalLandedCost: BigDecimal,
    val recognizedUnitCost: BigDecimal,
    val lineTotalAmount: BigDecimal,
)

data class PurchaseInvoicePreview(
    val lines: List<AllocatedInvoiceLinePreview>,
    val subtotal: BigDecimal,
    val lineDiscountTotal: BigDecimal,
    val freight: BigDecimal,
    val purchaseDiscount: BigDecimal,
    val headerNonCreditableTax: BigDecimal,
    val otherAdjustments: BigDecimal,
    val creditableTaxTotal: BigDecimal,
    val lineNonCreditableTaxTotal: BigDecimal,
    val nonCreditableTaxTotal: BigDecimal,
    val totalTax: BigDecimal,
    val totalLandedCost: BigDecimal,
    val totalAmount: BigDecimal,
    val printedBillTotal: BigDecimal?,
    val roundOffVariance: BigDecimal?,
    val amountPaid: BigDecimal,
    val outstandingAmount: BigDecimal,
)

/**
 * Pure BigDecimal / paise multi-line invoice allocation preview mirroring
 * `Muhaasib.Domain.Purchasing.PurchaseInvoiceAllocator` (`HALF_UP` == `MidpointRounding.AwayFromZero`).
 */
object PurchaseInvoiceMath {
    private val HUNDRED = BigDecimal(100)
    private val THOUSAND = BigDecimal(1000)
    private val ZERO_2 = BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP)

    fun round2(value: BigDecimal): BigDecimal = value.setScale(2, RoundingMode.HALF_UP)

    fun toPaise(value: BigDecimal): Long =
        round2(value).multiply(HUNDRED).setScale(0, RoundingMode.HALF_UP).longValueExact()

    fun fromPaise(paise: Long): BigDecimal =
        BigDecimal.valueOf(paise).divide(HUNDRED, 2, RoundingMode.HALF_UP)

    fun allocateProportionalPaise(totalPaise: Long, weights: List<Long>): LongArray {
        val count = weights.size
        val result = LongArray(count)
        if (count == 0 || totalPaise == 0L) return result

        var totalWeight = BigDecimal.ZERO
        var largestIndex = 0
        var largestWeight = weights[0]
        for (i in 0 until count) {
            val w = weights[i]
            require(w >= 0L) { "Allocation weights cannot be negative." }
            totalWeight = totalWeight.add(BigDecimal.valueOf(w))
            if (w > largestWeight) {
                largestWeight = w
                largestIndex = i
            }
        }

        if (totalWeight <= BigDecimal.ZERO) {
            result[0] = totalPaise
            return result
        }

        val totalDec = BigDecimal.valueOf(totalPaise)
        var allocatedSum = 0L
        for (i in 0 until count) {
            val weightDec = BigDecimal.valueOf(weights[i])
            val truncated = totalDec
                .multiply(weightDec)
                .divide(totalWeight, 0, RoundingMode.DOWN)
                .longValueExact()
            result[i] = truncated
            allocatedSum += truncated
        }

        val remainder = totalPaise - allocatedSum
        result[largestIndex] += remainder
        return result
    }

    fun calculate(
        lines: List<PurchaseInvoiceLineMathInput>,
        freight: BigDecimal = BigDecimal.ZERO,
        purchaseDiscount: BigDecimal = BigDecimal.ZERO,
        headerNonCreditableTax: BigDecimal = BigDecimal.ZERO,
        otherAdjustments: BigDecimal = BigDecimal.ZERO,
        printedBillTotal: BigDecimal? = null,
        amountPaid: BigDecimal = BigDecimal.ZERO,
    ): PurchaseInvoicePreview? {
        if (lines.isEmpty()) return null
        if (freight < BigDecimal.ZERO || purchaseDiscount < BigDecimal.ZERO || headerNonCreditableTax < BigDecimal.ZERO) {
            return null
        }
        if (printedBillTotal != null && printedBillTotal < BigDecimal.ZERO) return null
        if (amountPaid < BigDecimal.ZERO) return null

        val rFreight = round2(freight)
        val rDiscount = round2(purchaseDiscount)
        val rHeaderTax = round2(headerNonCreditableTax)
        val rOther = round2(otherAdjustments)
        val rPrinted = printedBillTotal?.let { round2(it) }
        val rPaid = round2(amountPaid)

        data class BaseLine(
            val input: PurchaseInvoiceLineMathInput,
            val gross: BigDecimal,
            val discount: BigDecimal,
            val subtotal: BigDecimal,
            val taxAmount: BigDecimal,
            val creditableTax: BigDecimal,
            val lineNonCreditableTax: BigDecimal,
        )

        val baseLines = lines.map { line ->
            if (line.qty <= BigDecimal.ZERO) return null
            if (line.purchaseRate < BigDecimal.ZERO || line.lineDiscount < BigDecimal.ZERO) return null
            if (line.gstRate < BigDecimal.ZERO || line.gstRate > HUNDRED) return null

            val gross = round2(line.purchaseRate.multiply(line.qty))
            val disc = round2(line.lineDiscount)
            if (disc > gross) return null

            val subtotal = round2(gross.subtract(disc))
            val gstRate = round2(line.gstRate)
            val taxAmount = if (gstRate > BigDecimal.ZERO) {
                round2(subtotal.multiply(gstRate).divide(HUNDRED, 10, RoundingMode.HALF_UP))
            } else {
                ZERO_2
            }
            val creditable = if (line.isTaxCreditable) taxAmount else ZERO_2
            val nonCreditable = if (line.isTaxCreditable) ZERO_2 else taxAmount
            BaseLine(line, gross, disc, subtotal, taxAmount, creditable, nonCreditable)
        }

        val subtotalWeights = baseLines.map { toPaise(it.subtotal) }
        val weights = if (subtotalWeights.any { it > 0L }) {
            subtotalWeights
        } else {
            baseLines.map {
                it.input.qty.multiply(THOUSAND).setScale(0, RoundingMode.HALF_UP).longValueExact()
            }
        }

        val freightShares = allocateProportionalPaise(toPaise(rFreight), weights)
        val discountShares = allocateProportionalPaise(toPaise(rDiscount), weights)
        val headerTaxShares = allocateProportionalPaise(toPaise(rHeaderTax), weights)
        val otherShares = allocateProportionalPaise(toPaise(rOther), weights)

        val allocated = mutableListOf<AllocatedInvoiceLinePreview>()
        var totalSubtotal = ZERO_2
        var totalLineDiscount = ZERO_2
        var totalCreditableTax = ZERO_2
        var totalLineNonCreditableTax = ZERO_2
        var totalLanded = ZERO_2
        var totalAmount = ZERO_2

        for (i in baseLines.indices) {
            val b = baseLines[i]
            val allocFreight = fromPaise(freightShares[i])
            val allocDiscount = fromPaise(discountShares[i])
            val allocHeaderTax = fromPaise(headerTaxShares[i])
            val allocOther = fromPaise(otherShares[i])
            val lineTotalNonCreditable = round2(b.lineNonCreditableTax.add(allocHeaderTax))
            val lineLanded = round2(
                b.subtotal
                    .add(allocFreight)
                    .subtract(allocDiscount)
                    .add(lineTotalNonCreditable)
                    .add(allocOther),
            )
            if (lineLanded < BigDecimal.ZERO) return null

            val unitCost = lineLanded.divide(b.input.qty, 2, RoundingMode.HALF_UP)
            val lineTotal = round2(lineLanded.add(b.creditableTax))

            allocated += AllocatedInvoiceLinePreview(
                lineNumber = i + 1,
                lineGross = b.gross,
                lineDiscount = b.discount,
                lineSubtotal = b.subtotal,
                taxAmount = b.taxAmount,
                creditableTax = b.creditableTax,
                lineNonCreditableTax = b.lineNonCreditableTax,
                allocatedFreight = allocFreight,
                allocatedPurchaseDiscount = allocDiscount,
                allocatedNonCreditableTax = allocHeaderTax,
                allocatedOtherAdjustments = allocOther,
                totalNonCreditableTax = lineTotalNonCreditable,
                totalLandedCost = lineLanded,
                recognizedUnitCost = unitCost,
                lineTotalAmount = lineTotal,
            )

            totalSubtotal = totalSubtotal.add(b.subtotal)
            totalLineDiscount = totalLineDiscount.add(b.discount)
            totalCreditableTax = totalCreditableTax.add(b.creditableTax)
            totalLineNonCreditableTax = totalLineNonCreditableTax.add(b.lineNonCreditableTax)
            totalLanded = totalLanded.add(lineLanded)
            totalAmount = totalAmount.add(lineTotal)
        }

        totalSubtotal = round2(totalSubtotal)
        totalLineDiscount = round2(totalLineDiscount)
        totalCreditableTax = round2(totalCreditableTax)
        totalLineNonCreditableTax = round2(totalLineNonCreditableTax)
        val nonCreditableTaxTotal = round2(totalLineNonCreditableTax.add(rHeaderTax))
        val totalTax = round2(totalCreditableTax.add(nonCreditableTaxTotal))
        totalLanded = round2(totalLanded)
        totalAmount = round2(totalAmount)
        val roundOff = rPrinted?.let { round2(it.subtract(totalAmount)) }
        val outstanding = round2(totalAmount.subtract(rPaid).max(ZERO_2))

        return PurchaseInvoicePreview(
            lines = allocated,
            subtotal = totalSubtotal,
            lineDiscountTotal = totalLineDiscount,
            freight = rFreight,
            purchaseDiscount = rDiscount,
            headerNonCreditableTax = rHeaderTax,
            otherAdjustments = rOther,
            creditableTaxTotal = totalCreditableTax,
            lineNonCreditableTaxTotal = totalLineNonCreditableTax,
            nonCreditableTaxTotal = nonCreditableTaxTotal,
            totalTax = totalTax,
            totalLandedCost = totalLanded,
            totalAmount = totalAmount,
            printedBillTotal = rPrinted,
            roundOffVariance = roundOff,
            amountPaid = rPaid,
            outstandingAmount = outstanding,
        )
    }
}
