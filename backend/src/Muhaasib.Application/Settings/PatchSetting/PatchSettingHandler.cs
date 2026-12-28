using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Identity;
using Muhaasib.Application.OfflineSync;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Platform.LogoUpload;
using Muhaasib.Application.Realtime;
using Muhaasib.Application.Savings;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Settings.PatchSetting;

public class PatchSettingHandler : IRequestHandler<PatchSettingCommand, Unit>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;
    private readonly TransactionPostCommitContext? _postCommit;
    private readonly ObjectStorageOptions _storageOptions;

    public PatchSettingHandler(
        IAppDbContext db,
        IAccessScope scope,
        IAuditWriter audit,
        TransactionPostCommitContext? postCommit = null,
        IOptions<ObjectStorageOptions>? storageOptions = null)
    {
        _db = db;
        _scope = scope;
        _audit = audit;
        _postCommit = postCommit;
        _storageOptions = storageOptions?.Value ?? new ObjectStorageOptions();
    }

    public async Task<Unit> Handle(PatchSettingCommand request, CancellationToken ct)
    {
        var key = request.Key.Trim();
        var valueJson = request.ValueJson;

        if (request.BranchId.HasValue)
        {
            if (!_scope.HasBranchAccess(request.BranchId.Value))
            {
                throw new DomainException("forbidden", "You do not have access to the specified branch.");
            }

            var branchExists = await _db.Set<Branch>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(b => b.TenantId == _scope.TenantId && b.Id == request.BranchId.Value, ct);
            if (!branchExists)
            {
                throw new DomainException("branch_not_found", "The specified branch does not exist in this tenant.");
            }
        }

        string? normalizedCreditLimitMode = null;
        SavingsSchemePolicyDto? normalizedSavingsPolicy = null;
        if (string.Equals(key, CreditLimitPolicySupport.SettingKey, StringComparison.OrdinalIgnoreCase))
        {
            if (request.BranchId.HasValue)
            {
                throw new DomainValidationException(
                    "invalid_credit_limit_policy",
                    "Credit limit policy is tenant-wide and cannot be scoped to a branch.");
            }

            normalizedCreditLimitMode = CreditLimitPolicySupport.ParseAndValidateJson(valueJson, isStored: false);
            key = CreditLimitPolicySupport.SettingKey;
            valueJson = CreditLimitPolicySupport.Serialize(normalizedCreditLimitMode);
        }
        else if (string.Equals(key, SavingsLimits.SettingsKey, StringComparison.OrdinalIgnoreCase))
        {
            if (!_scope.IsAuthenticated || !await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, _scope.UserId, ct))
            {
                throw new DomainException(
                    "forbidden",
                    "Only an owner can update savings scheme policy settings.");
            }
            if (request.BranchId.HasValue)
            {
                throw new DomainValidationException(
                    "invalid_savings_policy",
                    "Savings scheme policy is tenant-wide and cannot be scoped to a branch.");
            }

            normalizedSavingsPolicy = SavingsHelper.ParseAndValidatePolicyJson(valueJson);
            key = SavingsLimits.SettingsKey;
            valueJson = SavingsHelper.SerializePolicy(normalizedSavingsPolicy);
        }
        else if (string.Equals(key, "branding.logo_key", StringComparison.OrdinalIgnoreCase))
        {
            key = "branding.logo_key";
            string? rawLogoKey;
            try
            {
                rawLogoKey = JsonSerializer.Deserialize<string?>(valueJson);
            }
            catch (JsonException)
            {
                throw new DomainValidationException("invalid_logo_key", "branding.logo_key must be a JSON string or null.");
            }

            if (!string.IsNullOrWhiteSpace(rawLogoKey))
            {
                if (!LogoKeyValidator.TryNormalizeAndValidate(_scope.TenantId, rawLogoKey, _storageOptions.MediaBucket, out var normalizedLogoKey))
                {
                    throw new DomainValidationException(
                        "invalid_logo_key",
                        $"branding.logo_key must stay inside 'tenants/{_scope.TenantId}/branding/' without path traversal.");
                }
                valueJson = JsonSerializer.Serialize(normalizedLogoKey);
            }
        }
        else if (string.Equals(key, "shop_profile", StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, "shop_info", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var doc = JsonDocument.Parse(valueJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("logoUrl", out var logoUrlProp)
                    && logoUrlProp.ValueKind != JsonValueKind.Null)
                {
                    if (logoUrlProp.ValueKind != JsonValueKind.String)
                    {
                        throw new DomainValidationException("invalid_logo_key", "shop_profile.logoUrl must be a string.");
                    }

                    var rawLogoUrl = logoUrlProp.GetString();
                    if (!string.IsNullOrWhiteSpace(rawLogoUrl)
                        && !LogoKeyValidator.TryNormalizeAndValidate(_scope.TenantId, rawLogoUrl, _storageOptions.MediaBucket, out _))
                    {
                        throw new DomainValidationException(
                            "invalid_logo_key",
                            $"shop_profile.logoUrl must reference an object inside 'tenants/{_scope.TenantId}/branding/'.");
                    }
                }
            }
            catch (JsonException)
            {
                throw new DomainValidationException("invalid_setting_json", $"Setting '{key}' must be valid JSON.");
            }
        }
        else if (string.Equals(key, OfflineQueueLimitsSupport.SettingKey, StringComparison.OrdinalIgnoreCase))
        {
            if (request.BranchId.HasValue)
            {
                throw new DomainValidationException(
                    "invalid_offline_queue_limits",
                    "Offline queue limits are tenant-wide and cannot be scoped to a branch.");
            }

            OfflineQueueLimitsPayload? payload;
            try
            {
                payload = JsonSerializer.Deserialize<OfflineQueueLimitsPayload>(valueJson, JsonOptions);
            }
            catch (JsonException)
            {
                throw new DomainValidationException(
                    "invalid_offline_queue_limits",
                    "offline_queue_limits must be a valid JSON object.");
            }

            if (payload is null)
            {
                throw new DomainValidationException(
                    "invalid_offline_queue_limits",
                    "offline_queue_limits cannot be null.");
            }

            var config = OfflineQueueLimitsSupport.ValidateAndNormalize(payload.Default, payload.Scoped);
            foreach (var rule in config.Scoped)
            {
                if (rule.Scope != OfflineQueueLimitScopes.Shop || rule.ScopeId is null) continue;
                var shopId = Guid.Parse(rule.ScopeId);
                var exists = await _db.Set<Branch>()
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .AnyAsync(b => b.TenantId == _scope.TenantId && b.Id == shopId, ct);
                if (!exists)
                {
                    throw new DomainValidationException(
                        "invalid_offline_queue_limits",
                        "Shop scope references branch '" + rule.ScopeId + "' which was not found.");
                }
            }

            key = OfflineQueueLimitsSupport.SettingKey;
            valueJson = OfflineQueueLimitsSupport.Serialize(config);
        }

        if (request.BranchId == null)
        {
            await _db.ExecuteRawSqlAsync(@"
                INSERT INTO settings (tenant_id, branch_id, key, value)
                VALUES ({0}, NULL, {1}, {2}::jsonb)
                ON CONFLICT (tenant_id, branch_id_key, key)
                DO UPDATE SET value = EXCLUDED.value",
                new object[] { _scope.TenantId, key, valueJson },
                ct);
        }
        else
        {
            await _db.ExecuteRawSqlAsync(@"
                INSERT INTO settings (tenant_id, branch_id, key, value)
                VALUES ({0}, {1}, {2}, {3}::jsonb)
                ON CONFLICT (tenant_id, branch_id_key, key)
                DO UPDATE SET value = EXCLUDED.value",
                new object[] { _scope.TenantId, request.BranchId.Value, key, valueJson },
                ct);
        }

        _postCommit?.EnqueueRealtimeRefresh(_scope.TenantId, RealtimeEventScopes.Settings, request.BranchId);

        if (normalizedCreditLimitMode is not null)
        {
            await _audit.WriteAsync(
                branchId: null,
                action: "settings.credit_limit_policy_updated",
                entityType: "Setting",
                entityId: key,
                changes: new { defaultBreachMode = normalizedCreditLimitMode },
                ct: ct);
            await _db.SaveChangesAsync(ct);
        }
        else if (normalizedSavingsPolicy is not null)
        {
            await _audit.WriteAsync(
                branchId: null,
                action: "savings.policy_updated",
                entityType: "Setting",
                entityId: key,
                changes: normalizedSavingsPolicy,
                ct: ct);
            await _db.SaveChangesAsync(ct);
        }

        return Unit.Value;
    }

    private sealed record OfflineQueueLimitsPayload(
        OfflineQueueLimitRuleDto? Default,
        IReadOnlyList<OfflineQueueScopedLimitDto>? Scoped);
}
