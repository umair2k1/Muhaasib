package com.muhaasib.app

import com.muhaasib.app.api.generated.models.CheckoutCartLine
import com.muhaasib.app.api.generated.models.CheckoutCommand
import com.muhaasib.app.api.generated.models.CheckoutPayment
import com.muhaasib.app.api.generated.models.CheckoutResult
import com.muhaasib.app.api.generated.models.LoginCommand
import com.muhaasib.app.core.network.ApiProblemParser
import com.muhaasib.app.core.network.MuhaasibJson
import kotlinx.serialization.encodeToString
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.math.BigDecimal

class MuhaasibJsonAndProblemTests {

    @Test
    fun bigDecimal_serializesAsUnquotedJsonNumber_andDeserializesNumbersWithoutRounding() {
        val cmd = CheckoutCommand(
            lines = listOf(CheckoutCartLine(productId = "p-1", qty = java.math.BigDecimal("2"), isGift = false)),
            invoiceDiscount = BigDecimal("15.75"),
            invoiceType = "TaxInvoice",
            payments = listOf(CheckoutPayment(paymentMode = "Cash", amount = BigDecimal("199.95"))),
        )
        val json = MuhaasibJson.instance.encodeToString(cmd)
        assertTrue("Expected unquoted decimal in $json", json.contains("\"invoiceDiscount\":15.75"))
        assertTrue("Expected unquoted payment decimal in $json", json.contains("\"amount\":199.95"))
        assertFalse("Omitted nullable fields must not serialize as null", json.contains("\"customerId\":null"))
        assertFalse("Omitted idempotencyRequired must not serialize as null", json.contains("\"idempotencyRequired\":null"))

        val decoded = MuhaasibJson.instance.decodeFromString<CheckoutResult>(
            """{"saleId":"s-1","invoiceNumber":"B01/26-27/000001","grandTotal":199.95,"amountPaid":150.00,"balance":49.95,"saleDate":"2026-12-16T08:00:00+00:00"}""",
        )
        assertEquals(BigDecimal("199.95"), decoded.grandTotal)
        assertEquals(BigDecimal("49.95"), decoded.balance)
    }

    @Test
    fun loginCommand_omitsNullTenantId() {
        val payload = MuhaasibJson.instance.encodeToString(
            LoginCommand(email = "owner@apex.com", password = "secret", deviceId = "dev-1", platform = "Android"),
        )
        assertFalse(payload.contains("tenantId"))
        assertTrue(payload.contains("\"email\":\"owner@apex.com\""))
    }

    @Test
    fun apiProblemParser_parsesRfc7807AndDevicePendingDenial() {
        val problemJson = """
            {
              "status": 422,
              "code": "insufficient_stock",
              "title": "Insufficient stock for item",
              "correlationId": "corr-123",
              "errors": { "lines": ["Qty exceeds available stock"] }
            }
        """.trimIndent()
        val parsed = ApiProblemParser.parseHttpError(422, problemJson)
        assertEquals("insufficient_stock", parsed.code)
        assertEquals("corr-123", parsed.correlationId)
        assertTrue(parsed.message.contains("Insufficient stock"))
        assertTrue(parsed.message.contains("Qty exceeds available stock"))

        val pendingJson = """
            {
              "status": 403,
              "code": "device_pending_approval",
              "title": "This device is awaiting owner approval before it can sign in.",
              "deviceId": "android-999",
              "enrollmentStatus": "Pending"
            }
        """.trimIndent()
        val pending = ApiProblemParser.parseHttpError(403, pendingJson, correlationIdHeader = "hdr-corr")
        assertEquals("device_pending_approval", pending.code)
        assertEquals("Pending", pending.enrollmentStatus)
        assertEquals("android-999", pending.deviceId)
        assertEquals("hdr-corr", pending.correlationId)
    }

    @Test
    fun apiProblemParser_handlesNonPrimitiveFieldsSafelyWithoutThrowing() {
        val malformed = """{"title":{},"code":{"nested":1},"detail":[],"errors":{"amount":[{}]}}"""
        val parsed = ApiProblemParser.parseHttpError(401, malformed)
        assertEquals("unauthenticated", parsed.code)
        assertEquals(401, parsed.httpStatus)
        assertTrue(parsed.message.isNotBlank())
    }
}
