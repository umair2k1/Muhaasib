using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.RefundSale;

public class RefundSaleHandler : IRequestHandler<RefundSaleCommand>
{
    private readonly IAppDbContext _db;
    private readonly IInventoryStockService _stockService;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IAccessScope? _scope;

    public RefundSaleHandler(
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

    public async Task Handle(RefundSaleCommand request, CancellationToken ct)
    {
        var sale = await _db.Set<Sale>().Include(s => s.Items)
            .FirstOrDefaultAsync(s => s.Id == request.SaleId, ct)
            ?? throw new DomainValidationException("sale_not_found", "Sale not found.");

        if (sale.Status != SaleStatus.Active)
        {
            throw new DomainValidationException("sale_not_active", "Only an Active sale can be refunded.");
        }

        if (request.RefundAmount <= 0 || request.RefundAmount > sale.GrandTotal)
        {
            throw new DomainValidationException(
                "invalid_refund_amount",
                "Refund amount must be positive and not exceed the sale's grand total.");
        }

        var linesToRefund = request.SaleItemIds is null
            ? sale.Items.Where(i => i.SerialStatus != SerialRegistrationStatus.Voided).ToList()
            : sale.Items.Where(i => request.SaleItemIds.Contains(i.Id)).ToList();

        if (linesToRefund.Count == 0)
        {
            throw new DomainValidationException("no_lines_to_refund", "No matching sale lines found to refund.");
        }

        var stockLines = linesToRefund.Where(i => i.ProductId.HasValue).ToList();
        var damagedItemIdSet = request.DamagedSaleItemIds is { Count: > 0 }
            ? request.DamagedSaleItemIds.ToHashSet()
            : new HashSet<Guid>();
        if (damagedItemIdSet.Count > 0)
        {
            var refundedLineIdSet = linesToRefund.Select(l => l.Id).ToHashSet();
            var invalidDamagedIds = damagedItemIdSet.Where(id => !refundedLineIdSet.Contains(id)).ToList();
            if (invalidDamagedIds.Count > 0)
            {
                throw new DomainValidationException(
                    "invalid_damaged_sale_item",
                    "Damaged sale item IDs must be included in the refunded sale lines.");
            }
        }

        var stockReturnBranchId = await SaleReturnStockHelper.ResolveAndValidateReturnBranchAsync(
            _db, sale, request.ReturnBranchId, stockLines.Count > 0, ct);

        var businessDate = _clock.BusinessDate;
        var now = _clock.UtcNow;
        await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope?.TenantId ?? sale.TenantId, sale.BranchId, businessDate, ct);
        var refundActorId = _scope is { IsAuthenticated: true } ? _scope.UserId : (Guid?)null;
        var initializedProductIds = new HashSet<Guid>();

        foreach (var item in linesToRefund)
        {
            if (item.SerialStatus == SerialRegistrationStatus.Voided)
            {
                throw new DomainValidationException("sale_item_already_refunded",
                    $"Sale item '{item.ItemName}' has already been refunded or voided.");
            }
        }

        foreach (var item in stockLines)
        {
            var isDamaged = damagedItemIdSet.Contains(item.Id);
            await SaleReturnStockHelper.RestoreItemStockAsync(
                _db,
                _stockService,
                sale,
                item,
                stockReturnBranchId,
                isDamaged ? MovementType.SaleRefundDamaged : MovementType.SaleRefund,
                "SaleRefund",
                initializedProductIds,
                ct,
                isDamaged);
        }

        foreach (var item in linesToRefund)
        {
            item.MarkSerialVoided();
        }

        var refundedItemIds = stockLines.Select(i => i.Id).ToList();
        if (refundedItemIds.Count > 0)
        {
            var registrations = await _db.Set<WarrantyRegistration>()
                .Where(w => w.SaleId == sale.Id && refundedItemIds.Contains(w.SaleItemId)
                    && w.WarrantyStatus != WarrantyStatus.Voided)
                .ToListAsync(ct);
            foreach (var wr in registrations)
            {
                wr.Void(refundActorId, now);
            }
        }

        // Only transition Status to Refunded if all lines or whole sale are refunded.
        // A partial refund leaves the overall sale Active per requirements and DDL constraints.
        var isWholeSaleRefund = request.SaleItemIds is null
            || sale.Items.All(i => i.SerialStatus == SerialRegistrationStatus.Voided);
        if (isWholeSaleRefund)
        {
            sale.MarkRefunded();
        }

        if (sale.CustomerId is not null &&
            sale.InvoiceType == InvoiceType.TaxInvoice)
        {
            await _ledgerService.RecordRefundCreditAsync(
                sale.CustomerId.Value,
                sale.Id,
                request.RefundAmount,
                sale.BranchId,
                businessDate,
                ct);

            var customer = await _db.Set<Muhaasib.Domain.Customers.Customer>()
                .FirstAsync(c => c.Id == sale.CustomerId.Value, ct);
            customer.SubtractFromTotalPurchases(request.RefundAmount);
        }

        await _audit.WriteAsync(
            sale.BranchId,
            "sale.refunded",
            "Sale",
            sale.Id.ToString(),
            new
            {
                request.Reason,
                request.RefundAmount,
                IsWholeSaleRefund = isWholeSaleRefund,
                RefundedLineIds = linesToRefund.Select(l => l.Id),
                DamagedLineIds = damagedItemIdSet,
                ReturnBranchId = stockLines.Count > 0 ? stockReturnBranchId : (Guid?)null
            },
            ct);

        await _db.SaveChangesAsync(ct);
    }
}
