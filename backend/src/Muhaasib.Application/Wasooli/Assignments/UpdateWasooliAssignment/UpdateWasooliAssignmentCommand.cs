using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli.Assignments.UpdateWasooliAssignment;

public record UpdateWasooliAssignmentCommand(
    Guid AssignmentId,
    decimal? TargetAmount = null,
    bool UpdateTargetAmount = false,
    DateOnly? DueDate = null,
    bool UpdateDueDate = false,
    string? Notes = null,
    bool UpdateNotes = false,
    bool MarkCompleted = false,
    uint? ExpectedRowVersion = null)
    : IRequest<WasooliAssignmentDto>, IRequiresPermission, ISerializableRequest
{
    public string RequiredPermission => PermissionCatalog.WasooliManage;
}

public class UpdateWasooliAssignmentValidator : AbstractValidator<UpdateWasooliAssignmentCommand>
{
    public UpdateWasooliAssignmentValidator()
    {
        RuleFor(x => x.AssignmentId).NotEmpty();
        RuleFor(x => x.TargetAmount).GreaterThan(0m).When(x => x.UpdateTargetAmount && x.TargetAmount.HasValue);
        RuleFor(x => x.Notes).MaximumLength(WasooliAssignment.MaxNotesLength).When(x => x.UpdateNotes);
    }
}

public class UpdateWasooliAssignmentHandler
    : IRequestHandler<UpdateWasooliAssignmentCommand, WasooliAssignmentDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;

    public UpdateWasooliAssignmentHandler(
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

    public async Task<WasooliAssignmentDto> Handle(UpdateWasooliAssignmentCommand request, CancellationToken ct)
    {
        await WasooliHelper.EnsureManageAccessAsync(
            _db, _scope, "You do not have permission to update wasooli assignments.", ct);

        var assignment = await _db.Set<WasooliAssignment>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Id == request.AssignmentId, ct)
            ?? throw new DomainValidationException("wasooli_assignment_not_found", $"Wasooli assignment '{request.AssignmentId}' was not found.");

        if (request.ExpectedRowVersion.HasValue && assignment.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainValidationException("wasooli_assignment_stale_state", "Assignment was modified by another request. Reload and retry.");

        var now = _clock.UtcNow;
        if (request.UpdateTargetAmount || request.UpdateDueDate || request.UpdateNotes)
        {
            assignment.UpdateDetails(
                request.TargetAmount,
                request.UpdateTargetAmount,
                request.DueDate,
                request.UpdateDueDate,
                request.Notes,
                request.UpdateNotes,
                now);
        }

        if (request.MarkCompleted)
        {
            assignment.MarkCompleted(now);
        }

        await _audit.WriteAsync(
            assignment.BranchId,
            request.MarkCompleted ? "wasooli.assignment_completed" : "wasooli.assignment_updated",
            "WasooliAssignment",
            assignment.Id.ToString(),
            new { assignment.TargetAmount, assignment.DueDate, assignment.Status },
            ct);

        await _db.SaveChangesAsync(ct);

        var dtos = await WasooliHelper.BuildAssignmentDtosAsync(_db, _scope.TenantId, new[] { assignment }, recentPaymentsLimit: 10, ct);
        return dtos[0];
    }
}
