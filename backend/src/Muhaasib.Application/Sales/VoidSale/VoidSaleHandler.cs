using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.VoidSale;

public class VoidSaleHandler : IRequestHandler<VoidSaleCommand>
{
    private readonly IAppDbContext _db;
    private readonly IInventoryStockService _stockService;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IAccessScope? _scope;

    public VoidSaleHandler(
        IAppDbContext db,
        IInventoryStockService stockService,
        ICustomerLedgerService ledgerService,
        IAuditWriter audit,
        IBusinessClock clock,
        IAccessScope? scope = null)
    {
        _db = db;
        _stockService = stockService;
        _ledgerService = ledgerService;
        _audit = audit;
        _clock = clock;
        _scope = scope;
    }

    public async Task Handle(VoidSaleCommand request, CancellationToken ct)
    {
        var sale = await _db.Set<Sale>()
            .Include(s => s.Items)
            .FirstOrDefaultAsync(s => s.Id == request.SaleId, ct)
            ?? throw new DomainValidationException("sale_not_found", "Sale not found.");

        sale.MarkVoided(); // throws if not currently Active (guards double-void)

        var stockLines = sale.Items
            .Where(i => i.ProductId.HasValue && i.SerialStatus != SerialRegistrationStatus.Voided)
            .ToList();
        var stockReturnBranchId = await SaleReturnStockHelper.ResolveAndValidateReturnBranchAsync(
            _db, sale, request.ReturnBranchId, stockLines.Count > 0, ct);

        var businessDate = _clock.BusinessDate;
        var now = _clock.UtcNow;
        var initializedProductIds = new HashSet<Guid>();

        // All sold lines with a backing product (including gift lines) have their stock restored on void
        foreach (var item in stockLines)
        {
            await SaleReturnStockHelper.RestoreItemStockAsync(
                _db,
                _stockService,
                sale,
                item,
                stockReturnBranchId,
                MovementType.SaleVoid,
                "SaleVoid",
                initializedProductIds,
                ct);
            item.MarkSerialVoided();
        }

        var warrantyRegistrations = await _db.Set<WarrantyRegistration>()
            .Where(w => w.SaleId == sale.Id && w.WarrantyStatus != WarrantyStatus.Voided)
            .ToListAsync(ct);
        var voidActorId = _scope is { IsAuthenticated: true } ? _scope.UserId : (Guid?)null;
        foreach (var wr in warrantyRegistrations)
        {
            wr.Void(voidActorId, now);
        }

        if (sale.CustomerId is not null &&
            sale.InvoiceType == InvoiceType.TaxInvoice &&
            sale.GrandTotal > 0m)
        {
            await _ledgerService.RecordVoidReversalAsync(
                sale.CustomerId.Value,
                sale.Id,
                sale.GrandTotal,
                sale.BranchId,
                businessDate,
                ct);

            var customer = await _db.Set<Muhaasib.Domain.Customers.Customer>()
                .FirstAsync(c => c.Id == sale.CustomerId.Value, ct);
            customer.SubtractFromTotalPurchases(sale.GrandTotal);
        }

        await _audit.WriteAsync(
            sale.BranchId,
            "sale.voided",
            "Sale",
            sale.Id.ToString(),
            new
            {
                request.Reason,
                sale.InvoiceNumber,
                sale.GrandTotal,
                ReturnBranchId = stockLines.Count > 0 ? stockReturnBranchId : (Guid?)null
            },
            ct);

        await _db.SaveChangesAsync(ct);
    }
}
