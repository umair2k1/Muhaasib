using FluentAssertions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Domain.Tests.Sales;

public class WarrantyRegistrationTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid SaleId = Guid.NewGuid();
    private static readonly Guid SaleItemId = Guid.NewGuid();
    private static readonly Guid ProductId = Guid.NewGuid();
    private static readonly Guid CustomerId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 12, 18);
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_SerializedWithoutSerial_FlagsAwaitingRegistrationAndPendingSerial()
    {
        var reg = WarrantyRegistration.Create(
            TenantId, BranchId, SaleId, SaleItemId, 1,
            ProductId, null, CustomerId, "Ali",
            isSerialized: true, warrantyMonths: 12, requiresSerialForWarranty: true,
            serialNumber: null, inventoryImeiId: null,
            actorUserId: UserId, businessDate: Today, now: Now);

        reg.SerialStatus.Should().Be(SerialRegistrationStatus.AwaitingRegistration);
        reg.WarrantyStatus.Should().Be(WarrantyStatus.PendingSerial);
        reg.SerialNumber.Should().BeNull();
        reg.SerialRegisteredByUserId.Should().BeNull();
        reg.WarrantyActivatedByUserId.Should().BeNull();
    }

    [Fact]
    public void ActivateWarranty_WithoutSerialWhenRequired_ThrowsSerialRequiredForWarranty()
    {
        var reg = WarrantyRegistration.Create(
            TenantId, BranchId, SaleId, SaleItemId, 1,
            ProductId, null, CustomerId, "Ali",
            isSerialized: true, warrantyMonths: 12, requiresSerialForWarranty: true,
            serialNumber: null, inventoryImeiId: null,
            actorUserId: UserId, businessDate: Today, now: Now);

        var act = () => reg.ActivateWarranty(UserId, Now, Today);
        act.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "serial_required_for_warranty");
    }

    [Fact]
    public void AttachSerial_LinksUnitAndActivatesWarrantyWithAudit()
    {
        var reg = WarrantyRegistration.Create(
            TenantId, BranchId, SaleId, SaleItemId, 1,
            ProductId, null, CustomerId, "Ali",
            isSerialized: true, warrantyMonths: 12, requiresSerialForWarranty: true,
            serialNumber: null, inventoryImeiId: null,
            actorUserId: UserId, businessDate: Today, now: Now);

        var imeiId = Guid.NewGuid();
        var attachUser = Guid.NewGuid();
        var attachTime = Now.AddHours(2);
        var attachDate = Today.AddDays(1);

        reg.AttachSerial("  SN-AC-998877  ", imeiId, attachUser, attachTime, attachDate, activateWarranty: true);

        reg.SerialNumber.Should().Be("SN-AC-998877");
        reg.InventoryImeiId.Should().Be(imeiId);
        reg.SerialStatus.Should().Be(SerialRegistrationStatus.Registered);
        reg.SerialRegisteredByUserId.Should().Be(attachUser);
        reg.SerialRegisteredAt.Should().Be(attachTime);
        reg.WarrantyStatus.Should().Be(WarrantyStatus.Active);
        reg.WarrantyStartDate.Should().Be(attachDate);
        reg.WarrantyEndDate.Should().Be(attachDate.AddMonths(12));
        reg.WarrantyActivatedByUserId.Should().Be(attachUser);
        reg.WarrantyActivatedAt.Should().Be(attachTime);
    }

    [Fact]
    public void AttachSerial_WhenAlreadyRegistered_Throws()
    {
        var imeiId = Guid.NewGuid();
        var reg = WarrantyRegistration.Create(
            TenantId, BranchId, SaleId, SaleItemId, 1,
            ProductId, null, CustomerId, "Ali",
            isSerialized: true, warrantyMonths: 12, requiresSerialForWarranty: true,
            serialNumber: "SN-100", inventoryImeiId: imeiId,
            actorUserId: UserId, businessDate: Today, now: Now);

        reg.SerialStatus.Should().Be(SerialRegistrationStatus.Registered);
        reg.WarrantyStatus.Should().Be(WarrantyStatus.Active);

        var act = () => reg.AttachSerial("SN-200", Guid.NewGuid(), UserId, Now, Today);
        act.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "serial_already_registered");
    }

    [Fact]
    public void Void_MarksVoidedAndBlocksAttachOrActivate()
    {
        var reg = WarrantyRegistration.Create(
            TenantId, BranchId, SaleId, SaleItemId, 1,
            ProductId, null, CustomerId, "Ali",
            isSerialized: true, warrantyMonths: 12, requiresSerialForWarranty: true,
            serialNumber: null, inventoryImeiId: null,
            actorUserId: UserId, businessDate: Today, now: Now);

        reg.Void(UserId, Now.AddMinutes(10));

        reg.SerialStatus.Should().Be(SerialRegistrationStatus.Voided);
        reg.WarrantyStatus.Should().Be(WarrantyStatus.Voided);

        var attachAct = () => reg.AttachSerial("SN-1", Guid.NewGuid(), UserId, Now, Today);
        attachAct.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "warranty_registration_voided");

        var activateAct = () => reg.ActivateWarranty(UserId, Now, Today);
        activateAct.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "warranty_registration_voided");
    }

    [Fact]
    public void Product_ConfigureSerializationAndWarranty_RejectsNegativeMonths()
    {
        var product = Product.Create(TenantId, "Split AC", "Appliances", 35000m, 28000m, 18m, "8415");
        var act = () => product.ConfigureSerializationAndWarranty(true, -1, true);
        act.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_warranty_months");
    }

    [Fact]
    public void InventoryImei_CreateSold_SetsSoldStatus()
    {
        var sold = InventoryImei.CreateSold(TenantId, BranchId, ProductId, SaleId, SaleItemId, "  SN-DEFERRED-1  ", Today, 28000m, Now);
        sold.Status.Should().Be(ImeiStatus.Sold);
        sold.Imei.Should().Be("SN-DEFERRED-1");
        sold.SaleId.Should().Be(SaleId);
        sold.SaleItemId.Should().Be(SaleItemId);
    }

    [Fact]
    public void SerialNumber_WithNulCharacter_IsRejected()
    {
        var reg = WarrantyRegistration.Create(
            TenantId, BranchId, SaleId, SaleItemId, 1,
            ProductId, null, CustomerId, "Ali",
            isSerialized: true, warrantyMonths: 12, requiresSerialForWarranty: true,
            serialNumber: null, inventoryImeiId: null,
            actorUserId: UserId, businessDate: Today, now: Now);

        var attachAct = () => reg.AttachSerial("SN\0BAD", Guid.NewGuid(), UserId, Now, Today);
        attachAct.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_serial_number");

        var imeiAct = () => InventoryImei.CreateSold(TenantId, BranchId, ProductId, SaleId, SaleItemId, "SN\0BAD", Today, 28000m, Now);
        imeiAct.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_serial_number");
    }

    [Fact]
    public void WarrantyMonths_ExceedingMax_IsRejected()
    {
        var product = Product.Create(TenantId, "Split AC", "Appliances", 35000m, 28000m, 18m, "8415");
        var act = () => product.ConfigureSerializationAndWarranty(true, Product.MaxWarrantyMonths + 1, true);
        act.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_warranty_months");

        var reg = WarrantyRegistration.Create(
            TenantId, BranchId, SaleId, SaleItemId, 1,
            ProductId, null, CustomerId, "Ali",
            isSerialized: true, warrantyMonths: null, requiresSerialForWarranty: true,
            serialNumber: "SN-1", inventoryImeiId: Guid.NewGuid(),
            actorUserId: UserId, businessDate: Today, now: Now);
        var act2 = () => reg.ActivateWarranty(UserId, Now, Today, WarrantyRegistration.MaxWarrantyMonths + 1);
        act2.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "warranty_duration_required");
    }
}
