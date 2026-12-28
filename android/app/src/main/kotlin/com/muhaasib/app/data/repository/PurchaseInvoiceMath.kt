package com.muhaasib.app.data.repository

import java.math.BigDecimal
import java.math.BigInteger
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
    private val LONG_MIN_BIG = BigInteger.valueOf(Long.MIN_VALUE)
    private val LONG_MAX_BIG = BigInteger.valueOf(Long.MAX_VALUE)

    fun round2(value: BigDecimal): BigDecimal = value.setScale(2, RoundingMode.HALF_UP)

    fun toPaise(value: BigDecimal): Long =
        toPaiseBigInt(value).coerceIn(LONG_MIN_BIG, LONG_MAX_BIG).toLong()

    fun fromPaise(paise: Long): BigDecimal =
        BigDecimal.valueOf(paise).divide(HUNDRED, 2, RoundingMode.HALF_UP)

    private fun toPaiseBigInt(value: BigDecimal): BigInteger =
        round2(value).multiply(HUNDRED).setScale(0, RoundingMode.HALF_UP).toBigInteger()

    private fun fromPaiseBigInt(paise: BigInteger): BigDecimal =
        BigDecimal(paise).divide(HUNDRED, 2, RoundingMode.HALF_UP)

    private fun allocateProportionalPaiseBigInt(
        totalPaise: BigInteger,
        weights: List<BigInteger>,
    ): List<BigInteger> {
        val count = weights.size
        if (count == 0 || totalPaise == BigInteger.ZERO) {
            return List(count) { BigInteger.ZERO }
        }

        var totalWeight = BigInteger.ZERO
        var largestIndex = 0
        var largestWeight = weights[0]
        for (i in 0 until count) {
            val w = weights[i]
            require(w >= BigInteger.ZERO) { "Allocation weights cannot be negative." }
            totalWeight = totalWeight.add(w)
            if (w > largestWeight) {
                largestWeight = w
                largestIndex = i
            }
        }

        if (totalWeight <= BigInteger.ZERO) {
            return List(count) { if (it == 0) totalPaise else BigInteger.ZERO }
        }

        val allocated = MutableList(count) { BigInteger.ZERO }
        var allocatedSum = BigInteger.ZERO
        for (i in 0 until count) {
            // BigInteger.divide truncates toward zero, matching RoundingMode.DOWN.
            val truncated = totalPaise.multiply(weights[i]).divide(totalWeight)
            allocated[i] = truncated
            allocatedSum = allocatedSum.add(truncated)
        }

        val remainder = totalPaise.subtract(allocatedSum)
        allocated[largestIndex] = allocated[largestIndex].add(remainder)
        return allocated
    }

    fun allocateProportionalPaise(totalPaise: Long, weights: List<Long>): LongArray {
        val count = weights.size
        val result = LongArray(count)
        if (count == 0 || totalPaise == 0L) return result
        val bigWeights = weights.map {
            require(it >= 0L) { "Allocation weights cannot be negative." }
            BigInteger.valueOf(it)
        }
        val shares = allocateProportionalPaiseBigInt(BigInteger.valueOf(totalPaise), bigWeights)
        for (i in 0 until count) {
            result[i] = shares[i].coerceIn(LONG_MIN_BIG, LONG_MAX_BIG).toLong()
        }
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

        val subtotalWeights = baseLines.map { toPaiseBigInt(it.subtotal) }
        val weights = if (subtotalWeights.any { it > BigInteger.ZERO }) {
            subtotalWeights
        } else {
            baseLines.map {
                it.input.qty.multiply(THOUSAND).setScale(0, RoundingMode.HALF_UP).toBigInteger()
            }
        }

        val freightShares = allocateProportionalPaiseBigInt(toPaiseBigInt(rFreight), weights)
        val discountShares = allocateProportionalPaiseBigInt(toPaiseBigInt(rDiscount), weights)
        val headerTaxShares = allocateProportionalPaiseBigInt(toPaiseBigInt(rHeaderTax), weights)
        val otherShares = allocateProportionalPaiseBigInt(toPaiseBigInt(rOther), weights)

        val allocated = mutableListOf<AllocatedInvoiceLinePreview>()
        var totalSubtotal = ZERO_2
        var totalLineDiscount = ZERO_2
        var totalCreditableTax = ZERO_2
        var totalLineNonCreditableTax = ZERO_2
        var totalLanded = ZERO_2
        var totalAmount = ZERO_2

        for (i in baseLines.indices) {
            val b = baseLines[i]
            val allocFreight = fromPaiseBigInt(freightShares[i])
            val allocDiscount = fromPaiseBigInt(discountShares[i])
            val allocHeaderTax = fromPaiseBigInt(headerTaxShares[i])
            val allocOther = fromPaiseBigInt(otherShares[i])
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
