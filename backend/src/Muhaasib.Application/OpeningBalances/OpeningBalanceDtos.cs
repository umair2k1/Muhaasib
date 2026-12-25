namespace Muhaasib.Application.OpeningBalances;

public record OpeningBalanceCategoryControlTotalInput(
    string Category,
    decimal EnteredTotal);

public record OpeningBalanceCategoryControlTotalDto(
    string Category,
    decimal EnteredTotal);

public record OpeningBalanceReadinessDto(
    int ActiveBranchCount,
    int ActiveShopCount,
    int ActiveWarehouseCount,
    int UserCount,
    int OwnerCount,
    int ApprovedDeviceCount,
    int CustomerCount,
    int SupplierCount,
    int ProductCount,
    int FinancialAccountCount);

public record OpeningBalanceSessionDto(
    Guid Id,
    DateOnly AsOfDate,
    string Status,
    IReadOnlyList<OpeningBalanceCategoryControlTotalDto> EnteredControlTotals,
    Guid? SignedOffByUserId,
    string? SignedOffByDeviceId,
    DateTimeOffset? SignedOffAt,
    string? SignOffNotes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    uint RowVersion);

public record OpeningBalanceStatusDto(
    OpeningBalanceSessionDto? Session,
    OpeningBalanceReadinessDto Readiness,
    int StagedBatchCount,
    int PostedBatchCount,
    int DiscardedBatchCount,
    bool OnboardingCompleted);

public record OpeningBalanceLineIssueDto(
    string Field,
    string Code,
    string Message,
    bool IsDuplicate);

public record OpeningBalanceStagedLineDto(
    Guid Id,
    int LineNumber,
    string? ExternalRef,
    string? EntityKey,
    decimal Amount,
    decimal? Quantity,
    decimal? UnitCost,
    bool IsValid,
    bool IsDuplicate,
    IReadOnlyList<OpeningBalanceLineIssueDto> Issues,
    string? PostedRefType,
    string? PostedRefId,
    string NormalizedDataJson);

public record OpeningBalanceBatchSummaryDto(
    Guid Id,
    string BatchNumber,
    string Category,
    string SourceFormat,
    string? FileName,
    string Status,
    DateOnly AsOfDate,
    int TotalRows,
    int ValidRows,
    int InvalidRows,
    int DuplicateRows,
    decimal TotalAmount,
    bool CanCommit,
    Guid SubmittedByUserId,
    DateTimeOffset? PostedAt,
    DateTimeOffset CreatedAt,
    bool IdempotentReplay = false);

public record OpeningBalanceBatchDetailDto(
    OpeningBalanceBatchSummaryDto Summary,
    IReadOnlyList<OpeningBalanceStagedLineDto> Lines);

public record OpeningBalanceCategoryReconciliationDto(
    string Category,
    string AccountCode,
    string AccountSide,
    decimal EnteredControlTotal,
    decimal StagedValidTotal,
    decimal PostedTotal,
    decimal Difference,
    bool Matches,
    int PostedLineCount,
    int PendingStagedBatchCount,
    int BlockingStagedBatchCount);

public record OpeningBalanceTrialBalanceLineDto(
    string AccountCode,
    string AccountName,
    string AccountSide,
    decimal Debit,
    decimal Credit);

public record OpeningBalanceTrialBalanceDto(
    IReadOnlyList<OpeningBalanceTrialBalanceLineDto> Lines,
    decimal TotalAssets,
    decimal TotalLiabilities,
    decimal NetOpeningEquity,
    decimal TotalDebits,
    decimal TotalCredits,
    decimal Difference,
    bool IsBalanced);

public record OpeningBalanceReconciliationReportDto(
    Guid? SessionId,
    DateOnly? AsOfDate,
    string Status,
    IReadOnlyList<OpeningBalanceCategoryReconciliationDto> Categories,
    OpeningBalanceTrialBalanceDto TrialBalance,
    bool HasBlockingStagedBatches,
    bool CanSignOff,
    IReadOnlyList<string> BlockingReasons);

public record OpeningBalanceJournalEntryDto(
    long Id,
    Guid SessionId,
    Guid BatchId,
    string Category,
    string AccountCode,
    string AccountName,
    string AccountSide,
    decimal Debit,
    decimal Credit,
    DateOnly EntryDate,
    string SubLedgerType,
    string SubLedgerRefId,
    Guid? EntityId,
    Guid? BranchId,
    string? Notes,
    Guid RecordedByUserId,
    string? DeviceId,
    string? OperationId,
    DateTimeOffset CreatedAt);
