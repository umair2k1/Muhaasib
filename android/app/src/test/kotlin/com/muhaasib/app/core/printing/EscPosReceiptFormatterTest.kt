package com.muhaasib.app.core.printing

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.math.BigDecimal

class EscPosReceiptFormatterTest {
    @Test
    fun formatPlainText_includesOfflineAndPendingVerificationNotices() {
        val receipt = PrintableReceipt(
            shopName = "Muhaasib Kitchenware",
            branchName = "Shop 1",
            shopGstin = "27AABCU9603R1ZM",
            invoiceNumber = "B01/26-27/000042",
            dateTimeText = "2026-12-25 14:30",
            customerName = "Ramesh Traders",
            lines = listOf(
                PrintableReceiptLine(
                    name = "Prestige Pressure Cooker 5L",
                    qty = BigDecimal("2"),
                    unitPrice = BigDecimal("1250.00"),
                    lineTotal = BigDecimal("2500.00"),
                    hsnCode = "7615",
                ),
            ),
            invoiceDiscount = BigDecimal("100.00"),
            grandTotal = BigDecimal("2400.00"),
            amountPaid = BigDecimal("2000.00"),
            balanceDue = BigDecimal("400.00"),
            payments = listOf(
                PrintableReceiptPayment(
                    paymentMode = "UPI",
                    amount = BigDecimal("2000.00"),
                    paymentReference = "UTR412345678901",
                    pendingVerification = true,
                ),
            ),
            isOfflinePendingSync = true,
        )

        val text58 = EscPosReceiptFormatter.formatPlainText(receipt, charsPerLine = 32)
        assertTrue(text58.contains("B01/26-27/000042"))
        assertTrue(text58.contains("OFFLINE COPY - PENDING SYNC"))
        assertTrue(text58.contains("UPI [PENDING]"))
        assertTrue(text58.contains("UTR412345678901"))
        assertTrue(text58.contains("UPI/Card awaiting verification"))
        assertTrue(text58.contains("Balance Due"))
        assertTrue(text58.lines().all { it.length <= 32 })

        val bytes = EscPosReceiptFormatter.buildEscPosBytes(receipt, charsPerLine = 48)
        assertEquals(0x1B.toByte(), bytes[0])
        assertEquals(0x40.toByte(), bytes[1])
        assertTrue(bytes.size > 100)
        assertFalse(text58.contains("PROVISIONAL"))
    }

    @Test
    fun formatPlainText_replacesRupeeSymbolWithAscii() {
        val receipt = PrintableReceipt(
            shopName = "Shop ₹",
            branchName = "Main",
            invoiceNumber = "B01/26-27/000001",
            dateTimeText = "2026-12-25",
            lines = listOf(PrintableReceiptLine("Pan", BigDecimal.ONE, BigDecimal("99.50"), BigDecimal("99.50"))),
            grandTotal = BigDecimal("99.50"),
            amountPaid = BigDecimal("99.50"),
            balanceDue = BigDecimal.ZERO,
            payments = listOf(PrintableReceiptPayment("Cash", BigDecimal("99.50"))),
        )
        val text = EscPosReceiptFormatter.formatPlainText(receipt, 32)
        assertTrue(text.contains("Rs."))
        assertFalse(text.contains("₹"))
    }

    @Test
    fun formatPlainText_unicodeModePreservesHindiAndUrdu() {
        val receipt = PrintableReceipt(
            shopName = "मुहासिब / محاسب",
            branchName = "मुख्य शाखा",
            invoiceNumber = "B01/26-27/000002",
            dateTimeText = "2026-12-25",
            customerName = "अहमद",
            lines = listOf(PrintableReceiptLine("प्रेशर कुकर", BigDecimal.ONE, BigDecimal("500.00"), BigDecimal("500.00"))),
            grandTotal = BigDecimal("500.00"),
            amountPaid = BigDecimal("500.00"),
            balanceDue = BigDecimal.ZERO,
            payments = listOf(PrintableReceiptPayment("Cash", BigDecimal("500.00"))),
        )
        val unicodeText = EscPosReceiptFormatter.formatPlainText(receipt, 36, asciiOnly = false)
        assertTrue(unicodeText.contains("मुहासिब / محاسب"))
        assertTrue(unicodeText.contains("प्रेशर कुकर"))
        assertTrue(unicodeText.contains("अहमद"))
    }

    @Test
    fun formatPlainText_wrapsLongRightHandValuesWithinLineWidth() {
        val receipt = PrintableReceipt(
            shopName = "Muhaasib",
            branchName = "Shop 1",
            invoiceNumber = "B01/26-27/000003",
            dateTimeText = "2026-12-25",
            customerName = "Abdul Rahman Mohammed Ibrahim Trading and General Supplies Private Limited",
            lines = listOf(PrintableReceiptLine("Item", BigDecimal.ONE, BigDecimal("10.00"), BigDecimal("10.00"))),
            grandTotal = BigDecimal("10.00"),
            amountPaid = BigDecimal("10.00"),
            balanceDue = BigDecimal.ZERO,
            payments = listOf(PrintableReceiptPayment("Cash", BigDecimal("10.00"))),
        )
        val text = EscPosReceiptFormatter.formatPlainText(receipt, charsPerLine = 32)
        assertTrue(text.contains("Abdul Rahman"))
        assertTrue(text.lines().all { it.length <= 32 })
    }
}
