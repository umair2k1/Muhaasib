using System.Data.Common;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Sales.Warranties.GetWarrantyById;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.Warranties.AttachSerial;

public class AttachSerialHandler : IRequestHandler<AttachSerialCommand, WarrantyRegistrationDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;

    public AttachSerialHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
    }

    public async Task<WarrantyRegistrationDto> Handle(AttachSerialCommand request, CancellationToken ct)
    {
        var registration = await _db.Set<WarrantyRegistration>()
            .FirstOrDefaultAsync(w => w.Id == request.RegistrationId, ct)
            ?? throw new DomainException("warranty_registration_not_found",
                $"Warranty registration '{request.RegistrationId}' was not found.");

        var normalizedSerial = request.SerialNumber.Trim();
        var now = _clock.UtcNow;
        var businessDate = _clock.BusinessDate;

        var saleItem = await _db.Set<SaleItem>()
            .FirstOrDefaultAsync(i => i.Id == registration.SaleItemId, ct)
            ?? throw new DomainException("sale_item_not_found",
                $"Sale item '{registration.SaleItemId}' was not found.");

        // Check existing InventoryImei in tenant (including other branches) to enforce double-sale prevention.
        var existingImei = await _db.Set<InventoryImei>()
            .IgnoreQueryFilters()
            .Where(i => i.TenantId == _scope.TenantId && i.Imei == normalizedSerial
                && (i.Status == ImeiStatus.InStock || i.Status == ImeiStatus.Sold || i.Status == ImeiStatus.InTransit))
            .OrderByDescending(i => i.CreatedAt)
            .FirstOrDefaultAsync(ct);

        InventoryImei targetImei;
        if (existingImei is not null)
        {
            if (existingImei.BranchId != registration.BranchId)
                throw new DomainValidationException("imei_not_available",
                    $"Serial/IMEI {normalizedSerial} belongs to another branch and is not available.");

            if (existingImei.Status != ImeiStatus.InStock)
                throw new DomainValidationException("imei_not_available",
                    $"Serial/IMEI {normalizedSerial} is not available (status: {existingImei.Status}).");

            if (existingImei.ProductId != registration.ProductId)
                throw new DomainValidationException("imei_product_mismatch",
                    $"Serial/IMEI {normalizedSerial} does not belong to this product.");

            existingImei.MarkSold(registration.SaleId, registration.SaleItemId);
            targetImei = existingImei;
        }
        else
        {
            targetImei = InventoryImei.CreateSold(
                _scope.TenantId,
                registration.BranchId,
                registration.ProductId,
                registration.SaleId,
                registration.SaleItemId,
                normalizedSerial,
                businessDate,
                saleItem.PurchasePriceSnapshot,
                now);
            await _db.Set<InventoryImei>().AddAsync(targetImei, ct);
        }

        registration.AttachSerial(
            normalizedSerial,
            targetImei.Id,
            _scope.UserId,
            now,
            businessDate,
            request.ActivateWarranty);

        var otherPendingCount = await _db.Set<WarrantyRegistration>()
            .CountAsync(w => w.SaleItemId == registration.SaleItemId
                && w.Id != registration.Id
                && w.SerialStatus != SerialRegistrationStatus.Voided
                && (w.SerialStatus == SerialRegistrationStatus.AwaitingRegistration
                    || (w.RequiresSerialForWarranty && string.IsNullOrEmpty(w.SerialNumber))), ct);

        saleItem.AttachSerial(normalizedSerial, allUnitsRegistered: otherPendingCount == 0);

        await _audit.WriteAsync(
            registration.BranchId,
            "warranty.serial_attached",
            "WarrantyRegistration",
            registration.Id.ToString(),
            new
            {
                registration.SaleId,
                registration.SaleItemId,
                registration.ProductId,
                registration.CustomerId,
                SerialNumber = normalizedSerial,
                InventoryImeiId = targetImei.Id,
                registration.SerialStatus,
                registration.WarrantyStatus,
                RegisteredByUserId = _scope.UserId,
                RegisteredAt = now
            },
            ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsImeiUniqueViolation(ex))
        {
            throw new DomainException("imei_already_active",
                $"Serial/IMEI '{normalizedSerial}' is already active or sold in inventory.");
        }

        return await GetWarrantyByIdHandler.ReadByIdAsync(_db, registration.Id, ct);
    }

    private static bool IsImeiUniqueViolation(DbUpdateException ex)
    {
        var current = ex.InnerException;
        while (current != null)
        {
            if (current is DbException dbEx && string.Equals(dbEx.SqlState, "23505", StringComparison.Ordinal))
                return true;
            if (current.Message.Contains("ux_imei_active", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("23505", StringComparison.OrdinalIgnoreCase))
                return true;
            current = current.InnerException;
        }
        return false;
    }
}
