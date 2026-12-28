namespace Muhaasib.Application.Savings;

public record SavingsSchemePolicyDto(
    decimal BenefitDiscountPercent,
    bool AllowDiscountStacking);

public record SavingsBalanceBreakdownDto(
    decimal Deposits,
    decimal Bonuses,
    decimal TransfersIn,
    decimal RedemptionReversals,
    decimal Redemptions,
    decimal Withdrawals,
    decimal TransfersOut,
    decimal UdhaarSettlements,
    decimal Balance,
    bool IsReconciled,
    decimal OpeningBalances = 0m);

public record CustomerSavingsAccountDto(
    Guid Id,
    Guid CustomerId,
    string CustomerName,
    string? CustomerPhone,
    string Status,
    decimal Balance,
    decimal UdhaarBalance,
    DateTimeOffset EnrolledAt,
    DateTimeOffset? ClosedAt,
    DateTimeOffset UpdatedAt,
    uint RowVersion);

public record CustomerSavingsSummaryDto(
    Guid AccountId,
    Guid CustomerId,
    string CustomerName,
    string Status,
    SavingsBalanceBreakdownDto Reconciliation,
    decimal UdhaarBalance,
    int GiftCount,
    decimal TotalGiftValue,
    DateTimeOffset EnrolledAt,
    DateTimeOffset? ClosedAt,
    SavingsSchemePolicyDto Policy);

public record CustomerSavingsLedgerEntryDto(
    Guid Id,
    Guid SavingsAccountId,
    Guid CustomerId,
    Guid? BranchId,
    string? BranchName,
    string EntryType,
    decimal Debit,
    decimal Credit,
    decimal RunningBalance,
    DateOnly EntryDate,
    string? PaymentMode,
    Guid? PaymentAccountId,
    string? Reference,
    string? Notes,
    Guid? SaleId,
    Guid? CounterpartyCustomerId,
    string? CounterpartyCustomerName,
    Guid? TransferGroupId,
    Guid? ReversedEntryId,
    Guid? ApprovalRequestId,
    Guid? ApprovedByUserId,
    string? ApprovedByUserName,
    DateTimeOffset? ApprovedAt,
    Guid RecordedByUserId,
    string RecordedByUserName,
    string? DeviceId,
    string? OperationId,
    DateTimeOffset CreatedAt);

public record SavingsGiftDto(
    Guid Id,
    Guid SavingsAccountId,
    Guid CustomerId,
    string CustomerName,
    Guid BranchId,
    string BranchName,
    string GiftType,
    Guid? SaleId,
    string? OccasionName,
    Guid? ProductId,
    Guid? ProductVariantId,
    string ItemDescription,
    decimal Quantity,
    decimal EstimatedValue,
    bool StockDeducted,
    string? Notes,
    DateOnly GivenDate,
    Guid RecordedByUserId,
    string RecordedByUserName,
    DateTimeOffset CreatedAt);

public record SavingsTransactionResult(
    CustomerSavingsAccountDto Account,
    IReadOnlyList<CustomerSavingsLedgerEntryDto> Entries);

public record SavingsTransferResult(
    Guid TransferGroupId,
    CustomerSavingsAccountDto FromAccount,
    CustomerSavingsAccountDto ToAccount,
    IReadOnlyList<CustomerSavingsLedgerEntryDto> Entries);

public record SavingsUdhaarSettlementResult(
    CustomerSavingsAccountDto Account,
    CustomerSavingsLedgerEntryDto Entry,
    decimal UdhaarBalanceBefore,
    decimal UdhaarBalanceAfter);

public record SavingsBranchReportRowDto(
    Guid BranchId,
    string BranchName,
    decimal Deposits,
    decimal DepositsCash,
    decimal DepositsNonCash,
    decimal Redemptions,
    decimal RedemptionReversals,
    decimal Withdrawals,
    decimal UdhaarSettlements,
    decimal Bonuses,
    int GiftCount,
    decimal GiftValue);

public record SavingsReportDto(
    DateOnly? FromDate,
    DateOnly? ToDate,
    int ActiveAccountCount,
    decimal TotalSavingsLiability,
    decimal TotalDeposits,
    decimal TotalDepositsCash,
    decimal TotalDepositsNonCash,
    decimal TotalRedemptions,
    decimal TotalRedemptionReversals,
    decimal TotalWithdrawals,
    decimal TotalTransfers,
    decimal TotalUdhaarSettlements,
    decimal TotalBonuses,
    int TotalGiftCount,
    decimal TotalGiftValue,
    bool IsReconciled,
    IReadOnlyList<SavingsBranchReportRowDto> ByBranch,
    decimal TotalOpeningBalances = 0m);

public record SavingsSpecialPriceResult(
    Guid ProductId,
    Guid? ProductVariantId,
    decimal? SavingsSpecialPrice);
