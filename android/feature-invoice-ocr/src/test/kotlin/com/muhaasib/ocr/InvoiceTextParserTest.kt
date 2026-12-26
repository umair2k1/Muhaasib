package com.muhaasib.ocr

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Test
import java.math.BigDecimal

class InvoiceTextParserTest {

    @Test
    fun parses_indian_gst_invoice_header_and_tabular_lines() {
        val sample = """
            TAX INVOICE
            Shree Ganesh Electronics Pvt Ltd
            GSTIN: 27ABCDE1234F1Z5
            Phone: 9876543210
            Invoice No: SGE/26-27/0042
            Date: 15/12/2026
            Description HSN Qty Rate GST Amount
            1. Samsung Galaxy A15 85171300 2 pcs 14500.00 18% 29000.00
            2. Apple USB-C Cable 8544 5 pcs 850.00 18% 4250.00
            Freight: 250.00
            Discount: 500.00
            Grand Total: Rs. 38985.00
        """.trimIndent()

        val parsed = InvoiceTextParser.parse(sample)

        assertEquals("Shree Ganesh Electronics Pvt Ltd", parsed.supplierName)
        assertEquals("27ABCDE1234F1Z5", parsed.supplierGstin)
        assertEquals("9876543210", parsed.supplierPhone)
        assertEquals("SGE/26-27/0042", parsed.supplierInvoiceNo)
        assertEquals("2026-12-15", parsed.purchaseDateIso)
        assertEquals(BigDecimal("250.00"), parsed.freight)
        assertEquals(BigDecimal("500.00"), parsed.purchaseDiscount)
        assertEquals(BigDecimal("38985.00"), parsed.printedBillTotal)

        assertEquals(2, parsed.lines.size)
        val line1 = parsed.lines[0]
        assertEquals("Samsung Galaxy A15", line1.rawDescription)
        assertEquals("85171300", line1.hsnCode)
        assertEquals(BigDecimal("2"), line1.qty)
        assertEquals("pcs", line1.unit)
        assertEquals(BigDecimal("14500.00"), line1.purchaseRate)
        assertEquals(BigDecimal("18.00"), line1.gstRate)
        assertEquals(BigDecimal("29000.00"), line1.lineTotal)

        val line2 = parsed.lines[1]
        assertEquals("Apple USB-C Cable", line2.rawDescription)
        assertEquals("8544", line2.hsnCode)
        assertEquals(BigDecimal("5"), line2.qty)
        assertEquals(BigDecimal("850.00"), line2.purchaseRate)
    }

    @Test
    fun parses_iso_date_and_returns_empty_lines_for_blank_text() {
        val empty = InvoiceTextParser.parse("   \n  ")
        assertEquals(0, empty.lines.size)

        val iso = InvoiceTextParser.parse("Bill No: INV-9\nDate: 2026-11-03\nTotal Payable: 1200.50")
        assertEquals("INV-9", iso.supplierInvoiceNo)
        assertEquals("2026-11-03", iso.purchaseDateIso)
        assertNotNull(iso.printedBillTotal)
        assertEquals(BigDecimal("1200.50"), iso.printedBillTotal)
    }
}
