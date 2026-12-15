using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Approvals.CancelApprovalRequest;

public class CancelApprovalRequestHandler : IRequestHandler<CancelApprovalRequestCommand, ApprovalRequestDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly IAuditWriter _audit;

    public CancelApprovalRequestHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IClientRequestContext clientContext,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _clientContext = clientContext;
        _audit = audit;
    }

    public async Task<ApprovalRequestDto> Handle(CancelApprovalRequestCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        if (string.IsNullOrWhiteSpace(_clientContext.DeviceId))
        {
            throw new DomainValidationException(
                "device_id_required",
                "A non-empty X-Device-Id header is required to cancel an approval request.");
        }

        var entity = await _db.Set<ApprovalRequest>()
            .FirstOrDefaultAsync(x => x.Id == request.Id && x.TenantId == _scope.TenantId, ct);
        if (entity is null)
            throw new DomainValidationException("approval_not_found", $"Approval request '{request.Id}' was not found.");

        if (request.ExpectedRowVersion.HasValue && entity.RowVersion != request.ExpectedRowVersion.Value)
        {
            throw new DomainValidationException(
                "approval_stale_state",
                "This approval request was modified or replaced since you opened it. Please reload and review again.");
        }

        var cancelledDeviceId = _clientContext.DeviceId.Trim();
        entity.Cancel(_scope.UserId, cancelledDeviceId, _clock.UtcNow, request.Comment);

        await _audit.WriteAsync(
            branchId: entity.BranchId,
            action: "approval_cancelled",
            entityType: "ApprovalRequest",
            entityId: entity.Id.ToString(),
            changes: new
            {
                entity.OperationType,
                entity.EntityType,
                entity.EntityId,
                entity.RequesterUserId,
                entity.RequesterDeviceId,
                CancelledDeviceId = cancelledDeviceId,
                entity.Decision,
                entity.DecidedAt,
                entity.DecisionComment
            },
            ct: ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainValidationException(
                "approval_not_pending",
                "This approval request was already decided concurrently.");
        }

        return await ApprovalQueryHelper.MapOneAsync(_db, entity, ct);
    }
}
