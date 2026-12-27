package com.muhaasib.app

import com.muhaasib.app.core.uom.EffectiveUom
import com.muhaasib.app.core.uom.ParsedQuantityResult
import com.muhaasib.app.core.uom.QuantityUtils
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.math.BigDecimal

class QuantityUtilsTest {
    @Test
    fun `metric conversion kg and g works without truncation`() {
        val uom = EffectiveUom(baseUnit = "kg", allowDecimalQty = true)
        val res = QuantityUtils.parseAndConvertToBase("250", "g", uom)
        assertTrue(res is ParsedQuantityResult.Valid)
        val valid = res as ParsedQuantityResult.Valid
        assertEquals(0, valid.baseQty.compareTo(BigDecimal("0.25")))
        assertEquals("kg", valid.baseUnit)
        assertEquals("g", valid.enteredUnit)
    }

    @Test
    fun `secondary unit conversion works for bags and boxes`() {
        val bagUom = EffectiveUom(
            baseUnit = "kg",
            allowDecimalQty = true,
            secondaryUnit = "bag",
            secondaryToBaseFactor = BigDecimal("25"),
        )
        val res = QuantityUtils.parseAndConvertToBase("1.5", "bag", bagUom) as ParsedQuantityResult.Valid
        assertEquals(0, res.baseQty.compareTo(BigDecimal("37.5")))

        val boxUom = EffectiveUom(
            baseUnit = "pcs",
            allowDecimalQty = false,
            secondaryUnit = "box",
            secondaryToBaseFactor = BigDecimal("12"),
        )
        val halfBox = QuantityUtils.parseAndConvertToBase("0.5", "box", boxUom) as ParsedQuantityResult.Valid
        assertEquals(0, halfBox.baseQty.compareTo(BigDecimal("6")))

        val invalidFraction = QuantityUtils.parseAndConvertToBase("0.1", "box", boxUom)
        assertTrue(invalidFraction is ParsedQuantityResult.Invalid)
    }

    @Test
    fun `rejects precision exceeding 3 decimal places`() {
        val kgUom = EffectiveUom(baseUnit = "kg", allowDecimalQty = true)
        assertTrue(QuantityUtils.parseAndConvertToBase("1.2345", "kg", kgUom) is ParsedQuantityResult.Invalid)
        assertTrue(QuantityUtils.parseAndConvertToBase("0.5", "g", kgUom) is ParsedQuantityResult.Invalid)
        assertNull(QuantityUtils.parseDecimal("1.2345"))
    }

    @Test
    fun `count item rejects fractional base quantity`() {
        val pcsUom = EffectiveUom(baseUnit = "pcs", allowDecimalQty = false)
        assertTrue(QuantityUtils.parseAndConvertToBase("1.5", "pcs", pcsUom) is ParsedQuantityResult.Invalid)
    }

    @Test
    fun `line total rounds half up to 2 decimals`() {
        val total = QuantityUtils.calculateLineTotal(BigDecimal("1.375"), BigDecimal("99.99"))
        assertEquals(BigDecimal("137.49"), total)
    }

    @Test
    fun `format trims trailing zeros`() {
        assertEquals("1.5 kg", QuantityUtils.format(BigDecimal("1.500"), "kg"))
        assertEquals("2 pcs", QuantityUtils.format(BigDecimal("2.000"), "pcs"))
    }

    @Test
    fun `metricFactor returns expected built-in conversions`() {
        assertEquals(0, QuantityUtils.metricFactor("g", "kg")!!.compareTo(BigDecimal("0.001")))
        assertEquals(0, QuantityUtils.metricFactor("kg", "g")!!.compareTo(BigDecimal("1000")))
        assertEquals(0, QuantityUtils.metricFactor("ml", "L")!!.compareTo(BigDecimal("0.001")))
        assertEquals(0, QuantityUtils.metricFactor("cm", "m")!!.compareTo(BigDecimal("0.01")))
        assertEquals(0, QuantityUtils.metricFactor("kg", "kg")!!.compareTo(BigDecimal.ONE))
        assertNull(QuantityUtils.metricFactor("bag", "kg"))
        assertNull(QuantityUtils.metricFactor("unknown", "kg"))
    }
}
