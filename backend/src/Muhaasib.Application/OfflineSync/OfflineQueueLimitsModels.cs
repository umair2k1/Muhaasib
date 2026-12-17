namespace Muhaasib.Application.OfflineSync;

/// <summary>
/// Configurable offline queue threshold rule (req §17.8). Null numeric fields mean that dimension is unlimited.
/// </summary>
public record OfflineQueueLimitRuleDto(
    decimal? MaxPendingValue = null,
    int? MaxPendingCount = null,
    int? MaxOfflineDurationMinutes = null,
    int? WarningPercent = null);

/// <summary>
/// A scoped override for the tenant offline queue policy. Scope is one of Tenant, Shop, Device, Worker.
/// </summary>
public record OfflineQueueScopedLimitDto(
    string Scope,
    string? ScopeId = null,
    decimal? MaxPendingValue = null,
    int? MaxPendingCount = null,
    int? MaxOfflineDurationMinutes = null,
    int? WarningPercent = null);

public record OfflineQueueLimitsDto(
    OfflineQueueLimitRuleDto Default,
    IReadOnlyList<OfflineQueueScopedLimitDto> Scoped,
    OfflineQueueLimitRuleDto Effective,
    string EffectiveScope);

public record SetOfflineQueueLimitsBody(
    OfflineQueueLimitRuleDto? Default,
    IReadOnlyList<OfflineQueueScopedLimitDto>? Scoped = null);

public record EvaluateOfflineQueuePolicyBody(
    string OperationId,
    Guid? BranchId = null,
    decimal PendingValue = 0m,
    int PendingCount = 0,
    DateTimeOffset? OfflineSince = null);

public record OfflineQueuePolicyDecisionDto(
    string Decision,
    bool Warning,
    bool HardLimitBreached,
    string EffectiveScope,
    OfflineQueueLimitRuleDto EffectiveLimits,
    IReadOnlyList<string> BreachedDimensions,
    decimal? HighestUsagePercent,
    string? PendingApprovalRequestId,
    string? ApprovedExceptionId,
    string? Reason);

public static class OfflineQueuePolicyDecisions
{
    public const string WithinLimit = "within_limit";
    public const string Warning = "warning";
    public const string OwnerReviewRequired = "owner_review_required";
    public const string ApprovedException = "approved_exception";
}

public static class OfflineQueueLimitScopes
{
    public const string Tenant = "Tenant";
    public const string Shop = "Shop";
    public const string Device = "Device";
    public const string Worker = "Worker";

    public static string? TryNormalize(string? scope)
    {
        if (string.IsNullOrWhiteSpace(scope)) return null;
        var trimmed = scope.Trim();
        if (trimmed.Equals(Tenant, StringComparison.OrdinalIgnoreCase)) return Tenant;
        if (trimmed.Equals(Shop, StringComparison.OrdinalIgnoreCase)) return Shop;
        if (trimmed.Equals(Device, StringComparison.OrdinalIgnoreCase)) return Device;
        if (trimmed.Equals(Worker, StringComparison.OrdinalIgnoreCase)) return Worker;
        return null;
    }
}