using Muhaasib.Application.Sales.Checkout;

namespace Muhaasib.Application.Customers.Udhaari;

public sealed record NewCustomerUdhaariInput(
    string Name,
    string? Phone = null,
    string? Gstin = null,
    string? Address = null,
    IReadOnlyList<string>? Labels = null,
    decimal? CreditLimit = null,
    string? CreditLimitBreachMode = null);

public sealed record DuplicatePhoneMatchDto(
    Guid CustomerId,
    string Name,
    string? Phone,
    string? Address,
    decimal OutstandingBalance);

public sealed record CustomerUdhaariReversalDto(
    Guid Id,
    Guid CustomerUdhaariId,
    Guid CustomerId,
    Guid BranchId,
    string BranchName,
    decimal Amount,
    DateOnly ReversalDate,
    string Reason,
    Guid? PaymentAccountId,
    string? PaymentAccountName,
    Guid ReversedBy,
    string ReversedByName,
    DateTimeOffset ReversedAt,
    string? DeviceId,
    string? OperationId);

public sealed record CustomerUdhaariDto(
    Guid Id,
    Guid CustomerId,
    string CustomerName,
    Guid BranchId,
    string BranchName,
    string UdhaariNumber,
    string UdhaariType,
    decimal Amount,
    decimal AllocatedAmount,
    decimal OutstandingAmount,
    DateOnly EntryDate,
    DateOnly? DueDate,
    string Notes,
    string? Reference,
    string? PaymentMode,
    Guid? PaymentAccountId,
    string? PaymentAccountName,
    Guid? ApprovalRequestId,
    bool CreditLimitApprovalOverride,
    bool IsReversed,
    CustomerUdhaariReversalDto? Reversal,
    Guid CreatedBy,
    string CreatedByName,
    DateTimeOffset CreatedAt,
    string? DeviceId,
    string? OperationId);

public sealed record CreateCustomerUdhaariResult(
    string Status,
    CustomerUdhaariDto? Udhaari,
    Guid? ApprovalRequestId = null,
    string? ApprovalOperationType = null,
    CreditLimitWarningDto? CreditLimitWarning = null,
    string? Message = null);

/// <summary>
/// Persisted in <c>ApprovalRequest.MetadataJson</c> when a standalone udhaari creation
/// requires owner approval (credit-limit breach or threshold exceeded). Executed atomically
/// upon approval via <c>ApprovalDecisionHelper</c> without creating orphan customer rows.
/// </summary>
public sealed record ManualUdhaariApprovalPayload(
    Guid? ExistingCustomerId,
    string? CustomerName,
    NewCustomerUdhaariInput? NewCustomer,
    bool ConfirmDuplicatePhone,
    Guid BranchId,
    string BranchName,
    string UdhaariType,
    decimal Amount,
    DateOnly EntryDate,
    DateOnly? DueDate,
    string Notes,
    string? Reference,
    string? PaymentMode,
    Guid? PaymentAccountId,
    string? PaymentAccountName,
    bool CreditLimitBreached,
    decimal? CreditLimit,
    decimal ExistingBalance,
    decimal ProjectedBalance,
    bool ThresholdExceeded,
    decimal? EffectiveThreshold,
    string? RequesterOperationId,
    string? RequesterIdempotencyKey);
