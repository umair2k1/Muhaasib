using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;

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
        await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope?.TenantId ?? sale.TenantId, sale.BranchId, businessDate, ct);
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

        // Release any unreversed account-payment allocations linked to this voided invoice
        // via append-only reversals so the original payment's reusable balance is never stranded.
        var saleAllocations = await _db.Set<Muhaasib.Domain.Customers.CustomerPaymentAllocation>()
            .Where(a => a.SaleId == sale.Id)
            .ToListAsync(ct);

        if (saleAllocations.Count > 0)
        {
            var existingReversedIds = await _db.Set<Muhaasib.Domain.Customers.CustomerPaymentAllocationReversal>()
                .Where(r => r.SaleId == sale.Id)
                .Select(r => r.CustomerPaymentAllocationId)
                .ToListAsync(ct);
            var reversedSet = existingReversedIds.ToHashSet();

            var reversalReason = string.IsNullOrWhiteSpace(request.Reason)
                ? $"Invoice {sale.InvoiceNumber} voided"
                : $"Invoice {sale.InvoiceNumber} voided: {request.Reason.Trim()}";
            if (reversalReason.Length > Muhaasib.Domain.Customers.CustomerPaymentAllocationReversal.MaxReasonLength)
            {
                reversalReason = reversalReason[..Muhaasib.Domain.Customers.CustomerPaymentAllocationReversal.MaxReasonLength];
            }

            foreach (var allocation in saleAllocations.Where(a => !reversedSet.Contains(a.Id)))
            {
                var reversal = Muhaasib.Domain.Customers.CustomerPaymentAllocationReversal.Create(
                    allocation,
                    businessDate,
                    reversalReason,
                    voidActorId,
                    now);
                await _db.Set<Muhaasib.Domain.Customers.CustomerPaymentAllocationReversal>().AddAsync(reversal, ct);

                if (allocation.SourceBranchId != allocation.TargetBranchId)
                {
                    await _ledgerService.RecordPaymentAllocationReversalTransferAsync(
                        allocation.CustomerId,
                        reversal.Id,
                        allocation.SaleId,
                        allocation.Amount,
                        allocation.SourceBranchId,
                        allocation.TargetBranchId,
                        businessDate,
                        now,
                        ct);
                }

                await _audit.WriteAsync(
                    sale.BranchId,
                    "customer.payment_allocation_reversed",
                    "CustomerPaymentAllocationReversal",
                    reversal.Id.ToString(),
                    new
                    {
                        allocationId = allocation.Id,
                        paymentId = allocation.CustomerAccountPaymentId,
                        saleId = sale.Id,
                        amount = allocation.Amount,
                        sourceBranchId = allocation.SourceBranchId,
                        targetBranchId = allocation.TargetBranchId,
                        reason = reversalReason
                    },
                    ct);
            }
        }

        // Restore any unreversed customer savings redemptions linked to this voided sale
        if (_scope is { IsAuthenticated: true })
        {
            var redemptionEntries = await _db.Set<CustomerSavingsLedgerEntry>()
                .IgnoreQueryFilters()
                .Where(e => e.TenantId == sale.TenantId
                    && e.SaleId == sale.Id
                    && e.EntryType == SavingsLedgerEntryType.Redemption)
                .ToListAsync(ct);

            if (redemptionEntries.Count > 0)
            {
                var redemptionIds = redemptionEntries.Select(e => e.Id).ToList();
                var alreadyReversed = (await _db.Set<CustomerSavingsLedgerEntry>()
                    .IgnoreQueryFilters()
                    .Where(e => e.TenantId == sale.TenantId
                        && e.ReversedEntryId != null
                        && redemptionIds.Contains(e.ReversedEntryId.Value))
                    .Select(e => e.ReversedEntryId!.Value)
                    .ToListAsync(ct)).ToHashSet();

                foreach (var redemption in redemptionEntries.Where(r => !alreadyReversed.Contains(r.Id)))
                {
                    var reversal = CustomerSavingsLedgerEntry.CreateRedemptionReversal(
                        sale.TenantId,
                        redemption.SavingsAccountId,
                        redemption.CustomerId,
                        sale.BranchId,
                        sale.Id,
                        redemption.Id,
                        redemption.Debit,
                        businessDate,
                        sale.InvoiceNumber,
                        $"Savings redemption reversed on void of {sale.InvoiceNumber}",
                        _scope.UserId,
                        deviceId: null,
                        operationId: null,
                        now);
                    await _db.Set<CustomerSavingsLedgerEntry>().AddAsync(reversal, ct);

                    // Compensate the savings-funded payment credit in customer_ledger_entries so restoring
                    // savings liability never accidentally reduces the customer's existing udhaar balance.
                    if (sale.CustomerId is not null && InvoiceType.IsCompletedSale(sale.InvoiceType))
                    {
                        var compensatingDebit = Muhaasib.Domain.Customers.CustomerLedgerEntry.CreateDebit(
                            sale.TenantId,
                            sale.CustomerId.Value,
                            sale.Id,
                            Muhaasib.Domain.Customers.CustomerLedgerEntryType.SavingsRedemptionReversal,
                            reversal.Credit,
                            sale.BranchId,
                            businessDate,
                            reversal.Id.ToString(),
                            now);
                        await _db.Set<Muhaasib.Domain.Customers.CustomerLedgerEntry>().AddAsync(compensatingDebit, ct);
                    }

                    await _audit.WriteAsync(
                        sale.BranchId,
                        "savings.redemption_reversed",
                        "CustomerSavingsLedgerEntry",
                        reversal.Id.ToString(),
                        new
                        {
                            saleId = sale.Id,
                            invoiceNumber = sale.InvoiceNumber,
                            reversedEntryId = redemption.Id,
                            amount = reversal.Credit
                        },
                        ct);
                }
            }
        }

        if (sale.CustomerId is not null &&
            InvoiceType.IsCompletedSale(sale.InvoiceType) &&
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
