using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.OfflineSync;

internal sealed record OfflineQueueLimitsConfig(
    OfflineQueueLimitRuleDto Default,
    IReadOnlyList<OfflineQueueScopedLimitDto> Scoped);

internal static class OfflineQueueLimitsSupport
{
    public const string SettingKey = "offline_queue_limits";
    public const int DefaultWarningPercent = 80;
    public const int MaxLimitValueDigits = 18;
    private const decimal MaxPendingValue = 9_999_999_999_999_999.99m;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public static OfflineQueueLimitsConfig EmptyConfig() => new(
        new OfflineQueueLimitRuleDto(null, null, null, DefaultWarningPercent),
        Array.Empty<OfflineQueueScopedLimitDto>());

    public static async Task<OfflineQueueLimitsConfig> LoadConfigAsync(IAppDbContext db, Guid tenantId, CancellationToken ct)
    {
        var query = from s in db.Set<Setting>().IgnoreQueryFilters().AsNoTracking()
                    join b in db.Set<Muhaasib.Domain.Tenancy.Branch>().IgnoreQueryFilters().AsNoTracking()
                        on s.BranchId equals b.Id into branchGroup
                    from b in branchGroup.DefaultIfEmpty()
                    where s.TenantId == tenantId && b == null && s.Key == SettingKey
                    select s.ValueJson;
        var valueJson = await query.FirstOrDefaultAsync(ct);

        if (string.IsNullOrWhiteSpace(valueJson))
            return EmptyConfig();

        try
        {
            using var doc = JsonDocument.Parse(valueJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return EmptyConfig();

            var defaultRule = TryGetProperty(root, "default", out var defaultEl)
                ? ParseRule(defaultEl)
                : new OfflineQueueLimitRuleDto();

            var scoped = new List<OfflineQueueScopedLimitDto>();
            if (TryGetProperty(root, "scoped", out var scopedEl) && scopedEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in scopedEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var scope = TryGetProperty(item, "scope", out var scopeEl) && scopeEl.ValueKind == JsonValueKind.String
                        ? scopeEl.GetString()
                        : null;
                    var scopeId = TryGetProperty(item, "scopeId", out var scopeIdEl) && scopeIdEl.ValueKind == JsonValueKind.String
                        ? scopeIdEl.GetString()
                        : null;
                    var normalized = NormalizeStoredScoped(new OfflineQueueScopedLimitDto(
                        scope ?? string.Empty,
                        scopeId,
                        ReadDecimal(item, "maxPendingValue"),
                        ReadInt(item, "maxPendingCount"),
                        ReadInt(item, "maxOfflineDurationMinutes"),
                        ReadInt(item, "warningPercent")));
                    if (normalized is not null) scoped.Add(normalized);
                }
            }

            return new OfflineQueueLimitsConfig(NormalizeStoredDefault(defaultRule), scoped);
        }
        catch (JsonException)
        {
            throw new DomainValidationException(
                "invalid_offline_queue_limits",
                "Stored offline queue limits are malformed and must be re-saved by an owner.");
        }
    }

    private static OfflineQueueLimitRuleDto ParseRule(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return new OfflineQueueLimitRuleDto();
        return new OfflineQueueLimitRuleDto(
            ReadDecimal(element, "maxPendingValue"),
            ReadInt(element, "maxPendingCount"),
            ReadInt(element, "maxOfflineDurationMinutes"),
            ReadInt(element, "warningPercent"));
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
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

    private static decimal? ReadDecimal(JsonElement element, string name)
    {
        if (!TryGetProperty(element, name, out var value)) return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var result)) return null;
        return result;
    }

    private static int? ReadInt(JsonElement element, string name)
    {
        if (!TryGetProperty(element, name, out var value)) return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var result)) return null;
        return result;
    }

    public static OfflineQueueLimitRuleDto NormalizeStoredDefault(OfflineQueueLimitRuleDto? rule)
    {
        rule ??= new OfflineQueueLimitRuleDto();
        return new OfflineQueueLimitRuleDto(
            rule.MaxPendingValue,
            rule.MaxPendingCount,
            rule.MaxOfflineDurationMinutes,
            rule.WarningPercent ?? DefaultWarningPercent);
    }

    public static OfflineQueueScopedLimitDto? NormalizeStoredScoped(OfflineQueueScopedLimitDto? rule)
    {
        if (rule is null) return null;
        var scope = OfflineQueueLimitScopes.TryNormalize(rule.Scope);
        if (scope is null) return null;
        var scopeId = scope == OfflineQueueLimitScopes.Tenant
            ? null
            : string.IsNullOrWhiteSpace(rule.ScopeId) ? null : rule.ScopeId.Trim();
        return new OfflineQueueScopedLimitDto(
            scope,
            scopeId,
            rule.MaxPendingValue,
            rule.MaxPendingCount,
            rule.MaxOfflineDurationMinutes,
            rule.WarningPercent);
    }

    public static OfflineQueueLimitsConfig ValidateAndNormalize(
        OfflineQueueLimitRuleDto? defaultRule,
        IReadOnlyList<OfflineQueueScopedLimitDto>? scoped)
    {
        var normalizedDefault = new OfflineQueueLimitRuleDto(
            ValidateMoney(defaultRule?.MaxPendingValue, "Default.MaxPendingValue"),
            ValidateNonNegativeInt(defaultRule?.MaxPendingCount, "Default.MaxPendingCount"),
            ValidateNonNegativeInt(defaultRule?.MaxOfflineDurationMinutes, "Default.MaxOfflineDurationMinutes"),
            ValidateWarningPercent(defaultRule?.WarningPercent, "Default.WarningPercent") ?? DefaultWarningPercent);

        var normalizedScoped = new List<OfflineQueueScopedLimitDto>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (scoped is not null)
        {
            var index = 0;
            foreach (var raw in scoped)
            {
                if (raw is null)
                    throw new DomainValidationException("invalid_offline_queue_limits", $"Scoped[" + index + "] cannot be null.");

                var scope = OfflineQueueLimitScopes.TryNormalize(raw.Scope)
                    ?? throw new DomainValidationException(
                        "invalid_offline_queue_limits",
                        "Scoped[" + index + "].Scope must be one of Tenant, Shop, Device, Worker.");

                string? scopeId = scope == OfflineQueueLimitScopes.Tenant
                    ? null
                    : string.IsNullOrWhiteSpace(raw.ScopeId) ? null : raw.ScopeId.Trim();

                if (scope != OfflineQueueLimitScopes.Tenant)
                {
                    if (scopeId is null)
                        throw new DomainValidationException(
                            "invalid_offline_queue_limits",
                            "Scoped[" + index + "].ScopeId is required for scope '" + scope + "'.");
                    if (scopeId.Length > 128)
                        throw new DomainValidationException(
                            "invalid_offline_queue_limits",
                            "Scoped[" + index + "].ScopeId must be 128 characters or fewer.");
                    if (scope == OfflineQueueLimitScopes.Shop && !Guid.TryParse(scopeId, out _))
                        throw new DomainValidationException(
                            "invalid_offline_queue_limits",
                            "Shop scope ScopeId must be a branch id GUID.");
                }

                var duplicateKey = scope + ":" + (scopeId ?? string.Empty).ToLowerInvariant();
                if (!seen.Add(duplicateKey))
                    throw new DomainValidationException(
                        "invalid_offline_queue_limits",
                        "Duplicate offline queue limit scope '" + scope + "'" + (scopeId is null ? "." : " '" + scopeId + "'."));

                normalizedScoped.Add(new OfflineQueueScopedLimitDto(
                    scope,
                    scopeId,
                    ValidateMoney(raw.MaxPendingValue, "Scoped[" + index + "].MaxPendingValue"),
                    ValidateNonNegativeInt(raw.MaxPendingCount, "Scoped[" + index + "].MaxPendingCount"),
                    ValidateNonNegativeInt(raw.MaxOfflineDurationMinutes, "Scoped[" + index + "].MaxOfflineDurationMinutes"),
                    ValidateWarningPercent(raw.WarningPercent, "Scoped[" + index + "].WarningPercent")));
                index++;
            }
        }

        return new OfflineQueueLimitsConfig(normalizedDefault, normalizedScoped);
    }

    public static string Serialize(OfflineQueueLimitsConfig config) =>
        JsonSerializer.Serialize(config, JsonOptions);

    public static (OfflineQueueLimitRuleDto Effective, string EffectiveScope) ResolveEffective(
        OfflineQueueLimitsConfig config,
        Guid? branchId,
        string? deviceId,
        Guid? workerUserId)
    {
        var defaultRule = NormalizeStoredDefault(config.Default);
        var maxValue = defaultRule.MaxPendingValue;
        var maxCount = defaultRule.MaxPendingCount;
        var maxDuration = defaultRule.MaxOfflineDurationMinutes;
        var warningPercent = defaultRule.WarningPercent ?? DefaultWarningPercent;
        var effectiveScope = OfflineQueueLimitScopes.Tenant;

        void Apply(OfflineQueueScopedLimitDto rule, string scopeName)
        {
            var appliedAny = false;
            if (rule.MaxPendingValue.HasValue) { maxValue = rule.MaxPendingValue; appliedAny = true; }
            if (rule.MaxPendingCount.HasValue) { maxCount = rule.MaxPendingCount; appliedAny = true; }
            if (rule.MaxOfflineDurationMinutes.HasValue) { maxDuration = rule.MaxOfflineDurationMinutes; appliedAny = true; }
            if (rule.WarningPercent.HasValue) { warningPercent = rule.WarningPercent.Value; appliedAny = true; }
            if (appliedAny) effectiveScope = scopeName;
        }

        var scopes = config.Scoped ?? Array.Empty<OfflineQueueScopedLimitDto>();
        foreach (var rule in scopes)
        {
            if (rule is null) continue;
            var scope = OfflineQueueLimitScopes.TryNormalize(rule.Scope);
            if (scope == OfflineQueueLimitScopes.Tenant)
                Apply(rule, OfflineQueueLimitScopes.Tenant);
        }
        if (branchId.HasValue)
        {
            var branchKey = branchId.Value.ToString("D");
            foreach (var rule in scopes)
            {
                if (rule is null) continue;
                if (OfflineQueueLimitScopes.TryNormalize(rule.Scope) == OfflineQueueLimitScopes.Shop
                    && string.Equals(rule.ScopeId?.Trim(), branchKey, StringComparison.OrdinalIgnoreCase))
                {
                    Apply(rule, OfflineQueueLimitScopes.Shop);
                }
            }
        }
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            var trimmedDevice = deviceId.Trim();
            foreach (var rule in scopes)
            {
                if (rule is null) continue;
                if (OfflineQueueLimitScopes.TryNormalize(rule.Scope) == OfflineQueueLimitScopes.Device
                    && string.Equals(rule.ScopeId?.Trim(), trimmedDevice, StringComparison.Ordinal))
                {
                    Apply(rule, OfflineQueueLimitScopes.Device);
                }
            }
        }
        if (workerUserId.HasValue)
        {
            var workerKey = workerUserId.Value.ToString("D");
            foreach (var rule in scopes)
            {
                if (rule is null) continue;
                if (OfflineQueueLimitScopes.TryNormalize(rule.Scope) == OfflineQueueLimitScopes.Worker
                    && string.Equals(rule.ScopeId?.Trim(), workerKey, StringComparison.OrdinalIgnoreCase))
                {
                    Apply(rule, OfflineQueueLimitScopes.Worker);
                }
            }
        }

        return (new OfflineQueueLimitRuleDto(maxValue, maxCount, maxDuration, warningPercent), effectiveScope);
    }

    private static decimal? ValidateMoney(decimal? value, string field)
    {
        if (!value.HasValue) return null;
        if (value.Value < 0)
            throw new DomainValidationException("invalid_offline_queue_limits", field + " cannot be negative.");
        var rounded = Muhaasib.Domain.Common.Money.Round2(value.Value);
        if (rounded > MaxPendingValue)
            throw new DomainValidationException("invalid_offline_queue_limits", field + " exceeds the supported numeric(18,2) range.");
        return rounded;
    }

    private static int? ValidateNonNegativeInt(int? value, string field)
    {
        if (!value.HasValue) return null;
        if (value.Value < 0)
            throw new DomainValidationException("invalid_offline_queue_limits", field + " cannot be negative.");
        return value;
    }

    private static int? ValidateWarningPercent(int? value, string field)
    {
        if (!value.HasValue) return null;
        if (value.Value < 1 || value.Value > 100)
            throw new DomainValidationException("invalid_offline_queue_limits", field + " must be between 1 and 100.");
        return value;
    }
}