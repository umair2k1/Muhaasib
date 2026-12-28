package com.muhaasib.app.core.printing

import java.io.ByteArrayOutputStream
import java.math.BigDecimal
import java.math.RoundingMode
import java.nio.charset.StandardCharsets
import java.text.BreakIterator
import java.util.Locale

data class PrintableReceiptLine(
    val name: String,
    val qty: BigDecimal,
    val unitPrice: BigDecimal,
    val lineTotal: BigDecimal,
    val hsnCode: String? = null,
    val isGift: Boolean = false,
    val unitLabel: String? = null,
    val discountAmount: BigDecimal = BigDecimal.ZERO,
)

data class PrintableReceiptPayment(
    val paymentMode: String,
    val amount: BigDecimal,
    val paymentReference: String? = null,
    val pendingVerification: Boolean = false,
)

data class PrintableReceipt(
    val shopName: String,
    val branchName: String,
    val shopAddress: String? = null,
    val shopPhone: String? = null,
    val shopGstin: String? = null,
    val invoiceNumber: String,
    val invoiceLabel: String = "TAX INVOICE",
    val dateTimeText: String,
    val customerName: String = "Walk-in Customer",
    val lines: List<PrintableReceiptLine>,
    val invoiceDiscount: BigDecimal = BigDecimal.ZERO,
    val cgstAmount: BigDecimal = BigDecimal.ZERO,
    val sgstAmount: BigDecimal = BigDecimal.ZERO,
    val igstAmount: BigDecimal = BigDecimal.ZERO,
    val grandTotal: BigDecimal,
    val amountPaid: BigDecimal,
    val balanceDue: BigDecimal,
    val payments: List<PrintableReceiptPayment>,
    val isOfflinePendingSync: Boolean = false,
    val isProvisionalNumber: Boolean = false,
    val footerNote: String? = null,
)

/**
 * Pure Kotlin ESC/POS receipt builder (58mm = 32 chars, 80mm = 48 chars).
 * Works entirely offline without Android framework dependencies so output is JVM unit-testable.
 */
object EscPosReceiptFormatter {
    private val CMD_INIT = byteArrayOf(0x1B, 0x40)
    private val CMD_ALIGN_LEFT = byteArrayOf(0x1B, 0x61, 0x00)
    private val CMD_ALIGN_CENTER = byteArrayOf(0x1B, 0x61, 0x01)
    private val CMD_BOLD_ON = byteArrayOf(0x1B, 0x45, 0x01)
    private val CMD_BOLD_OFF = byteArrayOf(0x1B, 0x45, 0x00)
    private val CMD_FEED_CUT = byteArrayOf(0x0A, 0x0A, 0x0A, 0x1D, 0x56, 0x42, 0x00)

    fun formatPlainText(
        receipt: PrintableReceipt,
        charsPerLine: Int = 32,
        asciiOnly: Boolean = true,
    ): String {
        val width = charsPerLine.coerceAtLeast(24)
        val sep = "-".repeat(width)
        val sb = StringBuilder()

        fun formatText(text: String): String =
            if (asciiOnly) sanitizeAscii(text) else text.replace('\t', ' ').replace("\r", "").replace("\n", " ")

        fun center(text: String) {
            val clean = formatText(text)
            val clusters = graphemeClusters(clean)
            if (clusters.size >= width) {
                sb.appendLine(clusters.take(width).joinToString(""))
            } else {
                val pad = (width - clusters.size) / 2
                sb.appendLine(" ".repeat(pad) + clean)
            }
        }

        fun leftRight(left: String, right: String) {
            val l = formatText(left)
            val r = formatText(right)
            val lClusters = graphemeClusters(l)
            val rClusters = graphemeClusters(r)
            if (lClusters.size + rClusters.size + 1 <= width) {
                sb.appendLine(l + " ".repeat(width - lClusters.size - rClusters.size) + r)
            } else if (rClusters.size + 1 <= width - 6) {
                val maxLeft = (width - rClusters.size - 1).coerceAtLeast(4)
                sb.appendLine(lClusters.take(maxLeft).joinToString("") + " " + r)
            } else {
                sb.appendLine(lClusters.take(width).joinToString(""))
                for (chunk in rClusters.chunked((width - 2).coerceAtLeast(1))) {
                    sb.appendLine("  " + chunk.joinToString(""))
                }
            }
        }

        center(receipt.shopName.ifBlank { receipt.branchName })
        if (receipt.branchName.isNotBlank() && !receipt.branchName.equals(receipt.shopName, ignoreCase = true)) {
            center(receipt.branchName)
        }
        receipt.shopAddress?.takeIf { it.isNotBlank() }?.let { center(it) }
        receipt.shopPhone?.takeIf { it.isNotBlank() }?.let { center("Ph: $it") }
        receipt.shopGstin?.takeIf { it.isNotBlank() }?.let { center("GSTIN: $it") }
        sb.appendLine(sep)
        center(receipt.invoiceLabel)
        leftRight("Inv:", receipt.invoiceNumber)
        leftRight("Date:", receipt.dateTimeText)
        leftRight("Cust:", receipt.customerName.ifBlank { "Walk-in" })
        if (receipt.isProvisionalNumber) {
            center("PROVISIONAL - RANGE NOT ALLOC")
        }
        sb.appendLine(sep)

        leftRight("Item", "Amt")
        for (line in receipt.lines) {
            val title = if (line.isGift) "${line.name} (GIFT)" else line.name
            sb.appendLine(takeGraphemes(formatText(title), width))
            val qtyText = line.qty.stripTrailingZeros().toPlainString() +
                (line.unitLabel?.takeIf { it.isNotBlank() }?.let { " $it" } ?: "")
            val effectiveUnitPrice = if (line.isGift) BigDecimal.ZERO else line.unitPrice
            val effectiveLineTotal = if (line.isGift) BigDecimal.ZERO else line.lineTotal
            val qtyDetail = "$qtyText x ${formatAmount(effectiveUnitPrice)}" +
                (line.hsnCode?.takeIf { it.isNotBlank() }?.let { " HSN:$it" } ?: "")
            leftRight("  $qtyDetail", formatAmount(effectiveLineTotal))
            if (!line.isGift && line.discountAmount > BigDecimal.ZERO) {
                leftRight("  Disc", "-${formatAmount(line.discountAmount)}")
            }
        }
        sb.appendLine(sep)

        if (receipt.invoiceDiscount > BigDecimal.ZERO) {
            leftRight("Discount", "-${formatAmount(receipt.invoiceDiscount)}")
        }
        if (receipt.cgstAmount > BigDecimal.ZERO) {
            leftRight("CGST (incl.)", formatAmount(receipt.cgstAmount))
        }
        if (receipt.sgstAmount > BigDecimal.ZERO) {
            leftRight("SGST (incl.)", formatAmount(receipt.sgstAmount))
        }
        if (receipt.igstAmount > BigDecimal.ZERO) {
            leftRight("IGST (incl.)", formatAmount(receipt.igstAmount))
        }
        leftRight("TOTAL (INR)", formatAmount(receipt.grandTotal))
        leftRight("Paid", formatAmount(receipt.amountPaid))
        if (receipt.balanceDue > BigDecimal.ZERO) {
            leftRight("Balance Due", formatAmount(receipt.balanceDue))
        }

        if (receipt.payments.isNotEmpty()) {
            sb.appendLine(sep)
            for (p in receipt.payments) {
                val tag = if (p.pendingVerification) " [PENDING]" else ""
                leftRight("${p.paymentMode}$tag", formatAmount(p.amount))
                p.paymentReference?.takeIf { it.isNotBlank() }?.let {
                    sb.appendLine(takeGraphemes(formatText("  Ref: $it"), width))
                }
            }
        }

        sb.appendLine(sep)
        if (receipt.isOfflinePendingSync) {
            center("OFFLINE COPY - PENDING SYNC")
        }
        if (receipt.payments.any { it.pendingVerification }) {
            center("UPI/Card awaiting verification")
        }
        receipt.footerNote?.takeIf { it.isNotBlank() }?.let { center(it) }
        center("Thank you!")
        return sb.toString()
    }

    fun buildEscPosBytes(receipt: PrintableReceipt, charsPerLine: Int = 32): ByteArray {
        val out = ByteArrayOutputStream()
        val text = formatPlainText(receipt, charsPerLine)
        out.write(CMD_INIT)
        out.write(CMD_ALIGN_CENTER)
        out.write(CMD_BOLD_ON)
        val lines = text.lines()
        if (lines.isNotEmpty()) {
            out.write(lines.first().toByteArray(StandardCharsets.US_ASCII))
            out.write(0x0A)
        }
        out.write(CMD_BOLD_OFF)
        out.write(CMD_ALIGN_LEFT)
        for (i in 1 until lines.size) {
            val line = lines[i]
            if (line.isNotEmpty() || i < lines.lastIndex) {
                out.write(line.toByteArray(StandardCharsets.US_ASCII))
                out.write(0x0A)
            }
        }
        out.write(CMD_FEED_CUT)
        return out.toByteArray()
    }

    fun buildTestReceipt(shopName: String, branchName: String, dateTimeText: String): PrintableReceipt =
        PrintableReceipt(
            shopName = shopName.ifBlank { "Muhaasib" },
            branchName = branchName.ifBlank { "Main" },
            invoiceNumber = "TEST-PRINT",
            invoiceLabel = "PRINTER TEST",
            dateTimeText = dateTimeText,
            customerName = "Test",
            lines = listOf(
                PrintableReceiptLine(
                    name = "Test Item",
                    qty = BigDecimal.ONE,
                    unitPrice = BigDecimal("10.00"),
                    lineTotal = BigDecimal("10.00"),
                ),
            ),
            grandTotal = BigDecimal("10.00"),
            amountPaid = BigDecimal("10.00"),
            balanceDue = BigDecimal.ZERO,
            payments = listOf(PrintableReceiptPayment("Cash", BigDecimal("10.00"))),
            footerNote = "ESC/POS printer connected",
        )

    fun containsNonAscii(receipt: PrintableReceipt): Boolean {
        val raw = formatPlainText(receipt, charsPerLine = 48, asciiOnly = false)
        return raw.any { it.code > 0x7F && it != '₹' }
    }

    private fun graphemeClusters(text: String): List<String> {
        if (text.isEmpty()) return emptyList()
        val iterator = BreakIterator.getCharacterInstance(Locale.ROOT)
        iterator.setText(text)
        val clusters = mutableListOf<String>()
        var start = iterator.first()
        var end = iterator.next()
        while (end != BreakIterator.DONE) {
            clusters.add(text.substring(start, end))
            start = end
            end = iterator.next()
        }
        return clusters
    }

    private fun takeGraphemes(text: String, maxCount: Int): String {
        if (maxCount <= 0 || text.isEmpty()) return ""
        val clusters = graphemeClusters(text)
        return if (clusters.size <= maxCount) text else clusters.take(maxCount).joinToString("")
    }

    private fun formatAmount(amount: BigDecimal): String =
        amount.setScale(2, RoundingMode.HALF_UP).toPlainString()

    private fun sanitizeAscii(input: String): String =
        buildString(input.length) {
            for (ch in input) {
                when {
                    ch == '₹' -> append("Rs.")
                    ch in ' '..'~' -> append(ch)
                    ch == '\t' -> append(' ')
                    else -> append('?')
                }
            }
        }
}
