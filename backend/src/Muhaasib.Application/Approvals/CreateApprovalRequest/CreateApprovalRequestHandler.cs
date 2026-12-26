using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Approvals.CreateApprovalRequest;

public class CreateApprovalRequestHandler : IRequestHandler<CreateApprovalRequestCommand, ApprovalRequestDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly IAuditWriter _audit;

    public CreateApprovalRequestHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IBusinessClock clock,
        IClientRequestContext clientContext,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _clock = clock;
        _clientContext = clientContext;
        _audit = audit;
    }

    public async Task<ApprovalRequestDto> Handle(CreateApprovalRequestCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        if (request.IsOffline || _clientContext.IsOfflineSync)
        {
            throw new DomainValidationException(
                "offline_approval_not_allowed",
                "Approval requests for online-only operations cannot be processed as offline sync.");
        }

        if (string.IsNullOrWhiteSpace(_clientContext.DeviceId))
        {
            throw new DomainValidationException(
                "device_id_required",
                "A non-empty X-Device-Id header is required to create an approval request.");
        }

        if (string.Equals(request.OperationType, ApprovalOperationTypes.ManualUdhaariThreshold, StringComparison.OrdinalIgnoreCase)
            || (string.Equals(request.OperationType, ApprovalOperationTypes.CreditLimitBreach, StringComparison.OrdinalIgnoreCase)
                && string.Equals(request.EntityType, "CustomerUdhaari", StringComparison.OrdinalIgnoreCase)))
        {
            throw new DomainValidationException(
                "udhaari_approval_endpoint_forbidden",
                "Standalone customer udhaari approval requests must be created via POST /api/customers/udhaari.");
        }

        var branchId = request.BranchId ?? _branchContext.CurrentBranchId;
        if (branchId.HasValue)
        {
            if (!_scope.HasBranchAccess(branchId.Value))
                throw new DomainException("forbidden", "You do not have access to the specified location.");

            var branchExists = await _db.Set<Branch>()
                .AnyAsync(b => b.TenantId == _scope.TenantId && b.Id == branchId.Value, ct);
            if (!branchExists)
                throw new DomainValidationException("branch_not_found", $"Location '{branchId.Value}' was not found.");
        }

        var approval = ApprovalRequest.Create(
            _scope.TenantId,
            branchId,
            request.OperationType,
            request.EntityType,
            request.EntityId,
            _scope.UserId,
            _clientContext.DeviceId,
            _clock.UtcNow,
            request.RequestedValue,
            request.BaselineValue,
            request.RequestReason,
            request.MetadataJson);

        await _db.Set<ApprovalRequest>().AddAsync(approval, ct);

        await _audit.WriteAsync(
            branchId: branchId,
            action: "approval_requested",
            entityType: "ApprovalRequest",
            entityId: approval.Id.ToString(),
            changes: new
            {
                approval.OperationType,
                approval.EntityType,
                approval.EntityId,
                approval.RequesterUserId,
                approval.RequesterDeviceId,
                approval.RequestedValue,
                approval.BaselineValue,
                approval.RequestReason
            },
            ct: ct);

        await _db.SaveChangesAsync(ct);

        return await ApprovalQueryHelper.MapOneAsync(_db, approval, ct);
    }
}
