using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales;

internal static class SaleAllocationReversalHelper
{
    public static async Task ReverseActiveAllocationsForSaleAsync(
        IAppDbContext db,
        ICustomerLedgerService ledgerService,
        IAuditWriter audit,
        Sale sale,
        DateOnly businessDate,
        DateTimeOffset now,
        Guid? actorUserId,
        string reversalReason,
        CancellationToken ct)
    {
        var saleAllocations = await db.Set<CustomerPaymentAllocation>()
            .Where(a => a.TenantId == sale.TenantId && a.SaleId == sale.Id)
            .ToListAsync(ct);

        if (saleAllocations.Count == 0)
        {
            return;
        }

        var existingReversedIds = await db.Set<CustomerPaymentAllocationReversal>()
            .Where(r => r.TenantId == sale.TenantId && r.SaleId == sale.Id)
            .Select(r => r.CustomerPaymentAllocationId)
            .ToListAsync(ct);
        var reversedSet = existingReversedIds.ToHashSet();

        var boundedReason = reversalReason.Length > CustomerPaymentAllocationReversal.MaxReasonLength
            ? reversalReason[..CustomerPaymentAllocationReversal.MaxReasonLength]
            : reversalReason;

        foreach (var allocation in saleAllocations.Where(a => !reversedSet.Contains(a.Id)))
        {
            var reversal = CustomerPaymentAllocationReversal.Create(
                allocation,
                businessDate,
                boundedReason,
                actorUserId,
                now);
            await db.Set<CustomerPaymentAllocationReversal>().AddAsync(reversal, ct);

            if (allocation.SourceBranchId != allocation.TargetBranchId)
            {
                await ledgerService.RecordPaymentAllocationReversalTransferAsync(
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

            await audit.WriteAsync(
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
                    reason = boundedReason
                },
                ct);
        }
    }
}
