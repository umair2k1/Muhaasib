using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Savings;

/// <summary>
/// Tracks gifts issued to savings-scheme customers with purchases or on special occasions (incl. without purchase) (req §8.3).
/// </summary>
public class CustomerSavingsGift
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid SavingsAccountId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid? SaleId { get; private set; }
    public string GiftType { get; private set; } = SavingsGiftType.SpecialOccasion;
    public string? OccasionName { get; private set; }
    public Guid? ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public string ItemDescription { get; private set; } = default!;
    public int Quantity { get; private set; }
    public decimal EstimatedValue { get; private set; }
    public bool StockDeducted { get; private set; }
    public string? Notes { get; private set; }
    public DateOnly GivenDate { get; private set; }
    public Guid RecordedByUserId { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private CustomerSavingsGift() { }

    public static CustomerSavingsGift Create(
        Guid tenantId,
        Guid savingsAccountId,
        Guid customerId,
        Guid branchId,
        string giftType,
        Guid? saleId,
        string? occasionName,
        Guid? productId,
        Guid? productVariantId,
        string itemDescription,
        int quantity,
        decimal estimatedValue,
        bool stockDeducted,
        string? notes,
        DateOnly givenDate,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        return Build(
            Guid.NewGuid(), tenantId, savingsAccountId, customerId, branchId,
            giftType, saleId, occasionName, productId, productVariantId,
            itemDescription, quantity, estimatedValue, stockDeducted,
            notes, givenDate, recordedByUserId, deviceId, operationId, createdAt);
    }

    public static CustomerSavingsGift Rehydrate(
        Guid id,
        Guid tenantId,
        Guid savingsAccountId,
        Guid customerId,
        Guid branchId,
        string giftType,
        Guid? saleId,
        string? occasionName,
        Guid? productId,
        Guid? productVariantId,
        string itemDescription,
        int quantity,
        decimal estimatedValue,
        bool stockDeducted,
        string? notes,
        DateOnly givenDate,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        return Build(
            id, tenantId, savingsAccountId, customerId, branchId,
            giftType, saleId, occasionName, productId, productVariantId,
            itemDescription, quantity, estimatedValue, stockDeducted,
            notes, givenDate, recordedByUserId, deviceId, operationId, createdAt);
    }

    private static CustomerSavingsGift Build(
        Guid id,
        Guid tenantId,
        Guid savingsAccountId,
        Guid customerId,
        Guid branchId,
        string giftType,
        Guid? saleId,
        string? occasionName,
        Guid? productId,
        Guid? productVariantId,
        string itemDescription,
        int quantity,
        decimal estimatedValue,
        bool stockDeducted,
        string? notes,
        DateOnly givenDate,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (savingsAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_savings_account_id", "Savings account ID is required.");
        if (customerId == Guid.Empty)
            throw new DomainValidationException("invalid_customer_id", "Customer ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID is required for a savings gift.");
        if (recordedByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Recorder user ID is required.");

        var normalizedType = SavingsGiftType.Normalize(giftType);
        if (normalizedType == SavingsGiftType.WithPurchase && (!saleId.HasValue || saleId.Value == Guid.Empty))
            throw new DomainValidationException("invalid_savings_gift", "WithPurchase gift must be linked to a sale.");
        if (quantity <= 0)
            throw new DomainValidationException("invalid_savings_gift_quantity", "Gift quantity must be greater than zero.");
        if (estimatedValue < 0m)
            throw new DomainValidationException("invalid_savings_gift_value", "Estimated gift value cannot be negative.");
        if (stockDeducted && (!productId.HasValue || productId.Value == Guid.Empty))
            throw new DomainValidationException("invalid_savings_gift", "Stock-deducted gift must reference a product.");

        var normalizedDescription = CustomerSavingsAccount.NormalizeOptional(
            itemDescription, SavingsLimits.MaxItemDescriptionLength, "invalid_savings_gift_description", "Item description");
        if (string.IsNullOrWhiteSpace(normalizedDescription))
            throw new DomainValidationException("invalid_savings_gift_description", "Gift item description is required.");

        return new CustomerSavingsGift
        {
            Id = id == Guid.Empty ? Guid.NewGuid() : id,
            TenantId = tenantId,
            SavingsAccountId = savingsAccountId,
            CustomerId = customerId,
            BranchId = branchId,
            SaleId = saleId,
            GiftType = normalizedType,
            OccasionName = CustomerSavingsAccount.NormalizeOptional(occasionName, SavingsLimits.MaxOccasionNameLength, "invalid_savings_occasion", "Occasion name"),
            ProductId = productId,
            ProductVariantId = productVariantId,
            ItemDescription = normalizedDescription,
            Quantity = quantity,
            EstimatedValue = Money.Round2(estimatedValue),
            StockDeducted = stockDeducted,
            Notes = CustomerSavingsAccount.NormalizeOptional(notes, SavingsLimits.MaxNotesLength, "invalid_savings_notes", "Notes"),
            GivenDate = givenDate,
            RecordedByUserId = recordedByUserId,
            DeviceId = CustomerSavingsAccount.NormalizeOptional(deviceId, SavingsLimits.MaxDeviceIdLength, "invalid_device_id", "Device ID"),
            OperationId = CustomerSavingsAccount.NormalizeOptional(operationId, SavingsLimits.MaxOperationIdLength, "invalid_operation_id", "Operation ID"),
            CreatedAt = createdAt
        };
    }
}
