using System.Globalization;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Common;

public readonly record struct EffectiveUom(
    string BaseUnit,
    bool AllowDecimalQty,
    string? SecondaryUnit = null,
    decimal? SecondaryToBaseFactor = null);

public readonly record struct QuantityConversionResult(
    decimal BaseQty,
    decimal EnteredQty,
    string EnteredUnit,
    string BaseUnit);

public static class UnitOfMeasure
{
    public const string Pcs = "pcs";
    public const string Kg = "kg";
    public const string G = "g";
    public const string L = "L";
    public const string Ml = "ml";
    public const string M = "m";
    public const string Cm = "cm";
    public const string Box = "box";
    public const string Pack = "pack";
    public const string Bag = "bag";

    public static readonly IReadOnlyList<string> All =
        [Pcs, Kg, G, L, Ml, M, Cm, Box, Pack, Bag];

    private static readonly Dictionary<string, string> CanonicalMap = new(StringComparer.OrdinalIgnoreCase)
    {
        [Pcs] = Pcs,
        [Kg] = Kg,
        [G] = G,
        [L] = L,
        [Ml] = Ml,
        [M] = M,
        [Cm] = Cm,
        [Box] = Box,
        [Pack] = Pack,
        [Bag] = Bag,
    };

    private static readonly Dictionary<(string From, string To), decimal> MetricFactors = new()
    {
        [(Kg, G)] = 1000m,
        [(G, Kg)] = 0.001m,
        [(L, Ml)] = 1000m,
        [(Ml, L)] = 0.001m,
        [(M, Cm)] = 100m,
        [(Cm, M)] = 0.01m,
    };

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Pcs;
        }

        var trimmed = value.Trim();
        if (!CanonicalMap.TryGetValue(trimmed, out var canonical))
        {
            throw new DomainValidationException(
                "invalid_unit_of_measure",
                $"Unsupported unit of measure '{trimmed}'. Allowed units: {string.Join(", ", All)}.");
        }

        return canonical;
    }

    public static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return Normalize(value);
    }

    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return CanonicalMap.ContainsKey(value.Trim());
    }

    public static bool TryGetMetricFactor(string fromUnit, string toUnit, out decimal factor)
    {
        var from = Normalize(fromUnit);
        var to = Normalize(toUnit);
        if (string.Equals(from, to, StringComparison.Ordinal))
        {
            factor = 1m;
            return true;
        }

        return MetricFactors.TryGetValue((from, to), out factor);
    }

    public static string? GetMetricCounterpart(string unit)
    {
        var canonical = Normalize(unit);
        return canonical switch
        {
            Kg => G,
            G => Kg,
            L => Ml,
            Ml => L,
            M => Cm,
            Cm => M,
            _ => null,
        };
    }

    public static IReadOnlyList<string> GetAllowedUnits(EffectiveUom uom)
    {
        var units = new List<string>(3) { Normalize(uom.BaseUnit) };

        if (!string.IsNullOrWhiteSpace(uom.SecondaryUnit))
        {
            var sec = Normalize(uom.SecondaryUnit);
            if (!units.Contains(sec, StringComparer.Ordinal))
            {
                units.Add(sec);
            }
        }

        var metric = GetMetricCounterpart(uom.BaseUnit);
        if (metric is not null && !units.Contains(metric, StringComparer.Ordinal))
        {
            units.Add(metric);
        }

        return units;
    }
}

public static class QuantityRules
{
    public const int MaxScale = 3;
    public const decimal MaxQuantity = 999_999_999_999_999.999m;

    public static bool HasValidScale(decimal value) => decimal.Round(value, MaxScale) == value;

    public static bool IsInteger(decimal value) => decimal.Truncate(value) == value;

    public static decimal Round(decimal value) => Math.Round(value, MaxScale, MidpointRounding.AwayFromZero);

    public static decimal EnsureValidPrecision(decimal value, string fieldName = "Quantity", string errorCode = "invalid_quantity_precision")
    {
        if (!HasValidScale(value))
        {
            throw new DomainValidationException(
                errorCode,
                $"{fieldName} cannot have more than {MaxScale} decimal places.");
        }

        if (Math.Abs(value) > MaxQuantity)
        {
            throw new DomainValidationException(
                "invalid_quantity",
                $"{fieldName} exceeds the maximum supported range.");
        }

        return value;
    }

    public static decimal EnsurePositive(decimal value, string fieldName = "Quantity", string errorCode = "invalid_quantity")
    {
        EnsureValidPrecision(value, fieldName);
        if (value <= 0m)
        {
            throw new DomainValidationException(errorCode, $"{fieldName} must be positive.");
        }

        return value;
    }

    public static decimal EnsureNonNegative(decimal value, string fieldName = "Quantity", string errorCode = "invalid_quantity")
    {
        EnsureValidPrecision(value, fieldName);
        if (value < 0m)
        {
            throw new DomainValidationException(errorCode, $"{fieldName} cannot be negative.");
        }

        return value;
    }

    public static decimal EnsureInteger(decimal value, string fieldName = "Quantity")
    {
        if (!IsInteger(value))
        {
            throw new DomainValidationException(
                "integer_quantity_required",
                $"{fieldName} must be a whole number for this item.");
        }

        return value;
    }

    public static (string? SecondaryUnit, decimal? SecondaryToBaseFactor) ValidateSecondaryUnit(
        string baseUnit,
        string? secondaryUnit,
        decimal? secondaryToBaseFactor)
    {
        var normalizedBase = UnitOfMeasure.Normalize(baseUnit);
        var normalizedSecondary = UnitOfMeasure.NormalizeOptional(secondaryUnit);

        if (normalizedSecondary is null && secondaryToBaseFactor is null)
        {
            return (null, null);
        }

        if (normalizedSecondary is null || secondaryToBaseFactor is null)
        {
            throw new DomainValidationException(
                "invalid_unit_conversion_factor",
                "Both secondary unit of measure and conversion factor must be specified together.");
        }

        if (string.Equals(normalizedSecondary, normalizedBase, StringComparison.Ordinal))
        {
            throw new DomainValidationException(
                "invalid_unit_of_measure",
                "Secondary unit of measure cannot be the same as the base unit.");
        }

        EnsureValidPrecision(secondaryToBaseFactor.Value, "Unit conversion factor", "invalid_unit_conversion_factor");
        if (secondaryToBaseFactor.Value <= 0m)
        {
            throw new DomainValidationException(
                "invalid_unit_conversion_factor",
                "Unit conversion factor must be greater than zero.");
        }

        if (UnitOfMeasure.TryGetMetricFactor(normalizedSecondary, normalizedBase, out var expectedMetricFactor)
            && secondaryToBaseFactor.Value != expectedMetricFactor)
        {
            throw new DomainValidationException(
                "invalid_unit_conversion_factor",
                $"Conversion factor for '{normalizedSecondary}' to '{normalizedBase}' must be {expectedMetricFactor.ToString("0.###", CultureInfo.InvariantCulture)}.");
        }

        return (normalizedSecondary, secondaryToBaseFactor.Value);
    }

    public static QuantityConversionResult ConvertToBase(
        decimal inputQty,
        string? inputUnit,
        EffectiveUom uom,
        bool allowZero = false,
        string fieldName = "Quantity")
    {
        EnsureValidPrecision(inputQty, fieldName);
        if (allowZero ? inputQty < 0m : inputQty <= 0m)
        {
            throw new DomainValidationException(
                "invalid_quantity",
                allowZero ? $"{fieldName} cannot be negative." : $"{fieldName} must be positive.");
        }

        var baseUnit = UnitOfMeasure.Normalize(uom.BaseUnit);
        var enteredUnit = string.IsNullOrWhiteSpace(inputUnit)
            ? baseUnit
            : UnitOfMeasure.Normalize(inputUnit);

        decimal baseQty;
        if (string.Equals(enteredUnit, baseUnit, StringComparison.Ordinal))
        {
            baseQty = inputQty;
        }
        else if (!string.IsNullOrWhiteSpace(uom.SecondaryUnit)
            && uom.SecondaryToBaseFactor is > 0m
            && string.Equals(enteredUnit, UnitOfMeasure.Normalize(uom.SecondaryUnit), StringComparison.Ordinal))
        {
            try
            {
                baseQty = checked(inputQty * uom.SecondaryToBaseFactor.Value);
            }
            catch (OverflowException)
            {
                throw new DomainValidationException("invalid_quantity", $"{fieldName} exceeds the maximum supported range.");
            }
        }
        else if (UnitOfMeasure.TryGetMetricFactor(enteredUnit, baseUnit, out var metricFactor))
        {
            try
            {
                baseQty = checked(inputQty * metricFactor);
            }
            catch (OverflowException)
            {
                throw new DomainValidationException("invalid_quantity", $"{fieldName} exceeds the maximum supported range.");
            }
        }
        else
        {
            throw new DomainValidationException(
                "invalid_unit_of_measure",
                $"Unit '{enteredUnit}' cannot be converted to base unit '{baseUnit}'. Allowed units: {string.Join(", ", UnitOfMeasure.GetAllowedUnits(uom))}.");
        }

        if (!HasValidScale(baseQty))
        {
            throw new DomainValidationException(
                "invalid_quantity_precision",
                $"Converting {Format(inputQty, enteredUnit)} to {baseUnit} exceeds {MaxScale} decimal places and cannot be truncated.");
        }

        if (Math.Abs(baseQty) > MaxQuantity)
        {
            throw new DomainValidationException("invalid_quantity", $"{fieldName} exceeds the maximum supported range.");
        }

        if (!uom.AllowDecimalQty && !IsInteger(baseQty))
        {
            throw new DomainValidationException(
                "integer_quantity_required",
                $"{fieldName} for unit '{baseUnit}' must resolve to a whole number (got {Format(baseQty, baseUnit)}).");
        }

        return new QuantityConversionResult(
            BaseQty: NormalizeScale(baseQty),
            EnteredQty: NormalizeScale(inputQty),
            EnteredUnit: enteredUnit,
            BaseUnit: baseUnit);
    }

    public static decimal NormalizeScale(decimal value) => value / 1.000000000000000000000000000000m;

    public static string Format(decimal qty, string? unit = null)
    {
        var text = qty.ToString("0.###", CultureInfo.InvariantCulture);
        return string.IsNullOrWhiteSpace(unit) ? text : $"{text} {unit}";
    }
}
