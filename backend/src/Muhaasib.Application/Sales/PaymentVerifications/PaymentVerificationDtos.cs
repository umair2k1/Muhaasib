namespace Muhaasib.Application.Sales.PaymentVerifications;

public record PaymentVerificationDto(
    Guid Id,
    Guid BranchId,
    string? BranchName,
    Guid CustomerPaymentId,
    Guid SaleId,
    string? InvoiceNumber,
    string PaymentMode,
    decimal Amount,
    Guid ClearingAccountId,
    string? ClearingAccountCode,
    Guid? SettlementAccountId,
    string? SettlementAccountName,
    string? PaymentReference,
    string? MaskedPayerDetails,
    string Status,
    string? DeviceId,
    string? OperationId,
    Guid RecordedByUserId,
    DateTimeOffset RecordedAt,
    string? VerificationEvidence,
    decimal? VerifiedAmount,
    string? MismatchReason,
    Guid? VerifiedByUserId,
    DateTimeOffset? VerifiedAt,
    Guid? SettlementTransferId,
    Guid? ExceptionApprovalRequestId);

public record PaymentVerificationSummaryDto(
    int PendingCount,
    decimal PendingTotal,
    int MismatchCount,
    int ReversedCount,
    int VerifiedCount,
    IReadOnlyList<PaymentVerificationDto> Items);

public record VerifyPaymentVerificationBody(
    Guid SettlementAccountId,
    string Evidence,
    string? PaymentReference = null,
    DateOnly? SettlementDate = null);

public record FlagPaymentVerificationExceptionBody(
    string ExceptionStatus,
    string Reason,
    string Evidence,
    decimal? ActualSettledAmount = null);
