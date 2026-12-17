using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Sales;

public static class SerialRegistrationStatus
{
    public const string NotRequired = "NotRequired";
    public const string AwaitingRegistration = "AwaitingRegistration";
    public const string Registered = "Registered";
    public const string Voided = "Voided";

    public static readonly IReadOnlyList<string> All = new[]
    {
        NotRequired,
        AwaitingRegistration,
        Registered,
        Voided
    };
}

public static class WarrantyStatus
{
    public const string NotApplicable = "NotApplicable";
    public const string PendingSerial = "PendingSerial";
    public const string PendingActivation = "PendingActivation";
    public const string Active = "Active";
    public const string Voided = "Voided";

    public static readonly IReadOnlyList<string> All = new[]
    {
        NotApplicable,
        PendingSerial,
        PendingActivation,
        Active,
        Voided
    };
}

/// <summary>
/// Tracks per-unit serial number registration and warranty activation for a sold line item.
/// Enforces that warranty activation cannot complete without a serial number when required,
/// and preserves full attribution of who registered/updated the serial or activated warranty and when.
/// </summary>
public class WarrantyRegistration
{
    public const int MaxWarrantyMonths = 1200;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid SaleId { get; private set; }
    public Guid SaleItemId { get; private set; }
    public int UnitIndex { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public Guid? CustomerId { get; private set; }
    public string? CustomerNameSnapshot { get; private set; }
    public Guid? InventoryImeiId { get; private set; }
    public string? SerialNumber { get; private set; }
    public string SerialStatus { get; private set; } = SerialRegistrationStatus.NotRequired;
    public string WarrantyStatus { get; private set; } = Sales.WarrantyStatus.NotApplicable;
    public int? WarrantyMonths { get; private set; }
    public bool RequiresSerialForWarranty { get; private set; }
    public DateOnly? WarrantyStartDate { get; private set; }
    public DateOnly? WarrantyEndDate { get; private set; }
    public Guid? SerialRegisteredByUserId { get; private set; }
    public DateTimeOffset? SerialRegisteredAt { get; private set; }
    public Guid? WarrantyActivatedByUserId { get; private set; }
    public DateTimeOffset? WarrantyActivatedAt { get; private set; }
    public Guid? LastUpdatedByUserId { get; private set; }
    public DateTimeOffset LastUpdatedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public uint RowVersion { get; private set; }

    private WarrantyRegistration() { }

    public static WarrantyRegistration Create(
        Guid tenantId,
        Guid branchId,
        Guid saleId,
        Guid saleItemId,
        int unitIndex,
        Guid productId,
        Guid? productVariantId,
        Guid? customerId,
        string? customerNameSnapshot,
        bool isSerialized,
        int? warrantyMonths,
        bool requiresSerialForWarranty,
        string? serialNumber,
        Guid? inventoryImeiId,
        Guid? actorUserId,
        DateOnly businessDate,
        DateTimeOffset now)
    {
        if (unitIndex <= 0)
            throw new DomainValidationException("invalid_unit_index", "Unit index must be positive.");
        if (warrantyMonths is < 0 or > MaxWarrantyMonths)
            throw new DomainValidationException("invalid_warranty_months", $"Warranty months must be between 0 and {MaxWarrantyMonths}.");
        if (serialNumber is not null && serialNumber.Contains('\0'))
            throw new DomainValidationException("invalid_serial_number", "Serial number cannot contain NUL characters.");

        var normalizedSerial = string.IsNullOrWhiteSpace(serialNumber) ? null : serialNumber.Trim();
        var hasSerial = normalizedSerial is not null;

        string serialStatus;
        if (hasSerial)
        {
            serialStatus = SerialRegistrationStatus.Registered;
        }
        else if (isSerialized)
        {
            serialStatus = SerialRegistrationStatus.AwaitingRegistration;
        }
        else
        {
            serialStatus = SerialRegistrationStatus.NotRequired;
        }

        var hasWarranty = warrantyMonths is > 0;
        string warrantyStatus;
        DateOnly? startDate = null;
        DateOnly? endDate = null;
        Guid? activatedBy = null;
        DateTimeOffset? activatedAt = null;

        if (!hasWarranty)
        {
            warrantyStatus = (isSerialized && !hasSerial && requiresSerialForWarranty)
                ? Sales.WarrantyStatus.PendingSerial
                : Sales.WarrantyStatus.NotApplicable;
        }
        else if (requiresSerialForWarranty && !hasSerial)
        {
            warrantyStatus = Sales.WarrantyStatus.PendingSerial;
        }
        else
        {
            warrantyStatus = Sales.WarrantyStatus.Active;
            startDate = businessDate;
            endDate = businessDate.AddMonths(warrantyMonths!.Value);
            activatedBy = actorUserId;
            activatedAt = now;
        }

        return new WarrantyRegistration
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            SaleId = saleId,
            SaleItemId = saleItemId,
            UnitIndex = unitIndex,
            ProductId = productId,
            ProductVariantId = productVariantId,
            CustomerId = customerId,
            CustomerNameSnapshot = customerNameSnapshot,
            InventoryImeiId = hasSerial ? inventoryImeiId : null,
            SerialNumber = normalizedSerial,
            SerialStatus = serialStatus,
            WarrantyStatus = warrantyStatus,
            WarrantyMonths = warrantyMonths,
            RequiresSerialForWarranty = requiresSerialForWarranty,
            WarrantyStartDate = startDate,
            WarrantyEndDate = endDate,
            SerialRegisteredByUserId = hasSerial ? actorUserId : null,
            SerialRegisteredAt = hasSerial ? now : null,
            WarrantyActivatedByUserId = activatedBy,
            WarrantyActivatedAt = activatedAt,
            LastUpdatedByUserId = actorUserId,
            LastUpdatedAt = now,
            CreatedAt = now
        };
    }

    public void AttachSerial(
        string serialNumber,
        Guid inventoryImeiId,
        Guid? actorUserId,
        DateTimeOffset now,
        DateOnly businessDate,
        bool activateWarranty = true)
    {
        if (SerialStatus == SerialRegistrationStatus.Voided || WarrantyStatus == Sales.WarrantyStatus.Voided)
            throw new DomainValidationException("warranty_registration_voided",
                "Cannot attach a serial number to a voided sale registration.");

        if (string.IsNullOrWhiteSpace(serialNumber))
            throw new DomainValidationException("serial_number_required", "Serial number is required.");
        if (serialNumber.Contains('\0'))
            throw new DomainValidationException("invalid_serial_number", "Serial number cannot contain NUL characters.");

        if (SerialStatus == SerialRegistrationStatus.Registered)
            throw new DomainValidationException("serial_already_registered",
                $"Unit already has serial number '{SerialNumber}' registered.");

        SerialNumber = serialNumber.Trim();
        InventoryImeiId = inventoryImeiId;
        SerialStatus = SerialRegistrationStatus.Registered;
        SerialRegisteredByUserId = actorUserId;
        SerialRegisteredAt = now;
        LastUpdatedByUserId = actorUserId;
        LastUpdatedAt = now;

        if (WarrantyStatus == Sales.WarrantyStatus.PendingSerial)
        {
            if (WarrantyMonths is > 0 && activateWarranty)
            {
                ActivateWarrantyInternal(actorUserId, now, businessDate, WarrantyMonths.Value);
            }
            else if (WarrantyMonths is > 0)
            {
                WarrantyStatus = Sales.WarrantyStatus.PendingActivation;
            }
            else
            {
                WarrantyStatus = Sales.WarrantyStatus.NotApplicable;
            }
        }
    }

    public void ActivateWarranty(
        Guid? actorUserId,
        DateTimeOffset now,
        DateOnly businessDate,
        int? warrantyMonthsOverride = null)
    {
        if (SerialStatus == SerialRegistrationStatus.Voided || WarrantyStatus == Sales.WarrantyStatus.Voided)
            throw new DomainValidationException("warranty_registration_voided",
                "Cannot activate warranty on a voided sale registration.");

        if (RequiresSerialForWarranty && string.IsNullOrWhiteSpace(SerialNumber))
            throw new DomainValidationException("serial_required_for_warranty",
                "Warranty registration cannot be completed without a serial number.");

        if (WarrantyStatus == Sales.WarrantyStatus.Active)
            throw new DomainValidationException("warranty_already_active",
                "Warranty registration is already active.");

        var effectiveMonths = warrantyMonthsOverride ?? WarrantyMonths;
        if (effectiveMonths is null or <= 0 or > MaxWarrantyMonths)
            throw new DomainValidationException("warranty_duration_required",
                $"A warranty duration between 1 and {MaxWarrantyMonths} months is required to activate warranty.");

        WarrantyMonths = effectiveMonths;
        ActivateWarrantyInternal(actorUserId, now, businessDate, effectiveMonths.Value);
    }

    public void Void(Guid? actorUserId, DateTimeOffset now)
    {
        SerialStatus = SerialRegistrationStatus.Voided;
        WarrantyStatus = Sales.WarrantyStatus.Voided;
        LastUpdatedByUserId = actorUserId;
        LastUpdatedAt = now;
    }

    public static WarrantyRegistration Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        Guid saleId,
        Guid saleItemId,
        int unitIndex,
        Guid productId,
        Guid? productVariantId,
        Guid? customerId,
        string? customerNameSnapshot,
        Guid? inventoryImeiId,
        string? serialNumber,
        string serialStatus,
        string warrantyStatus,
        int? warrantyMonths,
        bool requiresSerialForWarranty,
        DateOnly? warrantyStartDate,
        DateOnly? warrantyEndDate,
        Guid? serialRegisteredByUserId,
        DateTimeOffset? serialRegisteredAt,
        Guid? warrantyActivatedByUserId,
        DateTimeOffset? warrantyActivatedAt,
        Guid? lastUpdatedByUserId,
        DateTimeOffset lastUpdatedAt,
        DateTimeOffset createdAt)
    {
        if (serialNumber is not null && serialNumber.Contains('\0'))
            throw new DomainValidationException("invalid_serial_number", "Serial number cannot contain NUL characters.");
        if (warrantyStatus == Sales.WarrantyStatus.Active && requiresSerialForWarranty && string.IsNullOrWhiteSpace(serialNumber))
            throw new DomainValidationException("serial_required_for_warranty",
                "Warranty registration cannot be active without a required serial number.");

        return new WarrantyRegistration
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            SaleId = saleId,
            SaleItemId = saleItemId,
            UnitIndex = unitIndex,
            ProductId = productId,
            ProductVariantId = productVariantId,
            CustomerId = customerId,
            CustomerNameSnapshot = customerNameSnapshot,
            InventoryImeiId = inventoryImeiId,
            SerialNumber = serialNumber,
            SerialStatus = serialStatus,
            WarrantyStatus = warrantyStatus,
            WarrantyMonths = warrantyMonths,
            RequiresSerialForWarranty = requiresSerialForWarranty,
            WarrantyStartDate = warrantyStartDate,
            WarrantyEndDate = warrantyEndDate,
            SerialRegisteredByUserId = serialRegisteredByUserId,
            SerialRegisteredAt = serialRegisteredAt,
            WarrantyActivatedByUserId = warrantyActivatedByUserId,
            WarrantyActivatedAt = warrantyActivatedAt,
            LastUpdatedByUserId = lastUpdatedByUserId,
            LastUpdatedAt = lastUpdatedAt,
            CreatedAt = createdAt
        };
    }

    private void ActivateWarrantyInternal(Guid? actorUserId, DateTimeOffset now, DateOnly businessDate, int months)
    {
        if (months is <= 0 or > MaxWarrantyMonths)
            throw new DomainValidationException("invalid_warranty_months",
                $"Warranty months must be between 1 and {MaxWarrantyMonths}.");
        WarrantyStatus = Sales.WarrantyStatus.Active;
        WarrantyStartDate = businessDate;
        WarrantyEndDate = businessDate.AddMonths(months);
        WarrantyActivatedByUserId = actorUserId;
        WarrantyActivatedAt = now;
        LastUpdatedByUserId = actorUserId;
        LastUpdatedAt = now;
    }
}
