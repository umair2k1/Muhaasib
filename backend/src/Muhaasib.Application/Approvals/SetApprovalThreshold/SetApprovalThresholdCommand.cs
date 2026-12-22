using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Approvals.SetApprovalThreshold;

public record SetApprovalThresholdCommand(
    string OperationType,
    decimal ThresholdAmount,
    Guid? WorkerUserId = null)
    : IRequest<ApprovalThresholdDto>, IRequiresOwner, IOnlineOnlyOperation, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "approvals.thresholds.set";
    public bool IdempotencyRequired => false;
}

public class SetApprovalThresholdValidator : AbstractValidator<SetApprovalThresholdCommand>
{
    public SetApprovalThresholdValidator()
    {
        RuleFor(x => x.OperationType)
            .NotEmpty()
            .Must(ApprovalThreshold.IsSupportedOperationType)
            .WithErrorCode("invalid_approval_threshold_operation")
            .WithMessage($"OperationType must be one of: {string.Join(", ", ApprovalThreshold.SupportedOperationTypes)}.");

        RuleFor(x => x.ThresholdAmount)
            .Must(a => Money.Round2(a) >= 0m && Money.Round2(a) <= ApprovalThreshold.MaxThresholdAmount)
            .WithErrorCode("invalid_approval_threshold")
            .WithMessage("ThresholdAmount must be non-negative and within the supported numeric(18,2) range.");

        RuleFor(x => x.WorkerUserId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithErrorCode("invalid_worker_user_id")
            .WithMessage("WorkerUserId cannot be empty.");
    }
}

public class SetApprovalThresholdHandler : IRequestHandler<SetApprovalThresholdCommand, ApprovalThresholdDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;

    public SetApprovalThresholdHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
    }

    public async Task<ApprovalThresholdDto> Handle(SetApprovalThresholdCommand request, CancellationToken ct)
    {
        var canonicalOp = ApprovalThreshold.NormalizeOperationType(request.OperationType);

        string? workerDisplayName = null;
        if (request.WorkerUserId.HasValue)
        {
            var worker = await _db.Set<User>()
                .AsNoTracking()
                .Where(u => u.TenantId == _scope.TenantId && u.Id == request.WorkerUserId.Value)
                .Select(u => new { u.Id, u.DisplayName })
                .FirstOrDefaultAsync(ct);

            if (worker is null)
            {
                throw new DomainException("user_not_found", $"User '{request.WorkerUserId.Value}' was not found.");
            }

            workerDisplayName = worker.DisplayName;
        }

        var existing = await _db.Set<ApprovalThreshold>()
            .FirstOrDefaultAsync(t => t.TenantId == _scope.TenantId
                && t.OperationType == canonicalOp
                && t.WorkerUserId == request.WorkerUserId, ct);

        decimal? previousAmount = existing?.ThresholdAmount;
        var now = _clock.UtcNow;

        ApprovalThreshold entity;
        if (existing is null)
        {
            entity = ApprovalThreshold.Create(
                _scope.TenantId,
                canonicalOp,
                request.WorkerUserId,
                request.ThresholdAmount,
                _scope.UserId,
                now);
            await _db.Set<ApprovalThreshold>().AddAsync(entity, ct);
        }
        else
        {
            existing.UpdateThreshold(request.ThresholdAmount, _scope.UserId, now);
            entity = existing;
        }

        await _audit.WriteAsync(
            branchId: null,
            action: "approval_threshold_updated",
            entityType: "ApprovalThreshold",
            entityId: entity.Id.ToString(),
            changes: new
            {
                entity.OperationType,
                entity.WorkerUserId,
                PreviousThresholdAmount = previousAmount,
                NewThresholdAmount = entity.ThresholdAmount,
                UpdatedByUserId = _scope.UserId
            },
            ct: ct);

        await _db.SaveChangesAsync(ct);

        var updatedByName = await _db.Set<User>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId == _scope.TenantId && u.Id == _scope.UserId)
            .Select(u => u.DisplayName)
            .FirstOrDefaultAsync(ct);

        return new ApprovalThresholdDto(
            entity.Id,
            entity.OperationType,
            entity.WorkerUserId,
            workerDisplayName,
            entity.ThresholdAmount,
            entity.UpdatedByUserId,
            updatedByName,
            entity.UpdatedAt,
            entity.RowVersion);
    }
}
