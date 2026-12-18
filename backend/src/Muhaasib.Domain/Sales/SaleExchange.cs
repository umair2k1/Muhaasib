using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Sales;

public static class ExchangeDirection
{
    public const string CustomerPayable = "CustomerPayable";
    public const string CustomerRefundable = "CustomerRefundable";
    public const string Even = "Even";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        CustomerPayable,
        CustomerRefundable,
        Even
    };

    public static string FromNetDifference(decimal netDifference) =>
        netDifference > 0m ? CustomerPayable
        : netDifference < 0m ? CustomerRefundable
        : Even;
}

public class SaleExchange
{
    private readonly List<SaleExchangeItem> _items = new();

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid OriginalSaleId { get; private set; }
    public Guid ReplacementSaleId { get; private set; }
    public Guid ReturnBranchId { get; private set; }
    public decimal ReturnAmount { get; private set; }
    public decimal ReplacementAmount { get; private set; }
    public decimal NetDifference { get; private set; }
    public string Direction { get; private set; } = default!;
    public decimal SettlementAmount { get; private set; }
    public string? SettlementPaymentMode { get; private set; }
    public string Reason { get; private set; } = default!;
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }

    public IReadOnlyList<SaleExchangeItem> Items => _items.AsReadOnly();

    private SaleExchange() { }

    public static SaleExchange Create(
        Guid tenantId,
        Guid branchId,
        Guid originalSaleId,
        Guid replacementSaleId,
        Guid returnBranchId,
        decimal returnAmount,
        decimal replacementAmount,
        decimal settlementAmount,
        string? settlementPaymentMode,
        string reason,
        Guid createdBy,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null)
    {
        if (returnAmount <= 0m)
            throw new DomainValidationException("invalid_return_amount", "Exchange return amount must be greater than zero.");
        if (replacementAmount < 0m)
            throw new DomainValidationException("invalid_replacement_amount", "Exchange replacement amount cannot be negative.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainValidationException("exchange_reason_required", "A reason is required for a sales exchange.");
        if (settlementAmount < 0m)
            throw new DomainValidationException("invalid_settlement_amount", "Settlement amount cannot be negative.");

        var normalizedMode = string.IsNullOrWhiteSpace(settlementPaymentMode)
            ? null
            : string.Equals(settlementPaymentMode.Trim(), "Mixed", StringComparison.OrdinalIgnoreCase)
                ? "Mixed"
                : PaymentMode.Normalize(settlementPaymentMode);
        if (normalizedMode is not null
            && !string.Equals(normalizedMode, "Mixed", StringComparison.Ordinal)
            && !PaymentMode.All.Contains(normalizedMode))
            throw new DomainValidationException("invalid_payment_mode", $"Unknown payment mode '{settlementPaymentMode}'.");

        var roundedReturn = Money.Round2(returnAmount);
        var roundedReplacement = Money.Round2(replacementAmount);
        var netDiff = Money.Round2(roundedReplacement - roundedReturn);
        var direction = ExchangeDirection.FromNetDifference(netDiff);
        var roundedSettlement = Money.Round2(settlementAmount);

        if (direction == ExchangeDirection.Even && roundedSettlement > 0m)
            throw new DomainValidationException(
                "settlement_not_required",
                "Even exchange cannot have a non-zero settlement amount.");

        if (roundedSettlement > Math.Abs(netDiff))
            throw new DomainValidationException(
                "settlement_exceeds_difference",
                $"Settlement amount {roundedSettlement:F2} cannot exceed absolute net difference {Math.Abs(netDiff):F2}.");

        return new SaleExchange
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            OriginalSaleId = originalSaleId,
            ReplacementSaleId = replacementSaleId,
            ReturnBranchId = returnBranchId,
            ReturnAmount = roundedReturn,
            ReplacementAmount = roundedReplacement,
            NetDifference = netDiff,
            Direction = direction,
            SettlementAmount = roundedSettlement,
            SettlementPaymentMode = normalizedMode,
            Reason = reason.Trim(),
            CreatedBy = createdBy,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId)
        };
    }

    public static SaleExchange Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        Guid originalSaleId,
        Guid replacementSaleId,
        Guid returnBranchId,
        decimal returnAmount,
        decimal replacementAmount,
        decimal netDifference,
        string direction,
        decimal settlementAmount,
        string? settlementPaymentMode,
        string reason,
        Guid createdBy,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            OriginalSaleId = originalSaleId,
            ReplacementSaleId = replacementSaleId,
            ReturnBranchId = returnBranchId,
            ReturnAmount = returnAmount,
            ReplacementAmount = replacementAmount,
            NetDifference = netDifference,
            Direction = direction,
            SettlementAmount = settlementAmount,
            SettlementPaymentMode = settlementPaymentMode,
            Reason = reason,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId)
        };

    public void AddItem(SaleExchangeItem item)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        _items.Add(item);
    }
}

public class SaleExchangeItem
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid SaleExchangeId { get; private set; }
    public Guid OriginalSaleItemId { get; private set; }
    public Guid? ProductId { get; private set; }
    public int Qty { get; private set; }
    public decimal ReturnAmount { get; private set; }
    public bool IsDamaged { get; private set; }

    private SaleExchangeItem() { }

    public static SaleExchangeItem Create(
        Guid tenantId,
        Guid saleExchangeId,
        Guid originalSaleItemId,
        Guid? productId,
        int qty,
        decimal returnAmount,
        bool isDamaged)
    {
        if (qty <= 0)
            throw new DomainValidationException("invalid_return_qty", "Returned item quantity must be positive.");
        if (returnAmount < 0m)
            throw new DomainValidationException("invalid_return_amount", "Returned item amount cannot be negative.");

        return new SaleExchangeItem
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            SaleExchangeId = saleExchangeId,
            OriginalSaleItemId = originalSaleItemId,
            ProductId = productId,
            Qty = qty,
            ReturnAmount = Money.Round2(returnAmount),
            IsDamaged = isDamaged
        };
    }

    public static SaleExchangeItem Rehydrate(
        Guid id,
        Guid tenantId,
        Guid saleExchangeId,
        Guid originalSaleItemId,
        Guid? productId,
        int qty,
        decimal returnAmount,
        bool isDamaged) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            SaleExchangeId = saleExchangeId,
            OriginalSaleItemId = originalSaleItemId,
            ProductId = productId,
            Qty = qty,
            ReturnAmount = returnAmount,
            IsDamaged = isDamaged
        };
}
