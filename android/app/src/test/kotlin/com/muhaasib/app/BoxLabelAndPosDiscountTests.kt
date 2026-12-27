package com.muhaasib.app

import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.data.offline.OfflineCheckoutPayload
import com.muhaasib.app.ocr.BoxLabelParser
import com.muhaasib.app.ui.pos.DiscountInputMode
import com.muhaasib.app.ui.pos.PosCartLine
import com.muhaasib.app.ui.pos.PosUiState
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.math.BigDecimal

class BoxLabelAndPosDiscountTests {

    @Test
    fun boxLabelParser_extractsNameMrpHsnAndGst() {
        val raw = """
            Inclusive of all taxes
            APEX COZYSIP MUG 250ML
            M.R.P.: Rs. 499.00
            HSN Code: 39241090
            GST: 18%
            Net Qty: 1 N
        """.trimIndent()

        val result = BoxLabelParser.parse(raw)
        assertEquals("APEX COZYSIP MUG 250ML", result.suggestedName)
        assertEquals(BigDecimal("499.00"), result.suggestedMrp)
        assertEquals("39241090", result.suggestedHsnCode)
        assertEquals(BigDecimal("18"), result.suggestedGstRate)
    }

    @Test
    fun posCartLine_percentDiscountAndExchangeToggle_preserveRetailPrice() {
        val line = PosCartLine(
            productId = "p1",
            name = "Mixer Grinder",
            unitPrice = BigDecimal("4000.00"),
            gstRate = BigDecimal("18"),
            qty = BigDecimal("2"),
            cachedStockQty = BigDecimal("10"),
            mrp = BigDecimal("4999.00"),
            exchangePrice = BigDecimal("3500.00"),
            useExchangePrice = true,
            discountMode = DiscountInputMode.PERCENT,
            discountText = "10",
        )

        assertEquals(BigDecimal("4000.00"), line.unitPrice)
        assertEquals(BigDecimal("3500.00"), line.activeUnitPrice)
        assertEquals("Exchange", line.priceTier)
        assertEquals(BigDecimal("7000.00"), line.lineGross)
        assertEquals(BigDecimal("700.00"), line.lineDiscountAmount)
        assertEquals(BigDecimal("6300.00"), line.lineTotal)
        assertEquals(0, BigDecimal("10").compareTo(line.effectiveDiscountPercent))
        assertNull(line.effectiveDiscountAmount)
    }

    @Test
    fun posUiState_invoicePercentDiscount_computesNetTotal() {
        val state = PosUiState(
            cart = listOf(
                PosCartLine(
                    productId = "p1",
                    name = "Flask",
                    unitPrice = BigDecimal("1000.00"),
                    gstRate = BigDecimal("18"),
                    qty = BigDecimal("1"),
                    cachedStockQty = BigDecimal("5"),
                ),
            ),
            invoiceDiscountMode = DiscountInputMode.PERCENT,
            invoiceDiscountText = "10",
        )

        assertEquals(BigDecimal("1000.00"), state.subtotal)
        assertEquals(BigDecimal("100.00"), state.discount)
        assertEquals(BigDecimal("900.00"), state.estimatedNetTotal)
    }

    @Test
    fun offlineCheckoutPayload_deserializesLegacyJsonWithoutNewFields() {
        val legacyJson = """
            {
              "localSaleId": "local-1",
              "localInvoiceNumber": "PROV-1",
              "branchId": "b1",
              "lines": [
                { "productId": "p1", "productName": "Flask", "qty": "1" }
              ],
              "payments": []
            }
        """.trimIndent()

        val decoded = MuhaasibJson.instance.decodeFromString(OfflineCheckoutPayload.serializer(), legacyJson)
        assertNull(decoded.invoiceDiscountPercent)
        assertNull(decoded.lines.single().priceTier)
        assertNull(decoded.lines.single().discountPercent)
        assertNull(decoded.lines.single().discountAmount)
    }
}
