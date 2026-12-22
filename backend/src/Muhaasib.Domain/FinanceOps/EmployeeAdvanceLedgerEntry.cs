using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.FinanceOps;

/// <summary>
/// Append-only immutable employee advance/loan receivable ledger entry (requirements §11.3, §12.4).
/// Debit increases the employee receivable balance (Disbursement, RepaymentReversal).
/// Credit decreases the employee receivable balance (Repayment, SalaryDeduction, DisbursementReversal).
/// Never updates or deletes posted rows; corrections use linked reversal entries.
/// </summary>
public class EmployeeAdvanceLedgerEntry
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid AdvanceId { get; private set; }
    public Guid EmployeeUserId { get; private set; }
    public Guid? BranchId { get; private set; }
    public string EntryType { get; private set; } = default!;
    public decimal Debit { get; private set; }
    public decimal Credit { get; private set; }
    public DateOnly EntryDate { get; private set; }
    public string? PaymentMode { get; private set; }
    public Guid? PaymentAccountId { get; private set; }
    public Guid? LinkedExpenseId { get; private set; }
    public Guid? ReversedEntryId { get; private set; }
    public string? Reference { get; private set; }
    public string? Notes { get; private set; }
    public Guid RecordedByUserId { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private EmployeeAdvanceLedgerEntry() { }

    public static EmployeeAdvanceLedgerEntry Create(
        Guid tenantId,
        Guid advanceId,
        Guid employeeUserId,
        Guid? branchId,
        string entryType,
        decimal amount,
        DateOnly entryDate,
        string? paymentMode,
        Guid? paymentAccountId,
        Guid? linkedExpenseId,
        Guid? reversedEntryId,
        string? reference,
        string? notes,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        var normalizedDeviceId = AttributionNormalizer.Normalize(deviceId);
        if (string.IsNullOrWhiteSpace(normalizedDeviceId))
            throw new DomainValidationException("device_id_required", "A non-empty device identifier is required for employee advance ledger entries.");

        var normalizedType = EmployeeAdvanceLedgerEntryType.ValidateOrThrow(entryType);
        var roundedAmount = Money.Round2(amount);
        if (roundedAmount <= 0m || roundedAmount > EmployeeAdvanceLimits.MaxAmount)
            throw new DomainValidationException("invalid_advance_amount", $"Ledger entry amount must be greater than zero and at most {EmployeeAdvanceLimits.MaxAmount:F2}.");

        var (debit, credit) = normalizedType switch
        {
            EmployeeAdvanceLedgerEntryType.Disbursement or EmployeeAdvanceLedgerEntryType.RepaymentReversal => (roundedAmount, 0m),
            _ => (0m, roundedAmount)
        };

        return BuildValidated(
            id: Guid.NewGuid(),
            tenantId: tenantId,
            advanceId: advanceId,
            employeeUserId: employeeUserId,
            branchId: branchId,
            entryType: normalizedType,
            debit: debit,
            credit: credit,
            entryDate: entryDate,
            paymentMode: paymentMode,
            paymentAccountId: paymentAccountId,
            linkedExpenseId: linkedExpenseId,
            reversedEntryId: reversedEntryId,
            reference: reference,
            notes: notes,
            recordedByUserId: recordedByUserId,
            deviceId: normalizedDeviceId,
            operationId: AttributionNormalizer.Normalize(operationId),
            createdAt: createdAt);
    }

    public static EmployeeAdvanceLedgerEntry Rehydrate(
        Guid id,
        Guid tenantId,
        Guid advanceId,
        Guid employeeUserId,
        Guid? branchId,
        string entryType,
        decimal debit,
        decimal credit,
        DateOnly entryDate,
        string? paymentMode,
        Guid? paymentAccountId,
        Guid? linkedExpenseId,
        Guid? reversedEntryId,
        string? reference,
        string? notes,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        if (id == Guid.Empty)
            throw new DomainValidationException("invalid_employee_advance_record", "Ledger entry ID cannot be empty.");

        var normalizedType = EmployeeAdvanceLedgerEntryType.ValidateOrThrow(entryType);

        return BuildValidated(
            id: id,
            tenantId: tenantId,
            advanceId: advanceId,
            employeeUserId: employeeUserId,
            branchId: branchId,
            entryType: normalizedType,
            debit: Money.Round2(debit),
            credit: Money.Round2(credit),
            entryDate: entryDate,
            paymentMode: paymentMode,
            paymentAccountId: paymentAccountId,
            linkedExpenseId: linkedExpenseId,
            reversedEntryId: reversedEntryId,
            reference: reference,
            notes: notes,
            recordedByUserId: recordedByUserId,
            deviceId: AttributionNormalizer.Normalize(deviceId),
            operationId: AttributionNormalizer.Normalize(operationId),
            createdAt: createdAt);
    }

    private static EmployeeAdvanceLedgerEntry BuildValidated(
        Guid id,
        Guid tenantId,
        Guid advanceId,
        Guid employeeUserId,
        Guid? branchId,
        string entryType,
        decimal debit,
        decimal credit,
        DateOnly entryDate,
        string? paymentMode,
        Guid? paymentAccountId,
        Guid? linkedExpenseId,
        Guid? reversedEntryId,
        string? reference,
        string? notes,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        if (tenantId == Guid.Empty || advanceId == Guid.Empty || employeeUserId == Guid.Empty || recordedByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_employee_advance_record", "Required ledger entry identifiers cannot be empty.");
        if (branchId == Guid.Empty || paymentAccountId == Guid.Empty || linkedExpenseId == Guid.Empty || reversedEntryId == Guid.Empty)
            throw new DomainValidationException("invalid_employee_advance_record", "Optional ledger entry identifiers cannot be empty.");
        if (entryDate == default)
            throw new DomainValidationException("advance_entry_date_required", "Ledger entry date is required.");

        if (debit < 0m || credit < 0m || debit > EmployeeAdvanceLimits.MaxAmount || credit > EmployeeAdvanceLimits.MaxAmount)
            throw new DomainValidationException("invalid_employee_advance_record", $"Ledger entry debit and credit must be between 0 and {EmployeeAdvanceLimits.MaxAmount:F2}.");
        var isDebitType = entryType is EmployeeAdvanceLedgerEntryType.Disbursement
            or EmployeeAdvanceLedgerEntryType.RepaymentReversal;
        if (isDebitType && (debit <= 0m || credit != 0m))
            throw new DomainValidationException("invalid_employee_advance_record", $"'{entryType}' entries must have positive debit and zero credit.");
        if (!isDebitType && (credit <= 0m || debit != 0m))
            throw new DomainValidationException("invalid_employee_advance_record", $"'{entryType}' entries must have positive credit and zero debit.");

        var isReversal = entryType is EmployeeAdvanceLedgerEntryType.DisbursementReversal
            or EmployeeAdvanceLedgerEntryType.RepaymentReversal;
        if (isReversal && !reversedEntryId.HasValue)
            throw new DomainValidationException("invalid_employee_advance_record", $"'{entryType}' entries must reference the original entry being reversed.");
        if (!isReversal && reversedEntryId.HasValue)
            throw new DomainValidationException("invalid_employee_advance_record", $"Only reversal entries may reference ReversedEntryId.");
        if (reversedEntryId == id)
            throw new DomainValidationException("invalid_employee_advance_record", "A ledger entry cannot reverse itself.");

        if (linkedExpenseId.HasValue && entryType != EmployeeAdvanceLedgerEntryType.SalaryDeduction)
            throw new DomainValidationException("invalid_employee_advance_record", "LinkedExpenseId is only valid for SalaryDeduction entries.");

        string? normalizedPaymentMode = null;
        if (!string.IsNullOrWhiteSpace(paymentMode))
        {
            normalizedPaymentMode = ExpensePaymentMode.ValidateOrThrow(paymentMode);
        }

        if (entryType is EmployeeAdvanceLedgerEntryType.Disbursement or EmployeeAdvanceLedgerEntryType.Repayment
            && normalizedPaymentMode is null)
        {
            throw new DomainValidationException("invalid_payment_mode", $"Payment mode is required for '{entryType}' entries.");
        }

        return new EmployeeAdvanceLedgerEntry
        {
            Id = id,
            TenantId = tenantId,
            AdvanceId = advanceId,
            EmployeeUserId = employeeUserId,
            BranchId = branchId,
            EntryType = entryType,
            Debit = debit,
            Credit = credit,
            EntryDate = entryDate,
            PaymentMode = normalizedPaymentMode,
            PaymentAccountId = paymentAccountId,
            LinkedExpenseId = linkedExpenseId,
            ReversedEntryId = reversedEntryId,
            Reference = EmployeeAdvance.NormalizeOptionalText(reference, EmployeeAdvanceLimits.MaxReferenceLength, "invalid_advance_reference", "Reference"),
            Notes = EmployeeAdvance.NormalizeOptionalText(notes, EmployeeAdvanceLimits.MaxNotesLength, "invalid_advance_notes", "Notes"),
            RecordedByUserId = recordedByUserId,
            DeviceId = deviceId,
            OperationId = operationId,
            CreatedAt = createdAt
        };
    }
}
