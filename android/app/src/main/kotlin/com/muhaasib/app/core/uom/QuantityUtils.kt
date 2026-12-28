package com.muhaasib.app.core.uom

import java.math.BigDecimal
import java.math.RoundingMode

data class EffectiveUom(
    val baseUnit: String = QuantityUtils.DEFAULT_UNIT,
    val allowDecimalQty: Boolean = false,
    val secondaryUnit: String? = null,
    val secondaryToBaseFactor: BigDecimal? = null,
) {
    val allowedUnits: List<String>
        get() = QuantityUtils.allowedUnits(this)

    val supportsUnitSelection: Boolean
        get() = allowedUnits.size > 1
}

sealed interface ParsedQuantityResult {
    data class Valid(
        val enteredQty: BigDecimal,
        val enteredUnit: String,
        val baseQty: BigDecimal,
        val baseUnit: String,
    ) : ParsedQuantityResult

    data class Invalid(val message: String) : ParsedQuantityResult
}

object QuantityUtils {
    const val DEFAULT_UNIT = "pcs"
    const val MAX_SCALE = 3

    val ALL_UNITS: List<String> = listOf("pcs", "kg", "g", "L", "ml", "m", "cm", "box", "pack", "bag")

    private val canonicalMap: Map<String, String> = ALL_UNITS.associateBy { it.lowercase(java.util.Locale.ROOT) }

    private val metricFactors: Map<Pair<String, String>, BigDecimal> = mapOf(
        ("kg" to "g") to BigDecimal("1000"),
        ("g" to "kg") to BigDecimal("0.001"),
        ("L" to "ml") to BigDecimal("1000"),
        ("ml" to "L") to BigDecimal("0.001"),
        ("m" to "cm") to BigDecimal("100"),
        ("cm" to "m") to BigDecimal("0.01"),
    )

    fun normalizeUnit(value: String?): String {
        val trimmed = value?.trim().orEmpty()
        if (trimmed.isEmpty()) return DEFAULT_UNIT
        return canonicalMap[trimmed.lowercase(java.util.Locale.ROOT)] ?: DEFAULT_UNIT
    }

    fun tryNormalizeUnit(value: String?): String? {
        val trimmed = value?.trim().orEmpty()
        if (trimmed.isEmpty()) return null
        return canonicalMap[trimmed.lowercase(java.util.Locale.ROOT)]
    }

    fun metricCounterpart(unit: String): String? = when (normalizeUnit(unit)) {
        "kg" -> "g"
        "g" -> "kg"
        "L" -> "ml"
        "ml" -> "L"
        "m" -> "cm"
        "cm" -> "m"
        else -> null
    }

    fun metricFactor(fromUnit: String, toUnit: String): BigDecimal? {
        val from = tryNormalizeUnit(fromUnit) ?: return null
        val to = tryNormalizeUnit(toUnit) ?: return null
        if (from == to) return BigDecimal.ONE
        return metricFactors[from to to]
    }

    fun allowedUnits(uom: EffectiveUom): List<String> {
        val base = normalizeUnit(uom.baseUnit)
        val result = mutableListOf(base)
        uom.secondaryUnit?.let { tryNormalizeUnit(it) }?.let { sec ->
            if (sec !in result) result.add(sec)
        }
        metricCounterpart(base)?.let { metric ->
            if (metric !in result) result.add(metric)
        }
        return result
    }

    fun hasValidScale(value: BigDecimal): Boolean {
        val stripped = value.stripTrailingZeros()
        return stripped.scale() <= MAX_SCALE
    }

    fun isInteger(value: BigDecimal): Boolean = value.stripTrailingZeros().scale() <= 0

    fun normalizeScale(value: BigDecimal): BigDecimal {
        val stripped = value.stripTrailingZeros()
        return if (stripped.compareTo(BigDecimal.ZERO) == 0) BigDecimal.ZERO else stripped
    }

    fun format(qty: BigDecimal, unit: String? = null): String {
        val numText = normalizeScale(qty).toPlainString()
        return if (unit.isNullOrBlank()) numText else "$numText $unit"
    }

    fun parseDecimal(raw: String, allowZero: Boolean = false): BigDecimal? {
        val trimmed = raw.trim()
        if (trimmed.isEmpty()) return null
        val parsed = trimmed.toBigDecimalOrNull() ?: return null
        if (allowZero) {
            if (parsed < BigDecimal.ZERO) return null
        } else {
            if (parsed <= BigDecimal.ZERO) return null
        }
        if (!hasValidScale(parsed)) return null
        return normalizeScale(parsed)
    }

    fun parseAndConvertToBase(
        rawQty: String,
        selectedUnit: String?,
        uom: EffectiveUom,
        allowZero: Boolean = false,
        fieldName: String = "Quantity",
    ): ParsedQuantityResult {
        val trimmed = rawQty.trim()
        if (trimmed.isEmpty()) {
            return ParsedQuantityResult.Invalid("$fieldName is required.")
        }
        val inputQty = trimmed.toBigDecimalOrNull()
            ?: return ParsedQuantityResult.Invalid("$fieldName must be a valid number.")

        if (allowZero) {
            if (inputQty < BigDecimal.ZERO) return ParsedQuantityResult.Invalid("$fieldName cannot be negative.")
        } else {
            if (inputQty <= BigDecimal.ZERO) return ParsedQuantityResult.Invalid("$fieldName must be greater than zero.")
        }

        if (!hasValidScale(inputQty)) {
            return ParsedQuantityResult.Invalid("$fieldName cannot have more than $MAX_SCALE decimal places.")
        }

        val baseUnit = normalizeUnit(uom.baseUnit)
        val enteredUnit = tryNormalizeUnit(selectedUnit) ?: baseUnit

        val baseQty: BigDecimal = when {
            enteredUnit == baseUnit -> inputQty
            !uom.secondaryUnit.isNullOrBlank() &&
                uom.secondaryToBaseFactor != null &&
                uom.secondaryToBaseFactor > BigDecimal.ZERO &&
                enteredUnit == tryNormalizeUnit(uom.secondaryUnit) -> inputQty.multiply(uom.secondaryToBaseFactor)
            metricFactors.containsKey(enteredUnit to baseUnit) -> inputQty.multiply(metricFactors.getValue(enteredUnit to baseUnit))
            else -> return ParsedQuantityResult.Invalid("Unit '$enteredUnit' cannot be converted to '$baseUnit'.")
        }

        if (!hasValidScale(baseQty)) {
            return ParsedQuantityResult.Invalid(
                "Converting ${format(inputQty, enteredUnit)} to $baseUnit exceeds $MAX_SCALE decimal places and cannot be truncated.",
            )
        }

        if (!uom.allowDecimalQty && !isInteger(baseQty)) {
            return ParsedQuantityResult.Invalid(
                "$fieldName for unit '$baseUnit' must be a whole number (got ${format(baseQty, baseUnit)}).",
            )
        }

        return ParsedQuantityResult.Valid(
            enteredQty = normalizeScale(inputQty),
            enteredUnit = enteredUnit,
            baseQty = normalizeScale(baseQty),
            baseUnit = baseUnit,
        )
    }

    fun calculateLineTotal(baseQty: BigDecimal, unitPrice: BigDecimal): BigDecimal =
        unitPrice.multiply(baseQty).setScale(2, RoundingMode.HALF_UP)

    fun isStepAllowed(uom: EffectiveUom, unit: String): Boolean {
        val normalized = normalizeUnit(unit)
        return uom.allowDecimalQty || normalized != normalizeUnit(uom.baseUnit)
    }
}
