namespace Muhaasib.Application.Customers;

public interface ICustomerLedgerService
{
    Task RecordInvoiceDebitAsync(Guid customerId, Guid saleId, decimal amount, Guid branchId,
        DateOnly entryDate, CancellationToken ct);
    Task RecordPaymentCreditAsync(Guid customerId, Guid saleId, decimal amount, Guid branchId,
        DateOnly entryDate, CancellationToken ct);
    Task RecordAccountPaymentCreditAsync(Guid customerId, Guid accountPaymentId, decimal amount, Guid branchId,
        DateOnly entryDate, DateTimeOffset createdAt, CancellationToken ct);
    Task RecordPaymentAllocationTransferAsync(Guid customerId, Guid allocationId, Guid? saleId, decimal amount,
        Guid sourceBranchId, Guid targetBranchId, DateOnly entryDate, DateTimeOffset createdAt, CancellationToken ct,
        Guid? customerUdhaariId = null);
    Task RecordPaymentAllocationReversalTransferAsync(Guid customerId, Guid reversalId, Guid? saleId, decimal amount,
        Guid sourceBranchId, Guid targetBranchId, DateOnly entryDate, DateTimeOffset createdAt, CancellationToken ct,
        Guid? customerUdhaariId = null);
    Task RecordManualUdhaariDebitAsync(Guid customerId, Guid udhaariId, decimal amount, Guid branchId,
        DateOnly entryDate, DateTimeOffset createdAt, CancellationToken ct);
    Task RecordManualUdhaariReversalCreditAsync(Guid customerId, Guid udhaariId, decimal amount, Guid branchId,
        DateOnly entryDate, DateTimeOffset createdAt, string refId, CancellationToken ct);
    Task RecordVoidReversalAsync(Guid customerId, Guid saleId, decimal amount, Guid branchId,
        DateOnly entryDate, CancellationToken ct);
    Task RecordRefundCreditAsync(Guid customerId, Guid saleId, decimal amount, Guid branchId,
        DateOnly entryDate, CancellationToken ct);
    Task RecordRefundPayoutDebitAsync(Guid customerId, Guid saleId, decimal amount, Guid branchId,
        DateOnly entryDate, string refId, CancellationToken ct);
    Task<decimal> GetConsolidatedBalanceAsync(Guid customerId, CancellationToken ct);
}
