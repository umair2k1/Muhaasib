namespace Muhaasib.Domain.Customers;

public static class CustomerLedgerEntryType
{
    public const string Invoice = "Invoice";
    public const string Payment = "Payment";
    public const string PaymentAllocation = "PaymentAllocation";
    public const string InvoiceVoid = "InvoiceVoid";
    public const string Refund = "Refund";
    public const string OpeningBalance = "OpeningBalance";
    public const string SavingsSettlement = "SavingsSettlement";
    public const string SavingsRedemptionReversal = "SavingsRedemptionReversal";
    public const string ManualUdhaari = "ManualUdhaari";
    public const string ManualUdhaariReversal = "ManualUdhaariReversal";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        Invoice,
        Payment,
        PaymentAllocation,
        InvoiceVoid,
        Refund,
        OpeningBalance,
        SavingsSettlement,
        SavingsRedemptionReversal,
        ManualUdhaari,
        ManualUdhaariReversal
    };
}
