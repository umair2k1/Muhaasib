using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.CreditNotes;

internal static class LinkedSaleRefundExecutor
{
    public static async Task<CreditNote> ExecuteAsync(
        IAppDbContext db,
        IInventoryStockService stockService,
        ICustomerLedgerService ledgerService,
        IInvoiceSequenceAllocator sequenceAllocator,
        IAuditWriter audit,
        IBusinessClock clock,
        IAccessScope? scope,
        Guid saleId,
        IReadOnlyList<Guid>? saleItemIds,
        IReadOnlyList<Guid>? damagedSaleItemIds,
        Guid? returnBranchId,
        decimal? requestedRefundAmount,
        string reason,
        string? deviceId,
        string? operationId,
        CancellationToken ct)
    {
        var sale = await db.Set<Sale>().Include(s => s.Items)
            .FirstOrDefaultAsync(s => s.Id == saleId, ct)
            ?? throw new DomainValidationException("sale_not_found", "Sale not found.");

        if (sale.Status != SaleStatus.Active)
        {
            throw new DomainValidationException("sale_not_active", "Only an Active sale can be refunded.");
        }

        if (!InvoiceType.IsCompletedSale(sale.InvoiceType))
        {
            throw new DomainValidationException(
                "credit_note_requires_completed_sale",
                "Credit notes can only be issued against completed sales (Tax Invoice, Bill of Supply, or Cash Memo).");
        }

        var linesToRefund = saleItemIds is null
            ? sale.Items.Where(i => i.SerialStatus != SerialRegistrationStatus.Voided).ToList()
            : sale.Items.Where(i => saleItemIds.Contains(i.Id)).ToList();

        if (linesToRefund.Count == 0)
        {
            throw new DomainValidationException("no_lines_to_refund", "No matching sale lines found to refund.");
        }

        if (saleItemIds is not null)
        {
            var distinctRequested = saleItemIds.Distinct().Count();
            if (linesToRefund.Count != distinctRequested)
            {
                throw new DomainValidationException("no_lines_to_refund", "One or more sale item IDs were not found on the original sale.");
            }
        }

        foreach (var item in linesToRefund)
        {
            if (item.SerialStatus == SerialRegistrationStatus.Voided)
            {
                throw new DomainValidationException("sale_item_already_refunded",
                    $"Sale item '{item.ItemName}' has already been refunded or voided.");
            }
        }

        var damagedItemIdSet = damagedSaleItemIds is { Count: > 0 }
            ? damagedSaleItemIds.ToHashSet()
            : new HashSet<Guid>();
        if (damagedItemIdSet.Count > 0)
        {
            var refundedLineIdSet = linesToRefund.Select(l => l.Id).ToHashSet();
            if (damagedItemIdSet.Any(id => !refundedLineIdSet.Contains(id)))
            {
                throw new DomainValidationException(
                    "invalid_damaged_sale_item",
                    "Damaged sale item IDs must be included in the refunded sale lines.");
            }
        }

        var previouslyExchanged = await db.Set<SaleExchange>()
            .AsNoTracking()
            .Where(e => e.OriginalSaleId == sale.Id)
            .SumAsync(e => (decimal?)e.ReturnAmount, ct) ?? 0m;
        var previouslyCreditedWithoutExchange = await db.Set<CreditNote>()
            .AsNoTracking()
            .Where(cn => cn.TenantId == sale.TenantId && cn.OriginalSaleId == sale.Id && cn.SaleExchangeId == null)
            .SumAsync(cn => (decimal?)cn.GrandTotal, ct) ?? 0m;
        var previouslyCredited = previouslyExchanged + previouslyCreditedWithoutExchange;
        var remainingCreditable = Math.Max(0m, sale.GrandTotal - previouslyCredited);

        decimal refundAmount;
        if (requestedRefundAmount.HasValue)
        {
            refundAmount = requestedRefundAmount.Value;
        }
        else
        {
            var isFinalRemaining = sale.Items
                .Where(i => !linesToRefund.Any(r => r.Id == i.Id))
                .All(i => i.SerialStatus == SerialRegistrationStatus.Voided);
            if (isFinalRemaining)
            {
                refundAmount = remainingCreditable;
            }
            else
            {
                var allGross = sale.Items.Sum(i => i.Taxable + i.Cgst + i.Sgst + i.Igst);
                var returnedGross = linesToRefund.Sum(i => i.Taxable + i.Cgst + i.Sgst + i.Igst);
                refundAmount = allGross > 0m
                    ? Muhaasib.Domain.Common.Money.Round2(sale.GrandTotal * (returnedGross / allGross))
                    : 0m;
            }
        }

        if (refundAmount <= 0m || refundAmount > sale.GrandTotal || (previouslyCredited > 0m && refundAmount > remainingCreditable))
        {
            throw new DomainValidationException(
                "invalid_refund_amount",
                "Refund amount must be positive and not exceed the remaining refundable amount on the sale.");
        }

        var stockLines = linesToRefund.Where(i => i.ProductId.HasValue).ToList();
        var stockReturnBranchId = await SaleReturnStockHelper.ResolveAndValidateReturnBranchAsync(
            db, sale, returnBranchId, stockLines.Count > 0, ct);

        var businessDate = clock.BusinessDate;
        var now = clock.UtcNow;
        var tenantId = scope?.TenantId ?? sale.TenantId;
        await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(db, tenantId, sale.BranchId, businessDate, ct);
        var refundActorId = scope is { IsAuthenticated: true } ? scope.UserId : (Guid?)null;
        var initializedProductIds = new HashSet<Guid>();

        foreach (var item in stockLines)
        {
            var isDamaged = damagedItemIdSet.Contains(item.Id);
            await SaleReturnStockHelper.RestoreItemStockAsync(
                db,
                stockService,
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
            var registrations = await db.Set<WarrantyRegistration>()
                .Where(w => w.SaleId == sale.Id && refundedItemIds.Contains(w.SaleItemId)
                    && w.WarrantyStatus != WarrantyStatus.Voided)
                .ToListAsync(ct);
            foreach (var wr in registrations)
            {
                wr.Void(refundActorId, now);
            }
        }

        var isWholeSaleRefund = saleItemIds is null
            || sale.Items.All(i => i.SerialStatus == SerialRegistrationStatus.Voided);
        if (isWholeSaleRefund)
        {
            sale.MarkRefunded();

            var reversalReason = string.IsNullOrWhiteSpace(reason)
                ? $"Invoice {sale.InvoiceNumber} refunded"
                : $"Invoice {sale.InvoiceNumber} refunded: {reason.Trim()}";
            await SaleAllocationReversalHelper.ReverseActiveAllocationsForSaleAsync(
                db, ledgerService, audit, sale, businessDate, now, refundActorId, reversalReason, ct);
        }

        var creditNote = await CreditNoteTaxAllocator.IssueLinkedCreditNoteAsync(
            db,
            sequenceAllocator,
            tenantId,
            sale.BranchId,
            sale,
            linesToRefund,
            damagedItemIdSet,
            refundAmount,
            reason,
            refundActorId ?? sale.CreatedBy,
            businessDate,
            now,
            ct,
            deviceId: deviceId,
            operationId: operationId);

        if (sale.CustomerId is not null && InvoiceType.IsCompletedSale(sale.InvoiceType))
        {
            await ledgerService.RecordRefundCreditAsync(
                sale.CustomerId.Value,
                sale.Id,
                refundAmount,
                sale.BranchId,
                businessDate,
                ct);

            var customer = await db.Set<Customer>()
                .FirstAsync(c => c.Id == sale.CustomerId.Value, ct);
            customer.SubtractFromTotalPurchases(refundAmount);
        }

        await audit.WriteAsync(
            sale.BranchId,
            "sale.refunded",
            "Sale",
            sale.Id.ToString(),
            new
            {
                Reason = reason,
                RefundAmount = refundAmount,
                CreditNoteId = creditNote.Id,
                CreditNoteNumber = creditNote.CreditNoteNumber,
                IsWholeSaleRefund = isWholeSaleRefund,
                RefundedLineIds = linesToRefund.Select(l => l.Id),
                DamagedLineIds = damagedItemIdSet,
                ReturnBranchId = stockLines.Count > 0 ? stockReturnBranchId : (Guid?)null
            },
            ct);

        return creditNote;
    }
}
