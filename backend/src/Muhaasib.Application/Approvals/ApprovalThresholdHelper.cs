using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Identity;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Approvals;

internal sealed record ApprovedThresholdCheckResult(
    ApprovalRequest Approval,
    decimal EffectiveThreshold);

internal static class ApprovalThresholdHelper
{
    /// <summary>
    /// Resolves the effective approval threshold for a worker: per-worker override wins over global default.
    /// Returns <c>null</c> when no threshold is configured.
    /// </summary>
    public static async Task<decimal?> ResolveEffectiveThresholdAsync(
        IAppDbContext db,
        Guid tenantId,
        string operationType,
        Guid workerUserId,
        CancellationToken ct)
    {
        var canonicalOp = ApprovalThreshold.NormalizeOperationType(operationType);

        var rows = await db.Set<ApprovalThreshold>()
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId
                && t.OperationType == canonicalOp
                && (t.WorkerUserId == workerUserId || t.WorkerUserId == null))
            .Select(t => new { t.WorkerUserId, t.ThresholdAmount })
            .ToListAsync(ct);

        var workerOverride = rows.FirstOrDefault(r => r.WorkerUserId == workerUserId);
        if (workerOverride is not null)
            return workerOverride.ThresholdAmount;

        var globalDefault = rows.FirstOrDefault(r => r.WorkerUserId == null);
        return globalDefault?.ThresholdAmount;
    }

    /// <summary>
    /// Enforces owner-configured approval thresholds for non-owner workers (requirements §4.4, §9.3, §11.2).
    /// Returns <c>null</c> when the caller is a live owner, no threshold is configured, or <paramref name="amount"/> is within the limit.
    /// Otherwise validates and returns the single-use approved <see cref="ApprovalRequest"/>.
    /// </summary>
    public static async Task<ApprovedThresholdCheckResult?> EnsureThresholdSatisfiedAsync(
        IAppDbContext db,
        IAccessScope scope,
        string operationType,
        decimal amount,
        Guid? branchId,
        string expectedEntityType,
        string? expectedEntityId,
        Guid? approvalRequestId,
        Func<Guid, Task<bool>> isAlreadyUsedAsync,
        string requiredErrorCode,
        string alreadyUsedErrorCode,
        CancellationToken ct)
    {
        var roundedAmount = Money.Round2(amount);
        if (roundedAmount <= 0m)
            return null;

        var access = await UserAccessLoader.LoadAsync(db, scope.UserId, scope.TenantId, ct);
        var hasLiveRoles = access.AllBranches || access.Permissions.Count > 0;
        var isOwner = hasLiveRoles ? access.IsOwner : scope.IsOwner;
        if (isOwner)
            return null;

        var threshold = await ResolveEffectiveThresholdAsync(db, scope.TenantId, operationType, scope.UserId, ct);
        if (!threshold.HasValue || roundedAmount <= threshold.Value)
            return null;

        if (!approvalRequestId.HasValue)
        {
            throw new DomainValidationException(
                requiredErrorCode,
                $"Amount {roundedAmount:F2} exceeds your permitted threshold of {threshold.Value:F2}. An owner-approved {operationType} request is required before posting.");
        }

        if (approvalRequestId.Value == Guid.Empty)
        {
            throw new DomainValidationException(
                requiredErrorCode,
                $"A valid owner-approved {operationType} request ID is required.");
        }

        var approval = await db.Set<ApprovalRequest>()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == approvalRequestId.Value && a.TenantId == scope.TenantId, ct);

        if (approval is null
            || !string.Equals(approval.OperationType, operationType, StringComparison.Ordinal)
            || approval.Decision != ApprovalDecision.Approved
            || approval.RequesterUserId != scope.UserId)
        {
            throw new DomainValidationException(
                requiredErrorCode,
                $"A valid owner-approved {operationType} request for the current user is required.");
        }

        if (!string.Equals(approval.EntityType, expectedEntityType, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainValidationException(
                requiredErrorCode,
                $"The {operationType} approval request must target entity type '{expectedEntityType}'.");
        }

        if (expectedEntityId is not null)
        {
            var matched = !string.IsNullOrWhiteSpace(approval.EntityId)
                && (Guid.TryParse(expectedEntityId.Trim(), out var expectedGuid)
                    && Guid.TryParse(approval.EntityId.Trim(), out var approvedGuid)
                        ? expectedGuid == approvedGuid
                        : string.Equals(approval.EntityId.Trim(), expectedEntityId.Trim(), StringComparison.OrdinalIgnoreCase));

            if (!matched)
            {
                throw new DomainValidationException(
                    requiredErrorCode,
                    $"The {operationType} approval request does not match the target {expectedEntityType}.");
            }
        }
        else if (!string.IsNullOrWhiteSpace(approval.EntityId)
                 && string.Equals(expectedEntityType, "Supplier", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainValidationException(
                requiredErrorCode,
                "A supplier-specific approval request cannot be used for a purchase without a linked supplier.");
        }

        if (approval.BranchId.HasValue && approval.BranchId != branchId)
        {
            throw new DomainValidationException(
                requiredErrorCode,
                $"The {operationType} approval request is scoped to a different location.");
        }

        if (!approval.RequestedValue.HasValue || roundedAmount > approval.RequestedValue.Value)
        {
            throw new DomainValidationException(
                requiredErrorCode,
                $"Approved amount ({(approval.RequestedValue.HasValue ? approval.RequestedValue.Value.ToString("F2") : "missing")}) does not cover {roundedAmount:F2}.");
        }

        if (await isAlreadyUsedAsync(approval.Id))
        {
            throw new DomainValidationException(
                alreadyUsedErrorCode,
                $"This {operationType} approval request has already been used.");
        }

        return new ApprovedThresholdCheckResult(approval, threshold.Value);
    }

    public static bool IsUniqueViolationFor(DbUpdateException ex, string indexName)
    {
        var current = ex.InnerException;
        while (current is not null)
        {
            if (current is DbException dbEx
                && string.Equals(dbEx.SqlState, "23505", StringComparison.Ordinal)
                && current.Message.Contains(indexName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            current = current.InnerException;
        }

        return false;
    }

    public static object BuildApprovalAuditPayload(
        string entityType,
        Guid entityId,
        decimal amount,
        ApprovedThresholdCheckResult approved) => new
    {
        EntityType = entityType,
        EntityId = entityId,
        Amount = amount,
        EffectiveThreshold = approved.EffectiveThreshold,
        ApprovalRequestId = approved.Approval.Id,
        approved.Approval.RequesterUserId,
        approved.Approval.RequesterDeviceId,
        approved.Approval.ApproverUserId,
        approved.Approval.ApproverDeviceId,
        approved.Approval.RequestedValue,
        approved.Approval.Decision,
        approved.Approval.DecidedAt,
        approved.Approval.DecisionComment
    };
}
