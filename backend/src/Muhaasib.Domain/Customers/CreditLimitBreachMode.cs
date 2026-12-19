using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Customers;

/// <summary>
/// Configurable credit-limit breach behaviour (req §7.4).
/// Stored globally in tenant settings ("credit_limit_policy") and optionally overridden per customer.
/// </summary>
public static class CreditLimitBreachMode
{
    public const string WarnOnly = "WARN_ONLY";
    public const string RequireOwnerApproval = "REQUIRE_OWNER_APPROVAL";
    public const string HardBlock = "HARD_BLOCK";

    public const string Default = RequireOwnerApproval;

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        WarnOnly,
        RequireOwnerApproval,
        HardBlock
    };

    public static readonly IReadOnlyList<string> Ordered = new[]
    {
        WarnOnly,
        RequireOwnerApproval,
        HardBlock
    };

    public static string Normalize(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainValidationException(
                "invalid_credit_limit_breach_mode",
                $"Credit limit breach mode must be one of: {string.Join(", ", Ordered)}.");
        }

        if (value.Contains('\0'))
        {
            throw new DomainValidationException(
                "invalid_credit_limit_breach_mode",
                "Credit limit breach mode contains invalid characters.");
        }

        var normalized = value.Trim().ToUpperInvariant();
        if (!All.Contains(normalized))
        {
            throw new DomainValidationException(
                "invalid_credit_limit_breach_mode",
                $"Unknown credit limit breach mode '{value.Trim()}'. Allowed values: {string.Join(", ", Ordered)}.");
        }

        return normalized;
    }

    public static string? NormalizeOptional(string? value)
    {
        if (value is null)
            return null;

        if (value.Contains('\0'))
        {
            throw new DomainValidationException(
                "invalid_credit_limit_breach_mode",
                "Credit limit breach mode contains invalid characters.");
        }

        var trimmed = value.Trim();
        if (trimmed.Length == 0)
            return null;

        return Normalize(trimmed);
    }

    public static string ResolveEffective(string? customerOverride, string? globalDefault)
    {
        if (!string.IsNullOrWhiteSpace(customerOverride))
            return Normalize(customerOverride);

        if (!string.IsNullOrWhiteSpace(globalDefault))
            return Normalize(globalDefault);

        return Default;
    }
}
