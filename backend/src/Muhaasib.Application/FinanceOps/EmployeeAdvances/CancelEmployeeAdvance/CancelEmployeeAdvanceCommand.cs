using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.EmployeeAdvances.CancelEmployeeAdvance;

public record CancelEmployeeAdvanceCommand(
    Guid AdvanceId,
    string Reason,
    uint? ExpectedRowVersion = null)
    : IRequest<EmployeeAdvanceDto>, IRequiresOwner, IOnlineOnlyOperation, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "employee-advances.cancel";
    public bool IdempotencyRequired => false;
}

public class CancelEmployeeAdvanceValidator : AbstractValidator<CancelEmployeeAdvanceCommand>
{
    public CancelEmployeeAdvanceValidator()
    {
        RuleFor(x => x.AdvanceId).NotEmpty().WithErrorCode("employee_advance_not_found");
        RuleFor(x => x.Reason)
            .NotEmpty().WithErrorCode("cancel_reason_required")
            .MaximumLength(EmployeeAdvanceLimits.MaxReasonLength).WithErrorCode("invalid_cancel_reason");
    }
}

public class CancelEmployeeAdvanceHandler : IRequestHandler<CancelEmployeeAdvanceCommand, EmployeeAdvanceDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;

    public CancelEmployeeAdvanceHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
    }

    public async Task<EmployeeAdvanceDto> Handle(CancelEmployeeAdvanceCommand request, CancellationToken ct)
    {
        var deviceId = EmployeeAdvanceHelper.RequireDeviceId(_scope, _clientContext);
        var advance = await _db.Set<EmployeeAdvance>()
            .FirstOrDefaultAsync(a => a.Id == request.AdvanceId && a.TenantId == _scope.TenantId, ct)
            ?? throw new DomainException("employee_advance_not_found", $"Employee advance '{request.AdvanceId}' was not found.");

        if (request.ExpectedRowVersion.HasValue && advance.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainException("employee_advance_stale_state", "This employee advance was modified concurrently. Please reload and try again.");

        var now = _clock.UtcNow;
        advance.Cancel(_scope.UserId, deviceId, request.Reason, now);

        await _audit.WriteAsync(
            branchId: advance.BranchId,
            action: "employee_advance.cancelled",
            entityType: "EmployeeAdvance",
            entityId: advance.Id.ToString(),
            changes: new
            {
                advance.EmployeeUserId,
                advance.PrincipalAmount,
                advance.Status,
                advance.CancelReason,
                advance.CancelledByUserId,
                advance.CancelledByDeviceId,
                advance.CancelledAt
            },
            ct: ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainException("employee_advance_stale_state", "This employee advance was modified concurrently. Please reload and try again.");
        }

        var dtos = await EmployeeAdvanceHelper.MapAdvanceDtosAsync(_db, _scope.TenantId, [advance], ct);
        return dtos[0];
    }
}
