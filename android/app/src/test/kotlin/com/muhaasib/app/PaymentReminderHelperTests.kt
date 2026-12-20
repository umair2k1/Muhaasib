package com.muhaasib.app

import com.muhaasib.app.ui.customers.PaymentReminderHelper
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class PaymentReminderHelperTests {
    @Test
    fun normalizePhone_defaultsTenDigitIndianNumberTo91() {
        assertEquals("919876543210", PaymentReminderHelper.normalizePhone("98765 43210"))
        assertEquals("919876543210", PaymentReminderHelper.normalizePhone("098765-43210"))
        assertEquals("447700900123", PaymentReminderHelper.normalizePhone("+44 7700 900123"))
        assertEquals("919876543210", PaymentReminderHelper.normalizePhone("0091 9876543210"))
        assertNull(PaymentReminderHelper.normalizePhone(null))
        assertNull(PaymentReminderHelper.normalizePhone("   "))
    }

    @Test
    fun buildWhatsAppUrl_encodesEditedMessageAndPreservesSpacesAsPercent20() {
        val url = PaymentReminderHelper.buildWhatsAppUrl(
            rawPhone = "9876543210",
            message = "Hello Ravi,\nBalance Due: Rs. 500.00",
        )
        assertTrue(url.startsWith("https://wa.me/919876543210?text="))
        assertTrue(url.contains("Hello%20Ravi"))
        assertTrue(url.contains("Rs.%20500.00"))
    }

    @Test
    fun buildSmsUrl_handlesMissingPhoneFallback() {
        val withPhone = PaymentReminderHelper.buildSmsUrl("9876543210", "Pay Rs. 250")
        assertEquals("sms:919876543210?body=Pay%20Rs.%20250", withPhone)

        val withoutPhone = PaymentReminderHelper.buildSmsUrl(null, "Pay Rs. 250")
        assertEquals("sms:?body=Pay%20Rs.%20250", withoutPhone)
    }

    @Test
    fun isValidIsoDate_rejectsMalformedAndImpossibleCalendarDates() {
        assertTrue(PaymentReminderHelper.isValidIsoDate("2026-12-20"))
        assertTrue(!PaymentReminderHelper.isValidIsoDate("2026-02-31"))
        assertTrue(!PaymentReminderHelper.isValidIsoDate("20-12-2026"))
        assertTrue(!PaymentReminderHelper.isValidIsoDate("2026-13-01"))
    }
}
