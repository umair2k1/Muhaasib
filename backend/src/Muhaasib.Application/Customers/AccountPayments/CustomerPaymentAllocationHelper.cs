using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.Udhaari;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Customers.AccountPayments;

public sealed record PaymentAllocationLineInput(
    Guid? SaleId = null,
    decimal Amount = 0m,
    Guid? CustomerUdhaariId = null);

public sealed record CustomerPaymentAllocationDto(
    Guid Id,
    Guid AllocationBatchId,
    Guid CustomerAccountPaymentId,
    Guid? SaleId,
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
    string? ReversalReason = null,
    Guid? CustomerUdhaariId = null,
    string? UdhaariNumber = null,
    string TargetType = "Sale");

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
        CancellationToken ct,
        IReadOnlyDictionary<Guid, CustomerUdhaari>? udhaariById = null)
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
            var isUdhaari = item.CustomerUdhaariId.HasValue;
            Sale? sale = null;
            CustomerUdhaari? udhaari = null;
            Guid targetBranchId;
            string invoiceNumber = string.Empty;
            string? udhaariNumber = null;

            if (isUdhaari)
            {
                if (udhaariById is null || !udhaariById.TryGetValue(item.CustomerUdhaariId!.Value, out udhaari))
                {
                    throw new DomainValidationException("udhaari_not_found", $"Udhaari entry '{item.CustomerUdhaariId!.Value}' was not found.");
                }
                targetBranchId = udhaari.BranchId;
                udhaariNumber = udhaari.UdhaariNumber;
            }
            else
            {
                if (!item.SaleId.HasValue || !salesById.TryGetValue(item.SaleId.Value, out sale))
                {
                    throw new DomainValidationException("sale_not_found", $"Sale '{item.SaleId}' was not found.");
                }
                targetBranchId = sale.BranchId;
                invoiceNumber = sale.InvoiceNumber;
            }

            var allocation = CustomerPaymentAllocation.Create(
                scope.TenantId,
                customerId,
                payment.Id,
                sale?.Id,
                payment.BranchId,
                targetBranchId,
                allocationBatchId,
                item.Amount,
                allocationType,
                allocationDate,
                scope.UserId,
                notes,
                now,
                deviceId,
                operationId,
                normalizedIdem,
                udhaari?.Id);

            createdEntities.Add(allocation);
            sale?.ApplyPayment(item.Amount);

            if (payment.BranchId != targetBranchId)
            {
                await ledgerService.RecordPaymentAllocationTransferAsync(
                    customerId,
                    allocation.Id,
                    sale?.Id,
                    item.Amount,
                    payment.BranchId,
                    targetBranchId,
                    allocationDate,
                    now,
                    ct,
                    udhaari?.Id);
            }

            await audit.WriteAsync(
                targetBranchId,
                "customer.payment_allocated",
                "CustomerPaymentAllocation",
                allocation.Id.ToString(),
                new
                {
                    allocationBatchId,
                    customerId,
                    paymentId = payment.Id,
                    saleId = sale?.Id,
                    invoiceNumber = sale?.InvoiceNumber,
                    customerUdhaariId = udhaari?.Id,
                    udhaariNumber,
                    targetType = isUdhaari ? "Udhaari" : "Sale",
                    sourceBranchId = payment.BranchId,
                    targetBranchId,
                    amount = item.Amount,
                    allocationType,
                    isCrossShop = payment.BranchId != targetBranchId
                },
                ct);

            dtos.Add(new CustomerPaymentAllocationDto(
                allocation.Id,
                allocation.AllocationBatchId,
                allocation.CustomerAccountPaymentId,
                allocation.SaleId,
                invoiceNumber,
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
                allocation.SourceBranchId != allocation.TargetBranchId,
                CustomerUdhaariId: allocation.CustomerUdhaariId,
                UdhaariNumber: udhaariNumber,
                TargetType: isUdhaari ? "Udhaari" : "Sale"));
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

    public static async Task<List<(CustomerUdhaari Udhaari, decimal Remaining)>> LoadOpenUdhaariForFifoAsync(
        IAppDbContext db,
        IAccessScope scope,
        Guid customerId,
        Guid? branchId,
        CancellationToken ct)
    {
        var reversedIds = db.Set<CustomerUdhaariReversal>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.TenantId == scope.TenantId && r.CustomerId == customerId)
            .Select(r => r.CustomerUdhaariId);

        var query = db.Set<CustomerUdhaari>()
            .AsNoTracking()
            .Where(u => u.TenantId == scope.TenantId
                && u.CustomerId == customerId
                && !reversedIds.Contains(u.Id));

        if (branchId.HasValue)
        {
            EnsureBranchAccessible(scope, branchId.Value, "You do not have access to the specified branch.");
            query = query.Where(u => u.BranchId == branchId.Value);
        }
        else if (!scope.AllBranches)
        {
            query = query.Where(u => scope.BranchIds.Contains(u.BranchId));
        }

        var items = await query
            .OrderBy(u => u.EntryDate)
            .ThenBy(u => u.CreatedAt)
            .ThenBy(u => u.Id)
            .ToListAsync(ct);

        if (items.Count == 0)
            return new List<(CustomerUdhaari, decimal)>();

        var allocatedMap = await CustomerUdhaariPostingService.GetAllocatedTotalsByUdhaariIdsAsync(
            db, scope.TenantId, items.Select(i => i.Id).ToList(), ct);

        return items
            .Select(u => (Udhaari: u, Remaining: Math.Max(0m, u.Amount - allocatedMap.GetValueOrDefault(u.Id, 0m))))
            .Where(x => x.Remaining > 0m)
            .ToList();
    }

    public static async Task<IReadOnlyList<OpenReceivableForAllocation>> BuildFifoReceivablesAsync(
        IAppDbContext db,
        IAccessScope scope,
        IReadOnlyList<Sale> openInvoices,
        IReadOnlyList<(CustomerUdhaari Udhaari, decimal Remaining)> openUdhaari,
        CancellationToken ct)
    {
        var tzId = await db.Set<Domain.Tenancy.Tenant>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Id == scope.TenantId)
            .Select(t => t.Timezone)
            .FirstOrDefaultAsync(ct) ?? "Asia/Kolkata";

        TimeZoneInfo tz;
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById(tzId);
        }
        catch (TimeZoneNotFoundException)
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        }

        var targets = new List<OpenReceivableForAllocation>(openInvoices.Count + openUdhaari.Count);
        foreach (var s in openInvoices)
        {
            var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s.SaleDate, tz).DateTime);
            targets.Add(new OpenReceivableForAllocation(
                s.Id, IsUdhaari: false, s.BranchId, localDate, s.CreatedAt, ComputeRemainingSaleBalance(s), OrderingInstant: s.SaleDate));
        }

        foreach (var (u, remaining) in openUdhaari)
        {
            targets.Add(new OpenReceivableForAllocation(
                u.Id, IsUdhaari: true, u.BranchId, u.EntryDate, u.CreatedAt, remaining, OrderingInstant: u.CreatedAt));
        }

        return targets;
    }

    public static async Task<(
        IReadOnlyList<PlannedPaymentAllocation> Planned,
        Dictionary<Guid, Sale> SalesById,
        Dictionary<Guid, CustomerUdhaari> UdhaariById)> ValidateAndBuildManualPlanAsync(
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

        foreach (var line in requestedLines)
        {
            if (line.SaleId == Guid.Empty)
                throw new DomainValidationException("sale_not_found", "Sale ID cannot be empty.");
            if (line.CustomerUdhaariId == Guid.Empty)
                throw new DomainValidationException("udhaari_not_found", "Udhaari ID cannot be empty.");
            if (line.SaleId.HasValue == line.CustomerUdhaariId.HasValue)
                throw new DomainValidationException("invalid_allocation_target", "Each allocation line must specify either SaleId or CustomerUdhaariId, not both or neither.");
        }

        var duplicateSaleIds = requestedLines
            .Where(l => l.SaleId.HasValue)
            .GroupBy(l => l.SaleId!.Value)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        if (duplicateSaleIds.Count > 0)
        {
            throw new DomainValidationException("duplicate_allocation_sale", "Each sale can only appear once in a single allocation request.");
        }

        var duplicateUdhaariIds = requestedLines
            .Where(l => l.CustomerUdhaariId.HasValue)
            .GroupBy(l => l.CustomerUdhaariId!.Value)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        if (duplicateUdhaariIds.Count > 0)
        {
            throw new DomainValidationException("duplicate_allocation_udhaari", "Each udhaari entry can only appear once in a single allocation request.");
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

        var saleIds = requestedLines.Where(l => l.SaleId.HasValue).Select(l => l.SaleId!.Value).ToList();
        var udhaariIds = requestedLines.Where(l => l.CustomerUdhaariId.HasValue).Select(l => l.CustomerUdhaariId!.Value).ToList();

        var sales = saleIds.Count == 0
            ? new List<Sale>()
            : await db.Set<Sale>()
                .Where(s => s.TenantId == scope.TenantId && saleIds.Contains(s.Id))
                .ToListAsync(ct);
        var salesById = sales.ToDictionary(s => s.Id);

        var udhaariRows = udhaariIds.Count == 0
            ? new List<CustomerUdhaari>()
            : await db.Set<CustomerUdhaari>()
                .AsNoTracking()
                .Where(u => u.TenantId == scope.TenantId && udhaariIds.Contains(u.Id))
                .ToListAsync(ct);
        var udhaariById = udhaariRows.ToDictionary(u => u.Id);

        var reversedUdhaariIds = udhaariIds.Count == 0
            ? new HashSet<Guid>()
            : (await db.Set<CustomerUdhaariReversal>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.TenantId == scope.TenantId && udhaariIds.Contains(r.CustomerUdhaariId))
                .Select(r => r.CustomerUdhaariId)
                .ToListAsync(ct)).ToHashSet();

        var udhaariAllocatedMap = await CustomerUdhaariPostingService.GetAllocatedTotalsByUdhaariIdsAsync(
            db, scope.TenantId, udhaariIds, ct);

        var planned = new List<PlannedPaymentAllocation>(requestedLines.Count);
        foreach (var line in requestedLines)
        {
            if (line.SaleId.HasValue)
            {
                if (!salesById.TryGetValue(line.SaleId.Value, out var sale))
                {
                    throw new DomainValidationException("sale_not_found", $"Sale '{line.SaleId.Value}' was not found.");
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
            else
            {
                var uId = line.CustomerUdhaariId!.Value;
                if (!udhaariById.TryGetValue(uId, out var udhaari))
                {
                    throw new DomainValidationException("udhaari_not_found", $"Udhaari entry '{uId}' was not found.");
                }

                if (udhaari.CustomerId != customerId)
                {
                    throw new DomainValidationException("allocation_customer_mismatch", $"Udhaari '{udhaari.UdhaariNumber}' does not belong to this customer.");
                }

                if (reversedUdhaariIds.Contains(uId))
                {
                    throw new DomainValidationException("udhaari_already_reversed", $"Udhaari '{udhaari.UdhaariNumber}' has been reversed and cannot receive payment allocations.");
                }

                var remainingUdhaariBalance = Math.Max(0m, udhaari.Amount - udhaariAllocatedMap.GetValueOrDefault(uId, 0m));
                if (line.Amount > remainingUdhaariBalance)
                {
                    throw new DomainValidationException(
                        "payment_exceeds_balance",
                        $"Allocation of {line.Amount:F2} exceeds remaining balance {remainingUdhaariBalance:F2} on udhaari '{udhaari.UdhaariNumber}'.");
                }

                planned.Add(new PlannedPaymentAllocation(
                    payment.Id,
                    payment.BranchId,
                    null,
                    udhaari.BranchId,
                    line.Amount,
                    udhaari.Id));
            }
        }

        return (planned, salesById, udhaariById);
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
