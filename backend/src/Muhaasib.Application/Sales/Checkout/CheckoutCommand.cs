using System.Text.Json.Serialization;
using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Sales.Checkout;

public record CheckoutCartLine(
    Guid ProductId,
    decimal Qty,
    string? Imei,
    bool IsGift,
    decimal? OverridePricePerUnit,
    Guid? ProductVariantId = null,
    string? PriceTier = null,
    IReadOnlyList<string>? SerialNumbers = null,
    decimal? DiscountAmount = null,
    decimal? DiscountPercent = null,
    string? Unit = null);

public record CheckoutPayment(
    string PaymentMode,
    decimal Amount,
    Guid? PaymentAccountId = null,
    string? PaymentReference = null,
    string? MaskedPayerDetails = null);

public record CheckoutCommand(
    IReadOnlyList<CheckoutCartLine> Lines,
    Guid? CustomerId,
    string? WalkInCustomerName,
    decimal InvoiceDiscount,
    string InvoiceType,
    IReadOnlyList<CheckoutPayment> Payments,
    string? Description,
    Guid? BelowMspApprovalRequestId = null,
    Guid? ExcessDiscountApprovalRequestId = null,
    Guid? CreditLimitApprovalRequestId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? DueDate = null,
    bool ApplySavingsDiscount = false,
    Guid? SavingsStackOverrideApprovalRequestId = null,
    string? PlaceOfSupplyStateCode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReservedInvoiceNumber = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? InvoiceDiscountPercent = null
) : IRequest<CheckoutResult>, IRequiresPermission, IReadCommittedWriteRequest, IIdempotentRequest
{
    public string RequiredPermission => "pos:checkout";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "pos.checkout";
    public bool IdempotencyRequired { get; init; } = true;
}

public record CheckoutStockDiscrepancyDto(
    Guid DiscrepancyId,
    Guid SaleItemId,
    Guid ProductId,
    Guid? ProductVariantId,
    decimal RequestedQty,
    decimal AvailableQtyBeforeSale,
    decimal ShortageQty,
    bool IsOfflineSync);

public record CheckoutResult(
    Guid SaleId,
    string InvoiceNumber,
    decimal GrandTotal,
    decimal AmountPaid,
    decimal Balance,
    DateTimeOffset SaleDate,
    bool HasStockDiscrepancies = false,
    IReadOnlyList<CheckoutStockDiscrepancyDto>? PendingStockDiscrepancies = null,
    CreditLimitWarningDto? CreditLimitWarning = null,
    DateOnly? DueDate = null,
    decimal SavingsBenefitDiscountAmount = 0m,
    decimal SavingsBenefitPercent = 0m,
    decimal SavingsRedemptionAmount = 0m,
    int PendingVerificationPaymentCount = 0);
