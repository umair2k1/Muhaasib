using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.EmployeeAdvances.RecordEmployeeAdvanceRepayment;

public record RecordEmployeeAdvanceRepaymentCommand(
    Guid AdvanceId,
    string EntryType,
    decimal Amount,
    DateOnly? EntryDate = null,
    string? PaymentMode = null,
    Guid? BranchId = null,
    Guid? PaymentAccountId = null,
    Guid? LinkedExpenseId = null,
    string? Reference = null,
    string? Notes = null,
    uint? ExpectedRowVersion = null)
    : IRequest<EmployeeAdvanceDetailDto>, IRequiresOwner, IOnlineOnlyOperation, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "employee-advances.repay";
    public bool IdempotencyRequired => false;
}

public class RecordEmployeeAdvanceRepaymentValidator : AbstractValidator<RecordEmployeeAdvanceRepaymentCommand>
{
    public RecordEmployeeAdvanceRepaymentValidator()
    {
        RuleFor(x => x.AdvanceId).NotEmpty().WithErrorCode("employee_advance_not_found");
        RuleFor(x => x.EntryType)
            .NotEmpty().WithErrorCode("invalid_advance_ledger_entry_type")
            .Must(t => string.Equals(t?.Trim(), EmployeeAdvanceLedgerEntryType.Repayment, StringComparison.OrdinalIgnoreCase)
                || string.Equals(t?.Trim(), EmployeeAdvanceLedgerEntryType.SalaryDeduction, StringComparison.OrdinalIgnoreCase))
            .WithErrorCode("invalid_advance_ledger_entry_type")
            .WithMessage("EntryType must be Repayment or SalaryDeduction.");
        RuleFor(x => x.Amount)
            .GreaterThan(0m).WithErrorCode("invalid_advance_amount")
            .LessThanOrEqualTo(EmployeeAdvanceLimits.MaxAmount).WithErrorCode("invalid_advance_amount");
        RuleFor(x => x.PaymentMode)
            .NotEmpty()
            .When(x => string.Equals(x.EntryType?.Trim(), EmployeeAdvanceLedgerEntryType.Repayment, StringComparison.OrdinalIgnoreCase))
            .WithErrorCode("invalid_payment_mode");
        RuleFor(x => x.PaymentMode)
            .Must(m => string.IsNullOrWhiteSpace(m) || ExpensePaymentMode.IsValid(m))
            .WithErrorCode("invalid_payment_mode");
        RuleFor(x => x.LinkedExpenseId)
            .Null()
            .When(x => string.Equals(x.EntryType?.Trim(), EmployeeAdvanceLedgerEntryType.Repayment, StringComparison.OrdinalIgnoreCase))
            .WithErrorCode("invalid_employee_advance_record")
            .WithMessage("LinkedExpenseId is only valid for SalaryDeduction entries.");
        RuleFor(x => x.LinkedExpenseId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithErrorCode("invalid_employee_advance_record");
        RuleFor(x => x.BranchId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithErrorCode("branch_context_required");
        RuleFor(x => x.PaymentAccountId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithErrorCode("invalid_payment_account_id");
        RuleFor(x => x.Reference).MaximumLength(EmployeeAdvanceLimits.MaxReferenceLength).WithErrorCode("invalid_advance_reference");
        RuleFor(x => x.Notes).MaximumLength(EmployeeAdvanceLimits.MaxNotesLength).WithErrorCode("invalid_advance_notes");
    }
}

public class RecordEmployeeAdvanceRepaymentHandler : IRequestHandler<RecordEmployeeAdvanceRepaymentCommand, EmployeeAdvanceDetailDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public RecordEmployeeAdvanceRepaymentHandler(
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

    public async Task<EmployeeAdvanceDetailDto> Handle(RecordEmployeeAdvanceRepaymentCommand request, CancellationToken ct)
    {
        var deviceId = EmployeeAdvanceHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);
        var entryType = EmployeeAdvanceLedgerEntryType.Normalize(request.EntryType);
        if (entryType is not (EmployeeAdvanceLedgerEntryType.Repayment or EmployeeAdvanceLedgerEntryType.SalaryDeduction))
        {
            throw new DomainValidationException(
                "invalid_advance_ledger_entry_type",
                "EntryType must be Repayment or SalaryDeduction.");
        }

        var advance = await _db.Set<EmployeeAdvance>()
            .FirstOrDefaultAsync(a => a.Id == request.AdvanceId && a.TenantId == _scope.TenantId, ct)
            ?? throw new DomainException("employee_advance_not_found", $"Employee advance '{request.AdvanceId}' was not found.");

        if (request.ExpectedRowVersion.HasValue && advance.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainException("employee_advance_stale_state", "This employee advance was modified concurrently. Please reload and try again.");

        if (advance.Status != EmployeeAdvanceStatus.Disbursed)
        {
            throw new DomainValidationException(
                "employee_advance_not_disbursed",
                $"Repayments and salary deductions can only be recorded on Disbursed advances (current status: '{advance.Status}').");
        }

        var branchId = request.BranchId ?? advance.BranchId ?? _branchContext.CurrentBranchId;
        var requireCashBalance = entryType == EmployeeAdvanceLedgerEntryType.Repayment
            && string.Equals(request.PaymentMode?.Trim(), ExpensePaymentMode.Cash, StringComparison.OrdinalIgnoreCase);
        if (branchId.HasValue)
        {
            await EmployeeAdvanceHelper.LoadTenantBranchOrThrowAsync(
                _db, _scope.TenantId, branchId.Value, requireActive: true, requireCashBalance: requireCashBalance, ct);
        }

        if (request.LinkedExpenseId.HasValue)
        {
            if (entryType != EmployeeAdvanceLedgerEntryType.SalaryDeduction)
            {
                throw new DomainValidationException(
                    "invalid_employee_advance_record",
                    "LinkedExpenseId is only valid for SalaryDeduction entries.");
            }

            var expenseExists = await _db.Set<Expense>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(e => e.TenantId == _scope.TenantId && e.Id == request.LinkedExpenseId.Value, ct);
            if (!expenseExists)
                throw new DomainException("expense_not_found", $"Linked expense '{request.LinkedExpenseId.Value}' was not found.");
        }

        var roundedAmount = Money.Round2(request.Amount);
        var totals = await EmployeeAdvanceHelper.ComputeTotalsAsync(_db, _scope.TenantId, advance.Id, ct);
        var newOutstanding = Money.Round2(totals.Outstanding - roundedAmount);
        if (newOutstanding < 0m)
        {
            throw new DomainValidationException(
                "repayment_exceeds_outstanding",
                $"Repayment/deduction amount {roundedAmount:F2} exceeds the outstanding balance of {totals.Outstanding:F2}.");
        }

        var now = _clock.UtcNow;
        var entryDate = request.EntryDate ?? _clock.BusinessDate;
        if (branchId.HasValue)
        {
            await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, branchId.Value, entryDate, ct);
        }
        await Muhaasib.Application.Cash.CashHelper.ValidateOptionalPaymentAccountAsync(
            _db, _scope.TenantId, request.PaymentAccountId, request.PaymentMode, branchId, ct);
        if (advance.DisbursementDate.HasValue && entryDate < advance.DisbursementDate.Value)
        {
            throw new DomainValidationException(
                "repayment_date_before_disbursement",
                "Repayment or salary deduction date cannot be earlier than the disbursement date.");
        }

        var entry = EmployeeAdvanceLedgerEntry.Create(
            tenantId: _scope.TenantId,
            advanceId: advance.Id,
            employeeUserId: advance.EmployeeUserId,
            branchId: branchId,
            entryType: entryType,
            amount: roundedAmount,
            entryDate: entryDate,
            paymentMode: request.PaymentMode,
            paymentAccountId: request.PaymentAccountId,
            linkedExpenseId: request.LinkedExpenseId,
            reversedEntryId: null,
            reference: request.Reference,
            notes: request.Notes,
            recordedByUserId: _scope.UserId,
            deviceId: deviceId,
            operationId: operationId,
            createdAt: now);

        advance.ReconcileBalanceStatus(newOutstanding, now);

        await _db.Set<EmployeeAdvanceLedgerEntry>().AddAsync(entry, ct);
        if (entryType == EmployeeAdvanceLedgerEntryType.Repayment)
        {
            await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
                _db, _scope.TenantId, entry.PaymentAccountId, branchId,
                isInflow: true, entry.Credit, entryDate,
                "EmployeeAdvanceRepayment", entry.Id.ToString(), entry.Notes ?? entry.Reference,
                _scope.UserId, deviceId, operationId, now, ct);
        }

        await _audit.WriteAsync(
            branchId: branchId,
            action: entryType == EmployeeAdvanceLedgerEntryType.SalaryDeduction
                ? "employee_advance.salary_deduction_recorded"
                : "employee_advance.repayment_recorded",
            entityType: "EmployeeAdvance",
            entityId: advance.Id.ToString(),
            changes: new
            {
                advance.EmployeeUserId,
                EntryId = entry.Id,
                entry.EntryType,
                Amount = roundedAmount,
                OutstandingBefore = totals.Outstanding,
                OutstandingAfter = newOutstanding,
                StatusAfter = advance.Status,
                entry.PaymentMode,
                entry.PaymentAccountId,
                entry.LinkedExpenseId,
                AccountingTreatment = "CR EmployeeReceivable (does not create or modify Expenses)",
                entry.EntryDate,
                entry.Reference,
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
