using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli.Assignments.CancelWasooliAssignment;

public record CancelWasooliAssignmentCommand(
    Guid AssignmentId,
    string? Reason = null,
    uint? ExpectedRowVersion = null)
    : IRequest<WasooliAssignmentDto>, IRequiresPermission, ISerializableRequest
{
    public string RequiredPermission => PermissionCatalog.WasooliManage;
}

public class CancelWasooliAssignmentValidator : AbstractValidator<CancelWasooliAssignmentCommand>
{
    public CancelWasooliAssignmentValidator()
    {
        RuleFor(x => x.AssignmentId).NotEmpty();
        RuleFor(x => x.Reason).MaximumLength(WasooliAssignment.MaxCancelReasonLength);
    }
}

public class CancelWasooliAssignmentHandler
    : IRequestHandler<CancelWasooliAssignmentCommand, WasooliAssignmentDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;

    public CancelWasooliAssignmentHandler(
        IAppDbContext db,
        IAccessScope scope,
        IAuditWriter audit,
        IBusinessClock clock)
    {
        _db = db;
        _scope = scope;
        _audit = audit;
        _clock = clock;
    }

    public async Task<WasooliAssignmentDto> Handle(CancelWasooliAssignmentCommand request, CancellationToken ct)
    {
        await WasooliHelper.EnsureManageAccessAsync(
            _db, _scope, "You do not have permission to cancel wasooli assignments.", ct);

        var assignment = await _db.Set<WasooliAssignment>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Id == request.AssignmentId, ct)
            ?? throw new DomainValidationException("wasooli_assignment_not_found", $"Wasooli assignment '{request.AssignmentId}' was not found.");

        if (request.ExpectedRowVersion.HasValue && assignment.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainValidationException("wasooli_assignment_stale_state", "Assignment was modified by another request. Reload and retry.");

        assignment.Cancel(_scope.UserId, request.Reason, _clock.UtcNow);

        await _audit.WriteAsync(
            assignment.BranchId,
            "wasooli.assignment_cancelled",
            "WasooliAssignment",
            assignment.Id.ToString(),
            new { assignment.WorkerUserId, assignment.CustomerId, assignment.CancelReason },
            ct);

        await _db.SaveChangesAsync(ct);

        var dtos = await WasooliHelper.BuildAssignmentDtosAsync(_db, _scope.TenantId, new[] { assignment }, recentPaymentsLimit: 10, ct);
        return dtos[0];
    }
}
