namespace Muhaasib.Application.Wasooli;

public static class WasooliReportLabels
{
    public const string CollectionBasisLabel = "Recorded / Declared Collections";
    public const string Disclaimer =
        "Amounts reflect recorded/declared collections only. Software cannot detect undeclared physical cash.";
}

public record WasooliPaymentHistoryItemDto(
    Guid PaymentId,
    Guid BranchId,
    string BranchName,
    decimal Amount,
    string PaymentMode,
    DateOnly PaymentDate,
    string? Reference,
    Guid? WasooliCollectionId,
    string? WasooliSource,
    DateTimeOffset CreatedAt);

public record WasooliAssignmentDto(
    Guid Id,
    Guid WorkerUserId,
    string WorkerDisplayName,
    Guid CustomerId,
    string CustomerName,
    string? CustomerPhone,
    string? CustomerAddress,
    Guid? BranchId,
    string? BranchName,
    decimal ConsolidatedOutstandingBalance,
    decimal? BranchOutstandingBalance,
    decimal? TargetAmount,
    decimal CollectedAgainstAssignment,
    decimal? RemainingTargetAmount,
    DateOnly? DueDate,
    string? Notes,
    string Status,
    Guid AssignedByUserId,
    string AssignedByDisplayName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? CancelledAt,
    Guid? CancelledByUserId,
    string? CancelReason,
    uint RowVersion,
    IReadOnlyList<WasooliPaymentHistoryItemDto> RecentPayments);

public record WasooliCollectionDto(
    Guid CollectionId,
    Guid CustomerAccountPaymentId,
    Guid? AssignmentId,
    Guid CustomerId,
    string CustomerName,
    Guid BranchId,
    string BranchName,
    Guid WorkerUserId,
    string WorkerDisplayName,
    Guid EnteredByUserId,
    string EnteredByDisplayName,
    string Source,
    decimal Amount,
    string PaymentMode,
    bool AffectsWorkerCashInHand,
    DateOnly CollectionDate,
    string? Reference,
    string? Notes,
    string? DeviceId,
    string? OperationId,
    DateTimeOffset CreatedAt,
    decimal WorkerCashInHandAfter,
    decimal CustomerConsolidatedBalanceAfter,
    Guid? DirectDepositId = null);

public record WasooliDepositDto(
    Guid Id,
    Guid WorkerUserId,
    string WorkerDisplayName,
    Guid BranchId,
    string BranchName,
    decimal DeclaredDepositAmount,
    decimal? VerifiedAmount,
    decimal? DiscrepancyAmount,
    string Source,
    string Status,
    DateOnly DepositDate,
    Guid SubmittedByUserId,
    string SubmittedByDisplayName,
    DateTimeOffset SubmittedAt,
    Guid? VerifiedByUserId,
    string? VerifiedByDisplayName,
    DateTimeOffset? VerifiedAt,
    string? Notes,
    string? VerificationNotes,
    string? DeviceId,
    string? OperationId,
    uint RowVersion,
    decimal WorkerCashInHandAfter);

public record WorkerCashLedgerEntryDto(
    long Id,
    Guid WorkerUserId,
    Guid BranchId,
    string BranchName,
    string EntryType,
    decimal Debit,
    decimal Credit,
    decimal RunningBalance,
    DateOnly EntryDate,
    Guid? CollectionId,
    Guid? DepositId,
    string RefId,
    Guid RecordedByUserId,
    string RecordedByDisplayName,
    string? DeviceId,
    string? OperationId,
    DateTimeOffset CreatedAt);

public record WorkerCashLedgerResultDto(
    Guid WorkerUserId,
    string WorkerDisplayName,
    decimal CurrentCashInHand,
    decimal PendingDepositAmount,
    decimal AvailableToDeposit,
    IReadOnlyList<WorkerCashLedgerEntryDto> Entries);

public record WasooliWorkerReportRowDto(
    Guid WorkerUserId,
    string WorkerDisplayName,
    decimal DeclaredCashCollected,
    decimal OwnerDirectCashCollected,
    decimal TotalCashCollected,
    decimal NonCashCollected,
    decimal TotalRecordedCollected,
    decimal VerifiedCashDeposited,
    decimal PendingDepositAmount,
    decimal RejectedDepositAmount,
    decimal DepositShortfallDiscrepancy,
    decimal CashInHandAsOfNow,
    decimal CashInHandDeltaInRange,
    int ActiveAssignmentCount,
    int CompletedAssignmentCount,
    decimal TotalTargetAmount,
    decimal TotalCollectedAgainstAssignments);

public record WasooliWorkerOptionDto(
    Guid Id,
    string DisplayName,
    bool IsActive);

public record WasooliWorkerReportDto(
    string CollectionBasisLabel,
    string Disclaimer,
    DateOnly? FromDate,
    DateOnly? ToDate,
    Guid? BranchId,
    decimal TotalDeclaredCashCollected,
    decimal TotalOwnerDirectCashCollected,
    decimal TotalNonCashCollected,
    decimal TotalRecordedCollected,
    decimal TotalVerifiedCashDeposited,
    decimal TotalPendingDepositAmount,
    decimal TotalRejectedDepositAmount,
    decimal TotalDepositShortfallDiscrepancy,
    decimal TotalCashInHandAsOfNow,
    IReadOnlyList<WasooliWorkerReportRowDto> Workers);
