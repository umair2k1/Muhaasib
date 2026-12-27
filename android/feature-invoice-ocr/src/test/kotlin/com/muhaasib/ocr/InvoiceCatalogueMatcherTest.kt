package com.muhaasib.ocr

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.math.BigDecimal

class InvoiceCatalogueMatcherTest {

    private val catalogue = listOf(
        CatalogueCandidate(
            productId = "p1",
            productName = "Samsung Galaxy A15",
            productVariantId = "v1",
            variantName = "128GB Blue",
            sku = "SAM-A15-128",
            barcodes = listOf("8901234567890"),
            gstRate = BigDecimal("18"),
        ),
        CatalogueCandidate(
            productId = "p2",
            productName = "Apple USB-C Cable",
            sku = "APL-USBC-1M",
            barcodes = listOf("190198001234"),
            gstRate = BigDecimal("18"),
        ),
    )

    @Test
    fun exact_barcode_and_sku_matches_are_certain() {
        val byBarcode = InvoiceCatalogueMatcher.matchLine(
            ExtractedInvoiceLine(lineNumber = 1, rawDescription = "Item 8901234567890"),
            catalogue,
        )
        assertEquals(MatchKind.EXACT_BARCODE, byBarcode.matchStatus)
        assertEquals("p1", byBarcode.matchedProductId)
        assertEquals("v1", byBarcode.matchedProductVariantId)
        assertEquals(100, byBarcode.matchConfidencePercent)
        assertFalse(byBarcode.isUncertain)

        val bySku = InvoiceCatalogueMatcher.matchLine(
            ExtractedInvoiceLine(lineNumber = 2, rawDescription = "APL-USBC-1M"),
            catalogue,
        )
        assertEquals(MatchKind.EXACT_SKU, bySku.matchStatus)
        assertEquals("p2", bySku.matchedProductId)
        assertEquals(98, bySku.matchConfidencePercent)
        assertFalse(bySku.isUncertain)
    }

    @Test
    fun fuzzy_and_unmatched_lines_are_flagged_uncertain() {
        val fuzzy = InvoiceCatalogueMatcher.matchLine(
            ExtractedInvoiceLine(lineNumber = 1, rawDescription = "Samsung Galaxy A15 Blue"),
            catalogue,
        )
        assertEquals(MatchKind.FUZZY_MATCH, fuzzy.matchStatus)
        assertEquals("p1", fuzzy.matchedProductId)
        assertTrue(fuzzy.matchConfidencePercent in 50..89)
        assertTrue(fuzzy.isUncertain)

        val unmatched = InvoiceCatalogueMatcher.matchLine(
            ExtractedInvoiceLine(lineNumber = 2, rawDescription = "Mystery Stainless Kettle"),
            catalogue,
        )
        assertEquals(MatchKind.UNMATCHED, unmatched.matchStatus)
        assertNull(unmatched.matchedProductId)
        assertEquals(0, unmatched.matchConfidencePercent)
        assertTrue(unmatched.isUncertain)
    }
}
