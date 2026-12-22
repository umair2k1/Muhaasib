using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.EmployeeAdvances.ReverseEmployeeAdvanceLedgerEntry;

public record ReverseEmployeeAdvanceLedgerEntryCommand(
    Guid AdvanceId,
    Guid EntryId,
    string Reason,
    DateOnly? ReversalDate = null,
    uint? ExpectedRowVersion = null)
    : IRequest<EmployeeAdvanceDetailDto>, IRequiresOwner, IOnlineOnlyOperation, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "employee-advances.reverse-entry";
    public bool IdempotencyRequired => false;
}

public class ReverseEmployeeAdvanceLedgerEntryValidator : AbstractValidator<ReverseEmployeeAdvanceLedgerEntryCommand>
{
    public ReverseEmployeeAdvanceLedgerEntryValidator()
    {
        RuleFor(x => x.AdvanceId).NotEmpty().WithErrorCode("employee_advance_not_found");
        RuleFor(x => x.EntryId).NotEmpty().WithErrorCode("employee_advance_entry_not_found");
        RuleFor(x => x.Reason)
            .NotEmpty().WithErrorCode("reversal_reason_required")
            .MaximumLength(EmployeeAdvanceLimits.MaxReasonLength).WithErrorCode("invalid_reversal_reason");
    }
}

public class ReverseEmployeeAdvanceLedgerEntryHandler : IRequestHandler<ReverseEmployeeAdvanceLedgerEntryCommand, EmployeeAdvanceDetailDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public ReverseEmployeeAdvanceLedgerEntryHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<EmployeeAdvanceDetailDto> Handle(ReverseEmployeeAdvanceLedgerEntryCommand request, CancellationToken ct)
    {
        var deviceId = EmployeeAdvanceHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);
        var reason = EmployeeAdvance.NormalizeRequiredText(
            request.Reason,
            EmployeeAdvanceLimits.MaxReasonLength,
            "reversal_reason_required",
            "invalid_reversal_reason",
            "Reversal reason");

        var advance = await _db.Set<EmployeeAdvance>()
            .FirstOrDefaultAsync(a => a.Id == request.AdvanceId && a.TenantId == _scope.TenantId, ct)
            ?? throw new DomainException("employee_advance_not_found", $"Employee advance '{request.AdvanceId}' was not found.");

        if (request.ExpectedRowVersion.HasValue && advance.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainException("employee_advance_stale_state", "This employee advance was modified concurrently. Please reload and try again.");

        var entries = await _db.Set<EmployeeAdvanceLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && e.AdvanceId == advance.Id)
            .ToListAsync(ct);

        var original = entries.FirstOrDefault(e => e.Id == request.EntryId)
            ?? throw new DomainException("employee_advance_entry_not_found", $"Ledger entry '{request.EntryId}' was not found on advance '{request.AdvanceId}'.");

        if (original.EntryType is EmployeeAdvanceLedgerEntryType.DisbursementReversal or EmployeeAdvanceLedgerEntryType.RepaymentReversal)
        {
            throw new DomainValidationException(
                "cannot_reverse_reversal_entry",
                "A reversal entry cannot be reversed.");
        }

        if (entries.Any(e => e.ReversedEntryId == original.Id))
        {
            throw new DomainException(
                "entry_already_reversed",
                $"Ledger entry '{original.Id}' has already been reversed.");
        }

        var totals = EmployeeAdvanceHelper.ComputeTotalsFromEntries(
            entries.Select(e => (e.Id, e.EntryType, e.Debit, e.Credit, e.ReversedEntryId)));

        var now = _clock.UtcNow;
        var reversalDate = request.ReversalDate ?? _clock.BusinessDate;
        if (original.BranchId.HasValue)
        {
            await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, original.BranchId.Value, reversalDate, ct);
        }
        if (reversalDate < original.EntryDate)
        {
            throw new DomainValidationException(
                "reversal_date_before_entry",
                "Reversal date cannot be earlier than the original ledger entry date.");
        }

        EmployeeAdvanceLedgerEntry reversal;
        decimal outstandingAfter;

        if (original.EntryType == EmployeeAdvanceLedgerEntryType.Disbursement)
        {
            if (totals.NetCashRepaid > 0m || totals.NetSalaryDeducted > 0m)
            {
                throw new DomainValidationException(
                    "advance_has_repayments_reverse_first",
                    "Cannot reverse a disbursement while net repayments or salary deductions exist. Reverse those entries first.");
            }

            reversal = EmployeeAdvanceLedgerEntry.Create(
                tenantId: _scope.TenantId,
                advanceId: advance.Id,
                employeeUserId: advance.EmployeeUserId,
                branchId: original.BranchId,
                entryType: EmployeeAdvanceLedgerEntryType.DisbursementReversal,
                amount: original.Debit,
                entryDate: reversalDate,
                paymentMode: original.PaymentMode,
                paymentAccountId: original.PaymentAccountId,
                linkedExpenseId: null,
                reversedEntryId: original.Id,
                reference: original.Reference,
                notes: reason,
                recordedByUserId: _scope.UserId,
                deviceId: deviceId,
                operationId: operationId,
                createdAt: now);

            advance.MarkDisbursementReversed(_scope.UserId, deviceId, reason, now);
            outstandingAfter = Money.Round2(totals.Outstanding - original.Debit);
        }
        else
        {
            reversal = EmployeeAdvanceLedgerEntry.Create(
                tenantId: _scope.TenantId,
                advanceId: advance.Id,
                employeeUserId: advance.EmployeeUserId,
                branchId: original.BranchId,
                entryType: EmployeeAdvanceLedgerEntryType.RepaymentReversal,
                amount: original.Credit,
                entryDate: reversalDate,
                paymentMode: original.PaymentMode,
                paymentAccountId: original.PaymentAccountId,
                linkedExpenseId: null,
                reversedEntryId: original.Id,
                reference: original.Reference,
                notes: reason,
                recordedByUserId: _scope.UserId,
                deviceId: deviceId,
                operationId: operationId,
                createdAt: now);

            outstandingAfter = Money.Round2(totals.Outstanding + original.Credit);
            advance.ReconcileBalanceStatus(outstandingAfter, now);
        }

        await _db.Set<EmployeeAdvanceLedgerEntry>().AddAsync(reversal, ct);
        if (reversal.EntryType == EmployeeAdvanceLedgerEntryType.DisbursementReversal)
        {
            await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
                _db, _scope.TenantId, reversal.PaymentAccountId, reversal.BranchId,
                isInflow: true, reversal.Credit, reversalDate,
                "EmployeeAdvanceDisbursementReversal", reversal.Id.ToString(), reason,
                _scope.UserId, deviceId, operationId, now, ct);
        }
        else if (reversal.EntryType == EmployeeAdvanceLedgerEntryType.RepaymentReversal && original.EntryType == EmployeeAdvanceLedgerEntryType.Repayment)
        {
            await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
                _db, _scope.TenantId, reversal.PaymentAccountId, reversal.BranchId,
                isInflow: false, reversal.Debit, reversalDate,
                "EmployeeAdvanceRepaymentReversal", reversal.Id.ToString(), reason,
                _scope.UserId, deviceId, operationId, now, ct);
        }

        await _audit.WriteAsync(
            branchId: original.BranchId,
            action: "employee_advance.ledger_entry_reversed",
            entityType: "EmployeeAdvance",
            entityId: advance.Id.ToString(),
            changes: new
            {
                advance.EmployeeUserId,
                OriginalEntryId = original.Id,
                OriginalEntryType = original.EntryType,
                ReversalEntryId = reversal.Id,
                ReversalEntryType = reversal.EntryType,
                Amount = original.EntryType == EmployeeAdvanceLedgerEntryType.Disbursement ? original.Debit : original.Credit,
                OutstandingBefore = totals.Outstanding,
                OutstandingAfter = outstandingAfter,
                StatusAfter = advance.Status,
                Reason = reason,
                DeviceId = deviceId,
                OperationId = operationId
            },
            ct: ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (EmployeeAdvanceHelper.IsUniqueViolationFor(ex, "ux_employee_advance_ledger_reversed_entry_id"))
        {
            throw new DomainException("entry_already_reversed", $"Ledger entry '{original.Id}' has already been reversed.");
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainException("employee_advance_stale_state", "This employee advance was modified concurrently. Please reload and try again.");
        }

        return await GetEmployeeAdvanceById.GetEmployeeAdvanceByIdHandler.LoadDetailAsync(_db, _scope.TenantId, advance.Id, ct);
    }
}
