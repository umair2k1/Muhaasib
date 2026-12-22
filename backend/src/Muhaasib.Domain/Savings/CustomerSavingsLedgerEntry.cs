using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Savings;

/// <summary>
/// Append-only immutable customer savings scheme ledger entry (req §8, invariants 5–7).
/// Credit increases savings liability; Debit decreases savings liability.
/// Balance = SUM(Credit) - SUM(Debit).
/// </summary>
public class CustomerSavingsLedgerEntry
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid SavingsAccountId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid? BranchId { get; private set; }
    public string EntryType { get; private set; } = default!;
    public decimal Debit { get; private set; }
    public decimal Credit { get; private set; }
    public DateOnly EntryDate { get; private set; }
    public string? PaymentMode { get; private set; }
    public Guid? PaymentAccountId { get; private set; }
    public string? Reference { get; private set; }
    public string? Notes { get; private set; }
    public Guid? SaleId { get; private set; }
    public Guid? CounterpartyCustomerId { get; private set; }
    public Guid? TransferGroupId { get; private set; }
    public Guid? ReversedEntryId { get; private set; }
    public Guid? ApprovalRequestId { get; private set; }
    public Guid? ApprovedByUserId { get; private set; }
    public string? ApprovedByDeviceId { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }
    public Guid RecordedByUserId { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private CustomerSavingsLedgerEntry() { }

    public static CustomerSavingsLedgerEntry CreateDeposit(
        Guid tenantId,
        Guid savingsAccountId,
        Guid customerId,
        Guid branchId,
        decimal amount,
        DateOnly entryDate,
        string paymentMode,
        Guid? paymentAccountId,
        string? reference,
        string? notes,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID is required for a savings deposit.");
        var normalizedMode = SavingsPaymentMode.Normalize(paymentMode);

        return Build(
            Guid.NewGuid(), tenantId, savingsAccountId, customerId, branchId,
            SavingsLedgerEntryType.Deposit, 0m, RequirePositiveAmount(amount), entryDate,
            normalizedMode, paymentAccountId, reference, notes,
            saleId: null, counterpartyCustomerId: null, transferGroupId: null, reversedEntryId: null,
            approvalRequestId: null, approvedByUserId: null, approvedByDeviceId: null, approvedAt: null,
            recordedByUserId, deviceId, operationId, createdAt);
    }

    public static CustomerSavingsLedgerEntry CreateOpeningBalance(
        Guid tenantId,
        Guid savingsAccountId,
        Guid customerId,
        decimal amount,
        DateOnly entryDate,
        string? reference,
        string? notes,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        return Build(
            Guid.NewGuid(), tenantId, savingsAccountId, customerId, branchId: null,
            SavingsLedgerEntryType.OpeningBalance, 0m, RequirePositiveAmount(amount), entryDate,
            paymentMode: null, paymentAccountId: null, reference, notes,
            saleId: null, counterpartyCustomerId: null, transferGroupId: null, reversedEntryId: null,
            approvalRequestId: null, approvedByUserId: null, approvedByDeviceId: null, approvedAt: null,
            recordedByUserId, deviceId, operationId, createdAt);
    }

    public static CustomerSavingsLedgerEntry CreateBonus(
        Guid tenantId,
        Guid savingsAccountId,
        Guid customerId,
        Guid? branchId,
        decimal amount,
        DateOnly entryDate,
        string? reference,
        string? notes,
        Guid ownerUserId,
        string ownerDeviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        if (ownerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_owner_user_id", "Owner user ID is required for a savings bonus.");
        if (string.IsNullOrWhiteSpace(ownerDeviceId))
            throw new DomainValidationException("device_id_required", "A non-empty device ID is required for a savings bonus.");

        return Build(
            Guid.NewGuid(), tenantId, savingsAccountId, customerId, branchId,
            SavingsLedgerEntryType.Bonus, 0m, RequirePositiveAmount(amount), entryDate,
            paymentMode: null, paymentAccountId: null, reference, notes,
            saleId: null, counterpartyCustomerId: null, transferGroupId: null, reversedEntryId: null,
            approvalRequestId: null, approvedByUserId: ownerUserId, approvedByDeviceId: ownerDeviceId, approvedAt: createdAt,
            recordedByUserId: ownerUserId, deviceId: ownerDeviceId, operationId, createdAt);
    }

    public static CustomerSavingsLedgerEntry CreateRedemption(
        Guid tenantId,
        Guid savingsAccountId,
        Guid customerId,
        Guid branchId,
        Guid saleId,
        decimal amount,
        DateOnly entryDate,
        string? reference,
        string? notes,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID is required for savings redemption.");
        if (saleId == Guid.Empty)
            throw new DomainValidationException("invalid_sale_id", "Sale ID is required for savings redemption.");

        return Build(
            Guid.NewGuid(), tenantId, savingsAccountId, customerId, branchId,
            SavingsLedgerEntryType.Redemption, RequirePositiveAmount(amount), 0m, entryDate,
            paymentMode: null, paymentAccountId: null, reference, notes,
            saleId: saleId, counterpartyCustomerId: null, transferGroupId: null, reversedEntryId: null,
            approvalRequestId: null, approvedByUserId: null, approvedByDeviceId: null, approvedAt: null,
            recordedByUserId, deviceId, operationId, createdAt);
    }

    public static CustomerSavingsLedgerEntry CreateRedemptionReversal(
        Guid tenantId,
        Guid savingsAccountId,
        Guid customerId,
        Guid branchId,
        Guid saleId,
        Guid reversedEntryId,
        decimal amount,
        DateOnly entryDate,
        string? reference,
        string? notes,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID is required for savings redemption reversal.");
        if (saleId == Guid.Empty)
            throw new DomainValidationException("invalid_sale_id", "Sale ID is required for savings redemption reversal.");
        if (reversedEntryId == Guid.Empty)
            throw new DomainValidationException("invalid_reversed_entry_id", "Reversed entry ID is required.");

        return Build(
            Guid.NewGuid(), tenantId, savingsAccountId, customerId, branchId,
            SavingsLedgerEntryType.RedemptionReversal, 0m, RequirePositiveAmount(amount), entryDate,
            paymentMode: null, paymentAccountId: null, reference, notes,
            saleId: saleId, counterpartyCustomerId: null, transferGroupId: null, reversedEntryId: reversedEntryId,
            approvalRequestId: null, approvedByUserId: null, approvedByDeviceId: null, approvedAt: null,
            recordedByUserId, deviceId, operationId, createdAt);
    }

    public static CustomerSavingsLedgerEntry CreateWithdrawal(
        Guid tenantId,
        Guid savingsAccountId,
        Guid customerId,
        Guid branchId,
        decimal amount,
        DateOnly entryDate,
        string paymentMode,
        Guid? paymentAccountId,
        string? reference,
        string? notes,
        Guid? approvalRequestId,
        Guid approvedByUserId,
        string approvedByDeviceId,
        DateTimeOffset approvedAt,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID is required for savings withdrawal.");
        var normalizedMode = SavingsPaymentMode.Normalize(paymentMode);

        return Build(
            Guid.NewGuid(), tenantId, savingsAccountId, customerId, branchId,
            SavingsLedgerEntryType.Withdrawal, RequirePositiveAmount(amount), 0m, entryDate,
            normalizedMode, paymentAccountId, reference, notes,
            saleId: null, counterpartyCustomerId: null, transferGroupId: null, reversedEntryId: null,
            approvalRequestId, approvedByUserId, approvedByDeviceId, approvedAt,
            recordedByUserId, deviceId, operationId, createdAt);
    }

    public static (CustomerSavingsLedgerEntry Out, CustomerSavingsLedgerEntry In) CreateTransferPair(
        Guid tenantId,
        Guid fromAccountId,
        Guid fromCustomerId,
        Guid toAccountId,
        Guid toCustomerId,
        Guid? branchId,
        decimal amount,
        DateOnly entryDate,
        string? reference,
        string? notes,
        Guid? approvalRequestId,
        Guid approvedByUserId,
        string approvedByDeviceId,
        DateTimeOffset approvedAt,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        if (fromCustomerId == toCustomerId || fromAccountId == toAccountId)
            throw new DomainValidationException("savings_transfer_same_customer", "Source and destination customers must be different.");

        var validatedAmount = RequirePositiveAmount(amount);
        var groupId = Guid.NewGuid();

        var outEntry = Build(
            Guid.NewGuid(), tenantId, fromAccountId, fromCustomerId, branchId,
            SavingsLedgerEntryType.TransferOut, validatedAmount, 0m, entryDate,
            paymentMode: null, paymentAccountId: null, reference, notes,
            saleId: null, counterpartyCustomerId: toCustomerId, transferGroupId: groupId, reversedEntryId: null,
            approvalRequestId, approvedByUserId, approvedByDeviceId, approvedAt,
            recordedByUserId, deviceId, operationId, createdAt);

        var inEntry = Build(
            Guid.NewGuid(), tenantId, toAccountId, toCustomerId, branchId,
            SavingsLedgerEntryType.TransferIn, 0m, validatedAmount, entryDate,
            paymentMode: null, paymentAccountId: null, reference, notes,
            saleId: null, counterpartyCustomerId: fromCustomerId, transferGroupId: groupId, reversedEntryId: null,
            approvalRequestId: null, approvedByUserId, approvedByDeviceId, approvedAt,
            recordedByUserId, deviceId, operationId, createdAt);

        return (outEntry, inEntry);
    }

    public static CustomerSavingsLedgerEntry CreateUdhaarSettlement(
        Guid tenantId,
        Guid savingsAccountId,
        Guid customerId,
        Guid? branchId,
        decimal amount,
        DateOnly entryDate,
        string? reference,
        string? notes,
        Guid? approvalRequestId,
        Guid approvedByUserId,
        string approvedByDeviceId,
        DateTimeOffset approvedAt,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        return Build(
            Guid.NewGuid(), tenantId, savingsAccountId, customerId, branchId,
            SavingsLedgerEntryType.UdhaarSettlement, RequirePositiveAmount(amount), 0m, entryDate,
            paymentMode: null, paymentAccountId: null, reference, notes,
            saleId: null, counterpartyCustomerId: null, transferGroupId: null, reversedEntryId: null,
            approvalRequestId, approvedByUserId, approvedByDeviceId, approvedAt,
            recordedByUserId, deviceId, operationId, createdAt);
    }

    public static CustomerSavingsLedgerEntry Rehydrate(
        Guid id,
        Guid tenantId,
        Guid savingsAccountId,
        Guid customerId,
        Guid? branchId,
        string entryType,
        decimal debit,
        decimal credit,
        DateOnly entryDate,
        string? paymentMode,
        Guid? paymentAccountId,
        string? reference,
        string? notes,
        Guid? saleId,
        Guid? counterpartyCustomerId,
        Guid? transferGroupId,
        Guid? reversedEntryId,
        Guid? approvalRequestId,
        Guid? approvedByUserId,
        string? approvedByDeviceId,
        DateTimeOffset? approvedAt,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        return Build(
            id, tenantId, savingsAccountId, customerId, branchId,
            entryType, debit, credit, entryDate,
            paymentMode, paymentAccountId, reference, notes,
            saleId, counterpartyCustomerId, transferGroupId, reversedEntryId,
            approvalRequestId, approvedByUserId, approvedByDeviceId, approvedAt,
            recordedByUserId, deviceId, operationId, createdAt);
    }

    private static CustomerSavingsLedgerEntry Build(
        Guid id,
        Guid tenantId,
        Guid savingsAccountId,
        Guid customerId,
        Guid? branchId,
        string entryType,
        decimal debit,
        decimal credit,
        DateOnly entryDate,
        string? paymentMode,
        Guid? paymentAccountId,
        string? reference,
        string? notes,
        Guid? saleId,
        Guid? counterpartyCustomerId,
        Guid? transferGroupId,
        Guid? reversedEntryId,
        Guid? approvalRequestId,
        Guid? approvedByUserId,
        string? approvedByDeviceId,
        DateTimeOffset? approvedAt,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (savingsAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_savings_account_id", "Savings account ID is required.");
        if (customerId == Guid.Empty)
            throw new DomainValidationException("invalid_customer_id", "Customer ID is required.");
        if (recordedByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Recorder user ID is required.");
        if (!SavingsLedgerEntryType.TryNormalize(entryType, out var canonicalType))
            throw new DomainValidationException("invalid_savings_entry_type", $"Invalid savings ledger entry type '{entryType}'.");

        var roundedDebit = Money.Round2(debit);
        var roundedCredit = Money.Round2(credit);
        if (roundedDebit < 0m || roundedCredit < 0m || (roundedDebit > 0m && roundedCredit > 0m) || (roundedDebit == 0m && roundedCredit == 0m))
            throw new DomainValidationException("invalid_savings_amount", "Exactly one of Debit or Credit must be positive.");

        if (SavingsLedgerEntryType.CreditTypes.Contains(canonicalType) && roundedCredit <= 0m)
            throw new DomainValidationException("invalid_savings_entry_direction", $"Savings entry type '{canonicalType}' must be a credit.");
        if (SavingsLedgerEntryType.DebitTypes.Contains(canonicalType) && roundedDebit <= 0m)
            throw new DomainValidationException("invalid_savings_entry_direction", $"Savings entry type '{canonicalType}' must be a debit.");

        if (SavingsLedgerEntryType.OwnerApprovalRequiredTypes.Contains(canonicalType))
        {
            if (!approvedByUserId.HasValue || approvedByUserId.Value == Guid.Empty || !approvedAt.HasValue || string.IsNullOrWhiteSpace(approvedByDeviceId))
                throw new DomainValidationException("savings_owner_approval_required", $"Savings entry type '{canonicalType}' requires owner approval metadata.");
        }

        if (canonicalType is SavingsLedgerEntryType.Deposit or SavingsLedgerEntryType.Withdrawal)
        {
            paymentMode = SavingsPaymentMode.Normalize(paymentMode);
        }
        else if (canonicalType is SavingsLedgerEntryType.UdhaarSettlement or SavingsLedgerEntryType.OpeningBalance && paymentMode is not null)
        {
            throw new DomainValidationException(
                "invalid_savings_payment_mode",
                $"{canonicalType} must not specify a cash payment mode.");
        }

        if (canonicalType is SavingsLedgerEntryType.Redemption or SavingsLedgerEntryType.RedemptionReversal && (!saleId.HasValue || saleId.Value == Guid.Empty))
            throw new DomainValidationException("invalid_sale_id", $"Savings entry type '{canonicalType}' must be linked to a Sale.");
        if (canonicalType == SavingsLedgerEntryType.RedemptionReversal && (!reversedEntryId.HasValue || reversedEntryId.Value == Guid.Empty))
            throw new DomainValidationException("invalid_reversed_entry_id", "RedemptionReversal must reference the original Redemption entry.");
        if (canonicalType != SavingsLedgerEntryType.RedemptionReversal && reversedEntryId.HasValue)
            throw new DomainValidationException("invalid_reversed_entry_id", "Only RedemptionReversal may reference a reversed entry.");

        if (canonicalType is SavingsLedgerEntryType.TransferOut or SavingsLedgerEntryType.TransferIn)
        {
            if (!counterpartyCustomerId.HasValue || counterpartyCustomerId.Value == Guid.Empty || counterpartyCustomerId.Value == customerId)
                throw new DomainValidationException("invalid_savings_transfer", "Savings transfer must specify a distinct counterparty customer.");
            if (!transferGroupId.HasValue || transferGroupId.Value == Guid.Empty)
                throw new DomainValidationException("invalid_savings_transfer", "Savings transfer must specify a transfer group ID.");
        }

        return new CustomerSavingsLedgerEntry
        {
            Id = id == Guid.Empty ? Guid.NewGuid() : id,
            TenantId = tenantId,
            SavingsAccountId = savingsAccountId,
            CustomerId = customerId,
            BranchId = branchId,
            EntryType = canonicalType,
            Debit = roundedDebit,
            Credit = roundedCredit,
            EntryDate = entryDate,
            PaymentMode = paymentMode,
            PaymentAccountId = paymentAccountId,
            Reference = CustomerSavingsAccount.NormalizeOptional(reference, SavingsLimits.MaxReferenceLength, "invalid_savings_reference", "Reference"),
            Notes = CustomerSavingsAccount.NormalizeOptional(notes, SavingsLimits.MaxNotesLength, "invalid_savings_notes", "Notes"),
            SaleId = saleId,
            CounterpartyCustomerId = counterpartyCustomerId,
            TransferGroupId = transferGroupId,
            ReversedEntryId = reversedEntryId,
            ApprovalRequestId = approvalRequestId,
            ApprovedByUserId = approvedByUserId,
            ApprovedByDeviceId = CustomerSavingsAccount.NormalizeOptional(approvedByDeviceId, SavingsLimits.MaxDeviceIdLength, "invalid_device_id", "Approver device ID"),
            ApprovedAt = approvedAt,
            RecordedByUserId = recordedByUserId,
            DeviceId = CustomerSavingsAccount.NormalizeOptional(deviceId, SavingsLimits.MaxDeviceIdLength, "invalid_device_id", "Device ID"),
            OperationId = CustomerSavingsAccount.NormalizeOptional(operationId, SavingsLimits.MaxOperationIdLength, "invalid_operation_id", "Operation ID"),
            CreatedAt = createdAt
        };
    }

    private static decimal RequirePositiveAmount(decimal amount)
    {
        var rounded = Money.Round2(amount);
        if (rounded <= 0m)
            throw new DomainValidationException("invalid_savings_amount", "Savings transaction amount must be greater than zero.");
        if (amount != rounded)
            throw new DomainValidationException("invalid_savings_amount", "Savings transaction amount cannot have more than 2 decimal places.");
        return rounded;
    }
}
