using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Purchasing;

/// <summary>
/// Canonical document classifications for purchase records (requirements §9.2).
/// Supports paperwork-less purchases without bypassing legal/GST obligations.
/// </summary>
public static class PurchaseDocumentClassification
{
    public const string Invoiced = "INVOICED";
    public const string Unbilled = "UNBILLED";
    public const string NoFormalInvoiceAlias = "NO_FORMAL_INVOICE";

    public static readonly IReadOnlyList<string> All = new[]
    {
        Invoiced,
        Unbilled
    };

    public static string DefaultForInvoiceNo(string? supplierInvoiceNo) =>
        string.IsNullOrWhiteSpace(supplierInvoiceNo) ? Unbilled : Invoiced;

    public static bool IsValid(string? value) => TryNormalize(value, out _);

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var upper = value.Trim().ToUpperInvariant();
        switch (upper)
        {
            case Invoiced:
                canonical = Invoiced;
                return true;
            case Unbilled:
            case NoFormalInvoiceAlias:
                canonical = Unbilled;
                return true;
            default:
                return false;
        }
    }

    public static string NormalizeOrThrow(string? value)
    {
        if (TryNormalize(value, out var canonical))
            return canonical;

        throw new DomainValidationException(
            "invalid_document_classification",
            $"Invalid purchase document classification '{value}'. Supported values: INVOICED, UNBILLED (or NO_FORMAL_INVOICE).");
    }
}
