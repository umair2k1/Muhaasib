namespace Muhaasib.Domain.Approvals;

/// <summary>
/// Canonical operation identifiers for the shared owner-approval workflow (req §4.4).
/// Downstream modules (#7, #9, #11, #12, #21, #22, #26) reuse these constants.
/// </summary>
public static class ApprovalOperationTypes
{
    public const string NoBillReturn = "NoBillReturn";
    public const string SavingsWithdrawal = "SavingsWithdrawal";
    public const string SavingsTransfer = "SavingsTransfer";
    public const string SavingsUdhaarSettlement = "SavingsUdhaarSettlement";
    public const string SavingsDiscountStackOverride = "SavingsDiscountStackOverride";
    public const string EmployeeAdvance = "EmployeeAdvance";
    public const string CashDiscrepancy = "CashDiscrepancy";
    public const string ShopDayReopen = "ShopDayReopen";
    public const string BelowMspSale = "BelowMspSale";
    public const string ExcessDiscount = "ExcessDiscount";
    public const string PriceSuggestion = "PriceSuggestion";
    public const string CreditLimitBreach = "CreditLimitBreach";
    public const string ManualUdhaariThreshold = "ManualUdhaariThreshold";
    public const string ExpenseThreshold = "ExpenseThreshold";
    public const string SupplierPaymentThreshold = "SupplierPaymentThreshold";
    public const string CompletedSaleCorrection = "CompletedSaleCorrection";
    public const string OfflineQueueLimitBreach = "OfflineQueueLimitBreach";
    public const string OfflineDuplicateSale = "OfflineDuplicateSale";
    public const string PaymentVerificationException = "PaymentVerificationException";
}
