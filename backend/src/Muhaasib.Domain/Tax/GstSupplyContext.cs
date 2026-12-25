using System.Text.RegularExpressions;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Tax;

/// <summary>
/// Resolves Indian GST place-of-supply and intra-state (CGST+SGST) vs. inter-state (IGST) classification.
/// Interim engineering default per #7 / O-01 / O-02 pending formal CA sign-off before statutory filing.
/// </summary>
public static partial class GstSupplyContext
{
    [GeneratedRegex(@"^(0[1-9]|[12][0-9]|3[0-8]|97|99)$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidStateCodeRegex();

    public static string? NormalizeStateCode(string? stateCode)
    {
        if (string.IsNullOrWhiteSpace(stateCode))
        {
            return null;
        }

        var trimmed = stateCode.Trim();
        if (!ValidStateCodeRegex().IsMatch(trimmed))
        {
            throw new DomainValidationException(
                "invalid_state_code",
                $"Place of supply state code '{trimmed}' must be a valid 2-digit Indian GST state code (01-38, 97, or 99).");
        }

        return trimmed;
    }

    public static string? ExtractStateCodeFromGstin(string? gstin)
    {
        if (string.IsNullOrWhiteSpace(gstin))
        {
            return null;
        }

        var trimmed = gstin.Trim();
        if (trimmed.Length < 2)
        {
            return null;
        }

        var prefix = trimmed[..2];
        return ValidStateCodeRegex().IsMatch(prefix) ? prefix : null;
    }

    public static (string? PlaceOfSupplyStateCode, bool IsInterState) Resolve(
        string? supplierBranchGstin,
        string? recipientGstin,
        string? explicitPlaceOfSupplyStateCode)
    {
        var supplierState = ExtractStateCodeFromGstin(supplierBranchGstin);
        var placeOfSupply = NormalizeStateCode(explicitPlaceOfSupplyStateCode)
            ?? ExtractStateCodeFromGstin(recipientGstin)
            ?? supplierState;

        var isInterState = supplierState is not null
            && placeOfSupply is not null
            && !string.Equals(supplierState, placeOfSupply, StringComparison.Ordinal);

        return (placeOfSupply, isInterState);
    }
}
