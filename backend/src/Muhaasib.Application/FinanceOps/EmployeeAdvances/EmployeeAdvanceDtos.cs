namespace Muhaasib.Application.FinanceOps.EmployeeAdvances;

public record EmployeeAdvanceDto(
    Guid Id,
    Guid EmployeeUserId,
    string EmployeeName,
    Guid? BranchId,
    string? BranchName,
    string AdvanceType,
    decimal PrincipalAmount,
    decimal TotalDisbursed,
    decimal TotalRepaid,
    decimal TotalSalaryDeducted,
    decimal OutstandingBalance,
    DateOnly AdvanceDate,
    string Status,
    string? Notes,
    Guid CreatedByUserId,
    string CreatedByName,
    string? CreatedByDeviceId,
    DateTimeOffset CreatedAt,
    Guid ApprovedByUserId,
    string ApprovedByName,
    string? ApprovedByDeviceId,
    DateTimeOffset ApprovedAt,
    Guid? DisbursedByUserId,
    string? DisbursedByName,
    string? DisbursedByDeviceId,
    DateTimeOffset? DisbursedAt,
    DateOnly? DisbursementDate,
    string? DisbursementPaymentMode,
    Guid? DisbursementPaymentAccountId,
    string? DisbursementReference,
    DateTimeOffset? SettledAt,
    Guid? CancelledByUserId,
    string? CancelledByName,
    DateTimeOffset? CancelledAt,
    string? CancelReason,
    DateTimeOffset UpdatedAt,
    uint RowVersion);

public record EmployeeAdvanceLedgerEntryDto(
    Guid Id,
    Guid AdvanceId,
    Guid EmployeeUserId,
    Guid? BranchId,
    string? BranchName,
    string EntryType,
    decimal Debit,
    decimal Credit,
    DateOnly EntryDate,
    string? PaymentMode,
    Guid? PaymentAccountId,
    Guid? LinkedExpenseId,
    Guid? ReversedEntryId,
    bool IsReversed,
    string? Reference,
    string? Notes,
    Guid RecordedByUserId,
    string RecordedByName,
    string? DeviceId,
    string? OperationId,
    DateTimeOffset CreatedAt);

public record EmployeeAdvanceDetailDto(
    EmployeeAdvanceDto Advance,
    IReadOnlyList<EmployeeAdvanceLedgerEntryDto> Entries);

public record EmployeeAdvanceLoanSummaryDto(
    Guid AdvanceId,
    string AdvanceType,
    string Status,
    Guid? BranchId,
    string? BranchName,
    DateOnly AdvanceDate,
    DateOnly? DisbursementDate,
    decimal PrincipalAmount,
    decimal NetDisbursed,
    decimal NetCashRepaid,
    decimal NetSalaryDeducted,
    decimal OutstandingBalance);

public record EmployeeAdvanceBalanceRowDto(
    Guid EmployeeUserId,
    string EmployeeName,
    int ActiveAdvanceCount,
    int SettledAdvanceCount,
    int ApprovedAwaitingDisbursementCount,
    decimal TotalDisbursed,
    decimal TotalCashRepaid,
    decimal TotalSalaryDeducted,
    decimal TotalOutstanding,
    IReadOnlyList<EmployeeAdvanceLoanSummaryDto> Advances);

/// <summary>
/// Employee advance and loan receivable report (requirements §11.3, §14.2).
/// Explicitly separated from expense totals so disbursements and repayments are never double-counted as expenses.
/// </summary>
public record EmployeeAdvanceBalancesReportDto(
    string AccountingClassification,
    bool IncludedInExpenses,
    DateOnly? AsOfDate,
    Guid? BranchId,
    Guid? EmployeeUserId,
    decimal TotalApprovedAwaitingDisbursement,
    decimal TotalDisbursed,
    decimal TotalCashRepaid,
    decimal TotalSalaryDeducted,
    decimal TotalOutstanding,
    int ActiveLoanCount,
    int EmployeeCount,
    IReadOnlyList<EmployeeAdvanceBalanceRowDto> Employees);
