namespace Muhaasib.Application.Suppliers.GetSupplierTransactions;

public record SupplierTransactionDto(
    Guid Id,
    Guid SupplierId,
    Guid? BranchId,
    string Type,
    decimal Amount,
    string? PaymentMode,
    string? ReferenceNo,
    DateOnly TxnDate,
    string? Notes,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    decimal Debit = 0m,
    decimal Credit = 0m,
    Guid? PaymentAccountId = null,
    string? RefId = null,
    Guid? ApprovalRequestId = null);
