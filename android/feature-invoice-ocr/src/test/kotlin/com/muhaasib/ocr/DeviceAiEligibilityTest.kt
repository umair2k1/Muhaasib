package com.muhaasib.ocr

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.math.BigDecimal

class DeviceAiEligibilityTest {

    private val gib = 1024L * 1024L * 1024L

    @Test
    fun blocks_devices_with_less_than_10_gib_ram() {
        val eightGb = DeviceAiEligibility.evaluateRamBytes((7.6 * gib).toLong())
        assertFalse(eightGb.eligible)
        assertEquals(OnDeviceAiAvailability.LOW_RAM, eightGb.availability)
        assertTrue(eightGb.message.contains("10 GB"))

        val ninePointFive = DeviceAiEligibility.evaluateRamBytes((9.5 * gib).toLong())
        assertFalse(ninePointFive.eligible)
        assertEquals(OnDeviceAiAvailability.LOW_RAM, ninePointFive.availability)
    }

    @Test
    fun allows_12gb_flagship_devices_like_oneplus_13s_and_oneplus_15() {
        // Real 12 GB Android phones report ~11.1–11.6 GiB in ActivityManager.MemoryInfo.totalMem
        val onePlus13s = DeviceAiEligibility.evaluateRamBytes((11.2 * gib).toLong())
        assertTrue(onePlus13s.eligible)
        assertEquals(OnDeviceAiAvailability.AVAILABLE, onePlus13s.availability)
        assertEquals("11.2 GB", onePlus13s.totalRamGbDisplay)

        val exact10 = DeviceAiEligibility.evaluateRamBytes(10L * gib)
        assertTrue(exact10.eligible)
    }

    @Test
    fun parseAiJson_extracts_strict_option_a_fields_and_preserves_null_mrp() {
        val raw = """
            ```json
            {
              "supplierName": "Mahavir Agencies",
              "supplierGstin": "27AENPV1030Q1ZW",
              "supplierInvoiceNo": "GR/2942",
              "purchaseDateIso": "2026-12-19",
              "documentClassification": "INVOICED",
              "freight": "0",
              "purchaseDiscount": "0",
              "otherAdjustments": "0.01",
              "printedBillTotal": "882.01",
              "lines": [
                {
                  "rawDescription": "QUADRA-6,8,12 (3 PCS SET)",
                  "qty": "2",
                  "unit": "pcs",
                  "purchaseRate": "373.73",
                  "lineDiscount": "0",
                  "hsnCode": "39249090",
                  "gstRate": "18",
                  "mrp": null,
                  "lineTotal": "747.46"
                }
              ]
            }
            ```
        """.trimIndent()

        val parsed = OnDeviceGenAiInvoiceExtractor.parseAiJson(raw)
        assertNotNull(parsed)
        assertEquals("Mahavir Agencies", parsed!!.supplierName)
        assertEquals("GR/2942", parsed.supplierInvoiceNo)
        assertEquals("INVOICED", parsed.documentClassification)
        assertEquals(BigDecimal("0.01"), parsed.otherAdjustments)
        assertEquals(1, parsed.lines.size)
        assertNull(parsed.lines[0].mrp)
        assertEquals(BigDecimal("373.73"), parsed.lines[0].purchaseRate)
        assertEquals(BigDecimal("18.00"), parsed.lines[0].gstRate)
    }
}
