using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Sales;

/// <summary>
/// Immutable printable payment receipt document with its own FY-consecutive numbering series (§6.3),
/// linked to exactly one CustomerPayment or CustomerAccountPayment.
/// </summary>
public class PaymentReceipt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public string ReceiptNumber { get; private set; } = default!;
    public DateOnly ReceiptDate { get; private set; }
    public Guid? CustomerPaymentId { get; private set; }
    public Guid? CustomerAccountPaymentId { get; private set; }
    public Guid? SaleId { get; private set; }
    public string? InvoiceNumber { get; private set; }
    public Guid? CustomerId { get; private set; }
    public string CustomerName { get; private set; } = default!;
    public string PaymentMode { get; private set; } = default!;
    public decimal Amount { get; private set; }
    public string? Notes { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }

    private PaymentReceipt() { }

    public static PaymentReceipt Create(
        Guid tenantId,
        Guid branchId,
        string receiptNumber,
        DateOnly receiptDate,
        Guid? customerPaymentId,
        Guid? customerAccountPaymentId,
        Guid? saleId,
        string? invoiceNumber,
        Guid? customerId,
        string? customerName,
        string paymentMode,
        decimal amount,
        string? notes,
        Guid createdBy,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null)
    {
        if (string.IsNullOrWhiteSpace(receiptNumber))
            throw new DomainValidationException("invalid_receipt_number", "Payment receipt number is required.");

        var hasSalePayment = customerPaymentId.HasValue;
        var hasAccountPayment = customerAccountPaymentId.HasValue;
        if (hasSalePayment == hasAccountPayment)
            throw new DomainValidationException("invalid_receipt_source", "Payment receipt must link to exactly one sale payment or customer account payment.");

        if (amount <= 0m)
            throw new DomainValidationException("invalid_payment_amount", "Receipt amount must be greater than zero.");

        if (string.IsNullOrWhiteSpace(paymentMode))
            throw new DomainValidationException("invalid_payment_mode", "Payment mode is required.");

        return new PaymentReceipt
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            ReceiptNumber = receiptNumber.Trim(),
            ReceiptDate = receiptDate,
            CustomerPaymentId = customerPaymentId,
            CustomerAccountPaymentId = customerAccountPaymentId,
            SaleId = saleId,
            InvoiceNumber = string.IsNullOrWhiteSpace(invoiceNumber) ? null : invoiceNumber.Trim(),
            CustomerId = customerId,
            CustomerName = string.IsNullOrWhiteSpace(customerName) ? "Walk-in Customer" : customerName.Trim(),
            PaymentMode = paymentMode.Trim(),
            Amount = Money.Round2(amount),
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId)
        };
    }

    public static PaymentReceipt Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        string receiptNumber,
        DateOnly receiptDate,
        Guid? customerPaymentId,
        Guid? customerAccountPaymentId,
        Guid? saleId,
        string? invoiceNumber,
        Guid? customerId,
        string customerName,
        string paymentMode,
        decimal amount,
        string? notes,
        Guid createdBy,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null) => new()
    {
        Id = id,
        TenantId = tenantId,
        BranchId = branchId,
        ReceiptNumber = receiptNumber,
        ReceiptDate = receiptDate,
        CustomerPaymentId = customerPaymentId,
        CustomerAccountPaymentId = customerAccountPaymentId,
        SaleId = saleId,
        InvoiceNumber = invoiceNumber,
        CustomerId = customerId,
        CustomerName = customerName,
        PaymentMode = paymentMode,
        Amount = amount,
        Notes = notes,
        CreatedBy = createdBy,
        CreatedAt = createdAt,
        DeviceId = deviceId,
        OperationId = operationId
    };
}
