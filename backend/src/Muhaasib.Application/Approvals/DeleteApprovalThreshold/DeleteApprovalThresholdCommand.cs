using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Approvals.DeleteApprovalThreshold;

public record DeleteApprovalThresholdCommand(
    string OperationType,
    Guid? WorkerUserId = null)
    : IRequest, IRequiresOwner, IOnlineOnlyOperation, IHighImpactOperation, ISerializableRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
}

public class DeleteApprovalThresholdValidator : AbstractValidator<DeleteApprovalThresholdCommand>
{
    public DeleteApprovalThresholdValidator()
    {
        RuleFor(x => x.OperationType)
            .NotEmpty()
            .Must(ApprovalThreshold.IsSupportedOperationType)
            .WithErrorCode("invalid_approval_threshold_operation")
            .WithMessage($"OperationType must be one of: {string.Join(", ", ApprovalThreshold.SupportedOperationTypes)}.");

        RuleFor(x => x.WorkerUserId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithErrorCode("invalid_worker_user_id")
            .WithMessage("WorkerUserId cannot be empty.");
    }
}

public class DeleteApprovalThresholdHandler : IRequestHandler<DeleteApprovalThresholdCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;

    public DeleteApprovalThresholdHandler(IAppDbContext db, IAccessScope scope, IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _audit = audit;
    }

    public async Task Handle(DeleteApprovalThresholdCommand request, CancellationToken ct)
    {
        var canonicalOp = ApprovalThreshold.NormalizeOperationType(request.OperationType);

        var existing = await _db.Set<ApprovalThreshold>()
            .FirstOrDefaultAsync(t => t.TenantId == _scope.TenantId
                && t.OperationType == canonicalOp
                && t.WorkerUserId == request.WorkerUserId, ct);

        if (existing is null)
        {
            throw new DomainException("approval_threshold_not_found", "The specified approval threshold was not found.");
        }

        _db.Set<ApprovalThreshold>().Remove(existing);

        await _audit.WriteAsync(
            branchId: null,
            action: "approval_threshold_removed",
            entityType: "ApprovalThreshold",
            entityId: existing.Id.ToString(),
            changes: new
            {
                existing.OperationType,
                existing.WorkerUserId,
                RemovedThresholdAmount = existing.ThresholdAmount,
                RemovedByUserId = _scope.UserId
            },
            ct: ct);

        await _db.SaveChangesAsync(ct);
    }
}
