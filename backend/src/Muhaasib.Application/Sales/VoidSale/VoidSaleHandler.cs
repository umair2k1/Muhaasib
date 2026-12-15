using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Tenancy.LocationTypes;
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

    public VoidSaleHandler(
        IAppDbContext db,
        IInventoryStockService stockService,
        ICustomerLedgerService ledgerService,
        IAuditWriter audit,
        IBusinessClock clock)
    {
        _db = db;
        _stockService = stockService;
        _ledgerService = ledgerService;
        _audit = audit;
        _clock = clock;
    }

    public async Task Handle(VoidSaleCommand request, CancellationToken ct)
    {
        var sale = await _db.Set<Sale>()
            .Include(s => s.Items)
            .FirstOrDefaultAsync(s => s.Id == request.SaleId, ct)
            ?? throw new DomainValidationException("sale_not_found", "Sale not found.");

        sale.MarkVoided(); // throws if not currently Active (guards double-void)

        var stockLines = sale.Items.Where(i => i.ProductId.HasValue).ToList();
        var stockReturnBranchId = request.ReturnBranchId ?? sale.BranchId;
        if (request.ReturnBranchId.HasValue || stockLines.Count > 0)
        {
            await LocationTypeResolver.EnsureInventoryReturnLocationAsync(_db, sale.TenantId, stockReturnBranchId, ct);
        }

        var businessDate = _clock.BusinessDate;

        // All sold lines with a backing product (including gift lines) have their stock restored on void
        foreach (var item in stockLines)
        {
            if (!string.IsNullOrEmpty(item.Imei))
            {
                var imeiRow = await _db.Set<InventoryImei>()
                    .FirstAsync(i => i.TenantId == sale.TenantId && i.SaleId == sale.Id && i.SaleItemId == item.Id, ct);
                imeiRow.RestoreToStock(stockReturnBranchId);
            }

            await _stockService.IncreaseStockAsync(
                stockReturnBranchId,
                item.ProductId!.Value,
                item.Qty,
                null,
                MovementType.SaleVoid,
                "SaleVoid",
                sale.Id.ToString(),
                ct);
        }

        if (sale.CustomerId is not null &&
            sale.InvoiceType == InvoiceType.TaxInvoice)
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
