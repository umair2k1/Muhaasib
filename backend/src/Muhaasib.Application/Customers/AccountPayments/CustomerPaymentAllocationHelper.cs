using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Customers.AccountPayments;

public sealed record PaymentAllocationLineInput(Guid SaleId, decimal Amount);

public sealed record CustomerPaymentAllocationDto(
    Guid Id,
    Guid AllocationBatchId,
    Guid CustomerAccountPaymentId,
    Guid SaleId,
    string InvoiceNumber,
    Guid SourceBranchId,
    string SourceBranchName,
    Guid TargetBranchId,
    string TargetBranchName,
    decimal Amount,
    string AllocationType,
    DateOnly AllocationDate,
    Guid AllocatedBy,
    string? Notes,
    DateTimeOffset CreatedAt,
    bool IsCrossShop,
    bool IsReversed = false,
    DateTimeOffset? ReversedAt = null,
    string? ReversalReason = null);

public static class CustomerPaymentAllocationHelper
{
    public static void EnsureBranchAccessible(IAccessScope scope, Guid branchId, string errorMessage)
    {
        if (!scope.AllBranches && !scope.BranchIds.Contains(branchId))
        {
            throw new DomainValidationException("forbidden", errorMessage);
        }
    }

    public static async Task<Customer> LoadCustomerOrThrowAsync(IAppDbContext db, IAccessScope scope, Guid customerId, CancellationToken ct)
    {
        return await db.Set<Customer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == scope.TenantId && c.Id == customerId, ct)
            ?? throw new DomainValidationException("customer_not_found", $"Customer '{customerId}' was not found.");
    }

    public static async Task<CustomerAccountPayment> LoadAccountPaymentOrThrowAsync(
        IAppDbContext db,
        IAccessScope scope,
        Guid customerId,
        Guid paymentId,
        CancellationToken ct)
    {
        var payment = await db.Set<CustomerAccountPayment>()
            .FirstOrDefaultAsync(p => p.TenantId == scope.TenantId && p.CustomerId == customerId && p.Id == paymentId, ct)
            ?? throw new DomainValidationException("payment_not_found", $"Account payment '{paymentId}' was not found.");

        EnsureBranchAccessible(scope, payment.BranchId, "You do not have access to the branch that received this payment.");
        return payment;
    }

    public static async Task<Dictionary<Guid, decimal>> GetAllocatedTotalsByPaymentIdsAsync(
        IAppDbContext db,
        Guid tenantId,
        IReadOnlyCollection<Guid> paymentIds,
        CancellationToken ct)
    {
        if (paymentIds.Count == 0) return new Dictionary<Guid, decimal>();

        var gross = await db.Set<CustomerPaymentAllocation>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId && paymentIds.Contains(a.CustomerAccountPaymentId))
            .GroupBy(a => a.CustomerAccountPaymentId)
            .Select(g => new { PaymentId = g.Key, Allocated = g.Sum(a => a.Amount) })
            .ToDictionaryAsync(x => x.PaymentId, x => x.Allocated, ct);

        var reversed = await db.Set<CustomerPaymentAllocationReversal>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId && paymentIds.Contains(r.CustomerAccountPaymentId))
            .GroupBy(r => r.CustomerAccountPaymentId)
            .Select(g => new { PaymentId = g.Key, Reversed = g.Sum(r => r.Amount) })
            .ToDictionaryAsync(x => x.PaymentId, x => x.Reversed, ct);

        return gross.ToDictionary(
            kv => kv.Key,
            kv => Math.Max(0m, kv.Value - reversed.GetValueOrDefault(kv.Key, 0m)));
    }

    public static decimal ComputeRemainingSaleBalance(Sale sale)
        => Math.Max(0m, sale.GrandTotal - sale.AmountPaid - sale.ExchangeCreditApplied);

    public static async Task<IReadOnlyList<CustomerPaymentAllocationDto>> ApplyPlannedAllocationsAsync(
        IAppDbContext db,
        IAccessScope scope,
        ICustomerLedgerService ledgerService,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext,
        IOperationContext? operationContext,
        Guid customerId,
        Guid allocationBatchId,
        string allocationType,
        IReadOnlyDictionary<Guid, CustomerAccountPayment> paymentsById,
        IReadOnlyDictionary<Guid, Sale> salesById,
        IReadOnlyList<PlannedPaymentAllocation> planned,
        string? notes,
        string? idempotencyKey,
        CancellationToken ct)
    {
        if (planned.Count == 0) return Array.Empty<CustomerPaymentAllocationDto>();

        var now = clock.UtcNow;
        var allocationDate = clock.BusinessDate;
        var deviceId = RequestAttribution.ResolveDeviceId(scope, clientContext);
        var normalizedIdem = RequestAttribution.Normalize(idempotencyKey);
        var operationId = RequestAttribution.Normalize(
            RequestAttribution.ResolveOperationId(operationContext, clientContext) ?? idempotencyKey);

        var branchIds = planned
            .SelectMany(p => new[] { p.SourceBranchId, p.TargetBranchId })
            .Distinct()
            .ToList();

        var branchNames = await db.Set<Domain.Tenancy.Branch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == scope.TenantId && branchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        var createdEntities = new List<CustomerPaymentAllocation>(planned.Count);
        var dtos = new List<CustomerPaymentAllocationDto>(planned.Count);

        foreach (var item in planned)
        {
            var payment = paymentsById[item.PaymentId];
            var sale = salesById[item.SaleId];

            var allocation = CustomerPaymentAllocation.Create(
                scope.TenantId,
                customerId,
                payment.Id,
                sale.Id,
                payment.BranchId,
                sale.BranchId,
                allocationBatchId,
                item.Amount,
                allocationType,
                allocationDate,
                scope.UserId,
                notes,
                now,
                deviceId,
                operationId,
                normalizedIdem);

            createdEntities.Add(allocation);
            sale.ApplyPayment(item.Amount);

            if (payment.BranchId != sale.BranchId)
            {
                await ledgerService.RecordPaymentAllocationTransferAsync(
                    customerId,
                    allocation.Id,
                    sale.Id,
                    item.Amount,
                    payment.BranchId,
                    sale.BranchId,
                    allocationDate,
                    now,
                    ct);
            }

            await audit.WriteAsync(
                sale.BranchId,
                "customer.payment_allocated",
                "CustomerPaymentAllocation",
                allocation.Id.ToString(),
                new
                {
                    allocationBatchId,
                    customerId,
                    paymentId = payment.Id,
                    saleId = sale.Id,
                    invoiceNumber = sale.InvoiceNumber,
                    sourceBranchId = payment.BranchId,
                    targetBranchId = sale.BranchId,
                    amount = item.Amount,
                    allocationType,
                    isCrossShop = payment.BranchId != sale.BranchId
                },
                ct);

            dtos.Add(new CustomerPaymentAllocationDto(
                allocation.Id,
                allocation.AllocationBatchId,
                allocation.CustomerAccountPaymentId,
                allocation.SaleId,
                sale.InvoiceNumber,
                allocation.SourceBranchId,
                branchNames.GetValueOrDefault(allocation.SourceBranchId, string.Empty),
                allocation.TargetBranchId,
                branchNames.GetValueOrDefault(allocation.TargetBranchId, string.Empty),
                allocation.Amount,
                allocation.AllocationType,
                allocation.AllocationDate,
                allocation.AllocatedBy,
                allocation.Notes,
                allocation.CreatedAt,
                allocation.SourceBranchId != allocation.TargetBranchId));
        }

        await db.Set<CustomerPaymentAllocation>().AddRangeAsync(createdEntities, ct);
        return dtos;
    }

    public static async Task<List<Sale>> LoadOpenInvoicesForFifoAsync(
        IAppDbContext db,
        IAccessScope scope,
        Guid customerId,
        Guid? branchId,
        CancellationToken ct)
    {
        var query = db.Set<Sale>()
            .Where(s => s.TenantId == scope.TenantId
                && s.CustomerId == customerId
                && s.Status == SaleStatus.Active
                && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                && (s.GrandTotal - s.AmountPaid - s.ExchangeCreditApplied) > 0m);

        if (branchId.HasValue)
        {
            EnsureBranchAccessible(scope, branchId.Value, "You do not have access to the specified branch.");
            query = query.Where(s => s.BranchId == branchId.Value);
        }

        return await query
            .OrderBy(s => s.SaleDate)
            .ThenBy(s => s.CreatedAt)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);
    }

    public static async Task<(IReadOnlyList<PlannedPaymentAllocation> Planned, Dictionary<Guid, Sale> SalesById)> ValidateAndBuildManualPlanAsync(
        IAppDbContext db,
        IAccessScope scope,
        Guid customerId,
        CustomerAccountPayment payment,
        decimal remainingUnallocated,
        IReadOnlyList<PaymentAllocationLineInput> requestedLines,
        CancellationToken ct)
    {
        if (requestedLines.Count == 0)
        {
            throw new DomainValidationException("allocation_lines_required", "At least one allocation line is required.");
        }

        var duplicateSaleIds = requestedLines
            .GroupBy(l => l.SaleId)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        if (duplicateSaleIds.Count > 0)
        {
            throw new DomainValidationException("duplicate_allocation_sale", "Each sale can only appear once in a single allocation request.");
        }

        decimal totalRequested = 0m;
        foreach (var line in requestedLines)
        {
            if (line.Amount <= 0m)
            {
                throw new DomainValidationException("invalid_allocation_amount", "Allocation amount must be greater than zero.");
            }

            if (line.Amount > remainingUnallocated - totalRequested)
            {
                throw new DomainValidationException(
                    "allocation_exceeds_unallocated_balance",
                    $"Total allocation exceeds remaining unallocated payment balance {remainingUnallocated:F2}.");
            }

            totalRequested += line.Amount;
        }

        var saleIds = requestedLines.Select(l => l.SaleId).ToList();
        var sales = await db.Set<Sale>()
            .Where(s => s.TenantId == scope.TenantId && saleIds.Contains(s.Id))
            .ToListAsync(ct);
        var salesById = sales.ToDictionary(s => s.Id);

        var planned = new List<PlannedPaymentAllocation>(requestedLines.Count);
        foreach (var line in requestedLines)
        {
            if (line.Amount <= 0m)
            {
                throw new DomainValidationException("invalid_allocation_amount", "Allocation amount must be greater than zero.");
            }

            if (!salesById.TryGetValue(line.SaleId, out var sale))
            {
                throw new DomainValidationException("sale_not_found", $"Sale '{line.SaleId}' was not found.");
            }

            if (sale.CustomerId != customerId)
            {
                throw new DomainValidationException("allocation_customer_mismatch", $"Sale '{sale.InvoiceNumber}' does not belong to this customer.");
            }

            if (sale.Status != SaleStatus.Active)
            {
                throw new DomainValidationException("sale_not_active", $"Sale '{sale.InvoiceNumber}' is not active and cannot receive payment allocations.");
            }

            if (!InvoiceType.IsCompletedSale(sale.InvoiceType))
            {
                throw new DomainValidationException("allocation_requires_tax_invoice", $"Only active tax invoices can receive payment allocations ('{sale.InvoiceNumber}').");
            }

            var remainingSaleBalance = ComputeRemainingSaleBalance(sale);
            if (line.Amount > remainingSaleBalance)
            {
                throw new DomainValidationException(
                    "payment_exceeds_balance",
                    $"Allocation of {line.Amount:F2} exceeds remaining balance {remainingSaleBalance:F2} on invoice '{sale.InvoiceNumber}'.");
            }

            planned.Add(new PlannedPaymentAllocation(
                payment.Id,
                payment.BranchId,
                sale.Id,
                sale.BranchId,
                line.Amount));
        }

        return (planned, salesById);
    }

    public static void ValidateAttribution(IClientRequestContext? clientContext)
    {
        if (clientContext?.HasOversizedOperationId == true)
        {
            throw new DomainValidationException(
                "invalid_operation_id",
                $"X-Operation-Id must not exceed {RequestAttribution.MaxAttributionLength} characters.");
        }
    }
}
