using FluentValidation;
using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.EmployeeAdvances.CreateEmployeeAdvance;

public record CreateEmployeeAdvanceCommand(
    Guid EmployeeUserId,
    string AdvanceType,
    decimal PrincipalAmount,
    DateOnly? AdvanceDate = null,
    Guid? BranchId = null,
    string? Notes = null)
    : IRequest<EmployeeAdvanceDto>, IRequiresOwner, IOnlineOnlyOperation, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "employee-advances.create";
    public bool IdempotencyRequired => false;
}

public class CreateEmployeeAdvanceValidator : AbstractValidator<CreateEmployeeAdvanceCommand>
{
    public CreateEmployeeAdvanceValidator()
    {
        RuleFor(x => x.EmployeeUserId).NotEmpty().WithErrorCode("invalid_employee_user_id");
        RuleFor(x => x.AdvanceType)
            .NotEmpty().WithErrorCode("invalid_advance_type")
            .Must(EmployeeAdvanceType.IsValid).WithErrorCode("invalid_advance_type")
            .WithMessage("AdvanceType must be SalaryAdvance or EmployeeLoan.");
        RuleFor(x => x.PrincipalAmount)
            .GreaterThan(0m).WithErrorCode("invalid_advance_amount")
            .LessThanOrEqualTo(EmployeeAdvanceLimits.MaxAmount).WithErrorCode("invalid_advance_amount");
        RuleFor(x => x.Notes).MaximumLength(EmployeeAdvanceLimits.MaxNotesLength).WithErrorCode("invalid_advance_notes");
        RuleFor(x => x.BranchId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithErrorCode("branch_context_required");
    }
}

public class CreateEmployeeAdvanceHandler : IRequestHandler<CreateEmployeeAdvanceCommand, EmployeeAdvanceDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;

    public CreateEmployeeAdvanceHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
    }

    public async Task<EmployeeAdvanceDto> Handle(CreateEmployeeAdvanceCommand request, CancellationToken ct)
    {
        var deviceId = EmployeeAdvanceHelper.RequireDeviceId(_scope, _clientContext);
        var employee = await EmployeeAdvanceHelper.LoadTenantUserOrThrowAsync(
            _db, _scope.TenantId, request.EmployeeUserId, "employee_not_found", "Employee", ct);

        var branchId = request.BranchId ?? _branchContext.CurrentBranchId;
        if (branchId.HasValue)
        {
            await EmployeeAdvanceHelper.LoadTenantBranchOrThrowAsync(
                _db, _scope.TenantId, branchId.Value, requireActive: true, requireCashBalance: false, ct);
        }

        var now = _clock.UtcNow;
        var advanceDate = request.AdvanceDate ?? _clock.BusinessDate;

        var advance = EmployeeAdvance.CreateApproved(
            tenantId: _scope.TenantId,
            employeeUserId: employee.Id,
            branchId: branchId,
            advanceType: request.AdvanceType,
            principalAmount: request.PrincipalAmount,
            advanceDate: advanceDate,
            notes: request.Notes,
            ownerUserId: _scope.UserId,
            ownerDeviceId: deviceId,
            now: now);

        await _db.Set<EmployeeAdvance>().AddAsync(advance, ct);

        await _audit.WriteAsync(
            branchId: branchId,
            action: "employee_advance.created_and_approved",
            entityType: "EmployeeAdvance",
            entityId: advance.Id.ToString(),
            changes: new
            {
                advance.EmployeeUserId,
                advance.AdvanceType,
                advance.PrincipalAmount,
                advance.AdvanceDate,
                advance.Status,
                advance.ApprovedByUserId,
                advance.ApprovedByDeviceId,
                advance.ApprovedAt,
                advance.Notes
            },
            ct: ct);

        await _db.SaveChangesAsync(ct);

        var dtos = await EmployeeAdvanceHelper.MapAdvanceDtosAsync(_db, _scope.TenantId, [advance], ct);
        return dtos[0];
    }
}
