using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.EmployeeAdvances.DisburseEmployeeAdvance;

public record DisburseEmployeeAdvanceCommand(
    Guid AdvanceId,
    string PaymentMode,
    DateOnly? DisbursementDate = null,
    Guid? BranchId = null,
    Guid? PaymentAccountId = null,
    string? Reference = null,
    string? Notes = null,
    uint? ExpectedRowVersion = null)
    : IRequest<EmployeeAdvanceDetailDto>, IRequiresOwner, IOnlineOnlyOperation, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "employee-advances.disburse";
    public bool IdempotencyRequired => false;
}

public class DisburseEmployeeAdvanceValidator : AbstractValidator<DisburseEmployeeAdvanceCommand>
{
    public DisburseEmployeeAdvanceValidator()
    {
        RuleFor(x => x.AdvanceId).NotEmpty().WithErrorCode("employee_advance_not_found");
        RuleFor(x => x.PaymentMode)
            .NotEmpty().WithErrorCode("invalid_payment_mode")
            .Must(ExpensePaymentMode.IsValid).WithErrorCode("invalid_payment_mode");
        RuleFor(x => x.Reference).MaximumLength(EmployeeAdvanceLimits.MaxReferenceLength).WithErrorCode("invalid_advance_reference");
        RuleFor(x => x.Notes).MaximumLength(EmployeeAdvanceLimits.MaxNotesLength).WithErrorCode("invalid_advance_notes");
        RuleFor(x => x.BranchId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithErrorCode("branch_context_required");
        RuleFor(x => x.PaymentAccountId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithErrorCode("invalid_payment_account_id");
    }
}

public class DisburseEmployeeAdvanceHandler : IRequestHandler<DisburseEmployeeAdvanceCommand, EmployeeAdvanceDetailDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public DisburseEmployeeAdvanceHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<EmployeeAdvanceDetailDto> Handle(DisburseEmployeeAdvanceCommand request, CancellationToken ct)
    {
        var deviceId = EmployeeAdvanceHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);

        var advance = await _db.Set<EmployeeAdvance>()
            .FirstOrDefaultAsync(a => a.Id == request.AdvanceId && a.TenantId == _scope.TenantId, ct)
            ?? throw new DomainException("employee_advance_not_found", $"Employee advance '{request.AdvanceId}' was not found.");

        if (request.ExpectedRowVersion.HasValue && advance.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainException("employee_advance_stale_state", "This employee advance was modified concurrently. Please reload and try again.");

        var normalizedMode = ExpensePaymentMode.ValidateOrThrow(request.PaymentMode);
        var branchId = request.BranchId ?? advance.BranchId ?? _branchContext.CurrentBranchId;
        if (branchId.HasValue)
        {
            await EmployeeAdvanceHelper.LoadTenantBranchOrThrowAsync(
                _db,
                _scope.TenantId,
                branchId.Value,
                requireActive: true,
                requireCashBalance: string.Equals(normalizedMode, ExpensePaymentMode.Cash, StringComparison.OrdinalIgnoreCase),
                ct);
        }

        var now = _clock.UtcNow;
        var disbursementDate = request.DisbursementDate ?? _clock.BusinessDate;
        if (branchId.HasValue)
        {
            await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, branchId.Value, disbursementDate, ct);
        }
        await Muhaasib.Application.Cash.CashHelper.ValidateOptionalPaymentAccountAsync(
            _db, _scope.TenantId, request.PaymentAccountId, normalizedMode, branchId, ct);

        advance.MarkDisbursed(
            ownerUserId: _scope.UserId,
            ownerDeviceId: deviceId,
            branchId: branchId,
            disbursementDate: disbursementDate,
            paymentMode: normalizedMode,
            paymentAccountId: request.PaymentAccountId,
            reference: request.Reference,
            now: now);

        var entry = EmployeeAdvanceLedgerEntry.Create(
            tenantId: _scope.TenantId,
            advanceId: advance.Id,
            employeeUserId: advance.EmployeeUserId,
            branchId: branchId,
            entryType: EmployeeAdvanceLedgerEntryType.Disbursement,
            amount: advance.PrincipalAmount,
            entryDate: disbursementDate,
            paymentMode: normalizedMode,
            paymentAccountId: request.PaymentAccountId,
            linkedExpenseId: null,
            reversedEntryId: null,
            reference: request.Reference,
            notes: request.Notes,
            recordedByUserId: _scope.UserId,
            deviceId: deviceId,
            operationId: operationId,
            createdAt: now);

        await _db.Set<EmployeeAdvanceLedgerEntry>().AddAsync(entry, ct);
        await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
            _db, _scope.TenantId, entry.PaymentAccountId, branchId,
            isInflow: false, entry.Debit, disbursementDate,
            "EmployeeAdvanceDisbursement", entry.Id.ToString(), entry.Notes ?? entry.Reference,
            _scope.UserId, deviceId, operationId, now, ct);

        await _audit.WriteAsync(
            branchId: branchId,
            action: "employee_advance.disbursed",
            entityType: "EmployeeAdvance",
            entityId: advance.Id.ToString(),
            changes: new
            {
                advance.EmployeeUserId,
                advance.AdvanceType,
                advance.PrincipalAmount,
                DisbursementEntryId = entry.Id,
                AccountingTreatment = "DR EmployeeReceivable / CR CashOrBankAccount (not an expense)",
                PaymentMode = normalizedMode,
                request.PaymentAccountId,
                DisbursementDate = disbursementDate,
                Reference = advance.DisbursementReference,
                DeviceId = deviceId,
                OperationId = operationId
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

        return await GetEmployeeAdvanceById.GetEmployeeAdvanceByIdHandler.LoadDetailAsync(_db, _scope.TenantId, advance.Id, ct);
    }
}
