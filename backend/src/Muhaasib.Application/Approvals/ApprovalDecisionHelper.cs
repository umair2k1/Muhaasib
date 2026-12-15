using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Approvals;

internal static class ApprovalDecisionHelper
{
    public static async Task<ApprovalRequestDto> DecideAsync(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IClientRequestContext clientContext,
        IAuditWriter audit,
        Guid approvalRequestId,
        bool approve,
        string? comment,
        bool isOfflineBody,
        uint? expectedRowVersion,
        CancellationToken ct)
    {
        if (isOfflineBody || clientContext.IsOfflineSync)
        {
            throw new DomainValidationException(
                "offline_approval_not_allowed",
                "Owner approval decisions are online-only and cannot execute offline.");
        }

        if (string.IsNullOrWhiteSpace(clientContext.DeviceId))
        {
            throw new DomainValidationException(
                "device_id_required",
                "A non-empty X-Device-Id header is required to decide an approval request.");
        }

        var entity = await db.Set<ApprovalRequest>()
            .FirstOrDefaultAsync(x => x.Id == approvalRequestId && x.TenantId == scope.TenantId, ct);
        if (entity is null)
            throw new DomainValidationException("approval_not_found", $"Approval request '{approvalRequestId}' was not found.");

        if (expectedRowVersion.HasValue && entity.RowVersion != expectedRowVersion.Value)
        {
            throw new DomainValidationException(
                "approval_stale_state",
                "This approval request was modified or replaced since you opened it. Please reload and review again.");
        }

        var decidedAt = clock.UtcNow;
        if (approve)
            entity.Approve(scope.UserId, clientContext.DeviceId, decidedAt, comment);
        else
            entity.Reject(scope.UserId, clientContext.DeviceId, decidedAt, comment);

        await audit.WriteAsync(
            branchId: entity.BranchId,
            action: approve ? "approval_approved" : "approval_rejected",
            entityType: "ApprovalRequest",
            entityId: entity.Id.ToString(),
            changes: new
            {
                entity.OperationType,
                entity.EntityType,
                entity.EntityId,
                entity.RequesterUserId,
                entity.RequesterDeviceId,
                entity.ApproverUserId,
                entity.ApproverDeviceId,
                entity.RequestedValue,
                entity.BaselineValue,
                entity.Decision,
                entity.DecidedAt,
                entity.DecisionComment
            },
            ct: ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainValidationException(
                "approval_not_pending",
                "This approval request was already decided concurrently.");
        }

        return await ApprovalQueryHelper.MapOneAsync(db, entity, ct);
    }
}
