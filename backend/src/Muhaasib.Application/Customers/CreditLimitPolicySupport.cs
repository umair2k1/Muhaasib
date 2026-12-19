using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Customers;

public record CreditLimitPolicyDto(
    string DefaultBreachMode,
    IReadOnlyList<string> AllowedModes);

public static class CreditLimitPolicySupport
{
    public const string SettingKey = "credit_limit_policy";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<string> LoadDefaultModeAsync(
        IAppDbContext db,
        Guid tenantId,
        CancellationToken ct)
    {
        var query = from s in db.Set<Setting>().IgnoreQueryFilters().AsNoTracking()
                    join b in db.Set<Branch>().IgnoreQueryFilters().AsNoTracking()
                        on s.BranchId equals b.Id into branchGroup
                    from b in branchGroup.DefaultIfEmpty()
                    where s.TenantId == tenantId && b == null && s.Key == SettingKey
                    select s.ValueJson;

        var valueJson = await query.FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(valueJson))
            return CreditLimitBreachMode.Default;

        return ParseAndValidateJson(valueJson, isStored: true);
    }

    public static string ParseAndValidateJson(string valueJson, bool isStored = false)
    {
        var errorCode = isStored ? "invalid_credit_limit_policy" : "invalid_credit_limit_breach_mode";

        try
        {
            using var doc = JsonDocument.Parse(valueJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new DomainValidationException(
                    "invalid_credit_limit_policy",
                    "Credit limit policy must be a JSON object with a 'defaultBreachMode' property.");
            }

            if (!TryGetPropertyCaseInsensitive(root, "defaultBreachMode", out var modeElement)
                || modeElement.ValueKind != JsonValueKind.String)
            {
                throw new DomainValidationException(
                    "invalid_credit_limit_policy",
                    "Credit limit policy must include a string 'defaultBreachMode' property.");
            }

            var rawMode = modeElement.GetString();
            if (string.IsNullOrWhiteSpace(rawMode))
            {
                throw new DomainValidationException(
                    "invalid_credit_limit_policy",
                    "Credit limit policy 'defaultBreachMode' cannot be empty.");
            }

            try
            {
                return CreditLimitBreachMode.Normalize(rawMode);
            }
            catch (DomainValidationException ex) when (isStored)
            {
                throw new DomainValidationException("invalid_credit_limit_policy", ex.Message);
            }
        }
        catch (JsonException)
        {
            throw new DomainValidationException(
                isStored ? "invalid_credit_limit_policy" : errorCode,
                isStored
                    ? "Stored credit limit policy JSON is malformed and must be re-saved by an owner."
                    : "Credit limit policy JSON is malformed.");
        }
    }

    public static string Serialize(string normalizedMode) =>
        JsonSerializer.Serialize(new { defaultBreachMode = normalizedMode }, JsonOptions);

    public static CreditLimitPolicyDto ToDto(string normalizedMode) =>
        new(normalizedMode, CreditLimitBreachMode.Ordered);

    private static bool TryGetPropertyCaseInsensitive(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
    }
}
