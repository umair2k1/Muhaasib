using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Customers.AccountPayments.GetCustomerAccountPayments;

public class GetCustomerAccountPaymentsHandler
    : IRequestHandler<GetCustomerAccountPaymentsQuery, CustomerPaymentsOverviewDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetCustomerAccountPaymentsHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<CustomerPaymentsOverviewDto> Handle(
        GetCustomerAccountPaymentsQuery request,
        CancellationToken ct)
    {
        await CustomerPaymentAllocationHelper.LoadCustomerOrThrowAsync(_db, _scope, request.CustomerId, ct);

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : Math.Min(request.PageSize, 100);

        var baseQuery = _db.Set<CustomerAccountPayment>()
            .AsNoTracking()
            .Where(p => p.TenantId == _scope.TenantId && p.CustomerId == request.CustomerId);

        if (request.BranchId.HasValue)
        {
            CustomerPaymentAllocationHelper.EnsureBranchAccessible(
                _scope, request.BranchId.Value, "You do not have access to view payments for the specified branch.");
            baseQuery = baseQuery.Where(p => p.BranchId == request.BranchId.Value);
        }
        else if (!_scope.AllBranches)
        {
            baseQuery = baseQuery.Where(p => _scope.BranchIds.Contains(p.BranchId));
        }

        var payments = await baseQuery
            .OrderByDescending(p => p.PaymentDate)
            .ThenByDescending(p => p.CreatedAt)
            .ThenByDescending(p => p.Id)
            .ToListAsync(ct);

        var paymentIds = payments.Select(p => p.Id).ToList();
        var allocations = paymentIds.Count == 0
            ? new List<CustomerPaymentAllocation>()
            : await _db.Set<CustomerPaymentAllocation>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => a.TenantId == _scope.TenantId && paymentIds.Contains(a.CustomerAccountPaymentId))
                .OrderBy(a => a.CreatedAt)
                .ThenBy(a => a.Id)
                .ToListAsync(ct);

        var branchIds = payments.Select(p => p.BranchId)
            .Concat(allocations.SelectMany(a => new[] { a.SourceBranchId, a.TargetBranchId }))
            .Distinct()
            .ToList();

        var branchNames = branchIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Set<Branch>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(b => b.TenantId == _scope.TenantId && branchIds.Contains(b.Id))
                .ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        var allocationIds = allocations.Select(a => a.Id).ToList();
        var reversalsByAllocationId = allocationIds.Count == 0
            ? new Dictionary<Guid, CustomerPaymentAllocationReversal>()
            : await _db.Set<CustomerPaymentAllocationReversal>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.TenantId == _scope.TenantId && allocationIds.Contains(r.CustomerPaymentAllocationId))
                .ToDictionaryAsync(r => r.CustomerPaymentAllocationId, ct);

        var saleIds = allocations.Where(a => a.SaleId.HasValue).Select(a => a.SaleId!.Value).Distinct().ToList();
        var udhaariIds = allocations.Where(a => a.CustomerUdhaariId.HasValue).Select(a => a.CustomerUdhaariId!.Value).Distinct().ToList();
        // Respect caller's branch scope when exposing linked target invoice / udhaari numbers.
        var invoiceNumbers = saleIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Set<Sale>()
                .AsNoTracking()
                .Where(s => s.TenantId == _scope.TenantId && saleIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, s => s.InvoiceNumber, ct);

        var udhaariNumbers = udhaariIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Set<CustomerUdhaari>()
                .AsNoTracking()
                .Where(u => u.TenantId == _scope.TenantId && udhaariIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.UdhaariNumber, ct);

        var allocsByPayment = allocations
            .GroupBy(a => a.CustomerAccountPaymentId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<CustomerPaymentAllocationDto>)g.Select(a =>
                {
                    var reversal = reversalsByAllocationId.GetValueOrDefault(a.Id);
                    var canSeeTarget = _scope.AllBranches || _scope.BranchIds.Contains(a.TargetBranchId);
                    var isUdhaari = a.CustomerUdhaariId.HasValue;
                    return new CustomerPaymentAllocationDto(
                        a.Id,
                        a.AllocationBatchId,
                        a.CustomerAccountPaymentId,
                        a.SaleId,
                        !isUdhaari && canSeeTarget && a.SaleId.HasValue ? invoiceNumbers.GetValueOrDefault(a.SaleId.Value, string.Empty) : string.Empty,
                        a.SourceBranchId,
                        branchNames.GetValueOrDefault(a.SourceBranchId, string.Empty),
                        a.TargetBranchId,
                        branchNames.GetValueOrDefault(a.TargetBranchId, string.Empty),
                        a.Amount,
                        a.AllocationType,
                        a.AllocationDate,
                        a.AllocatedBy,
                        a.Notes,
                        a.CreatedAt,
                        a.SourceBranchId != a.TargetBranchId,
                        reversal is not null,
                        reversal?.CreatedAt,
                        reversal?.Reason,
                        CustomerUdhaariId: a.CustomerUdhaariId,
                        UdhaariNumber: isUdhaari && canSeeTarget && a.CustomerUdhaariId.HasValue ? udhaariNumbers.GetValueOrDefault(a.CustomerUdhaariId.Value, string.Empty) : null,
                        TargetType: isUdhaari ? "Udhaari" : "Sale");
                }).ToList());

        var mappedAll = payments.Select(p =>
        {
            var paymentAllocs = allocsByPayment.GetValueOrDefault(p.Id, Array.Empty<CustomerPaymentAllocationDto>());
            var allocated = paymentAllocs.Where(a => !a.IsReversed).Sum(a => a.Amount);
            return new CustomerAccountPaymentDto(
                p.Id,
                p.CustomerId,
                p.BranchId,
                branchNames.GetValueOrDefault(p.BranchId, string.Empty),
                p.Amount,
                allocated,
                Math.Max(0m, p.Amount - allocated),
                p.PaymentMode,
                p.PaymentDate,
                p.Reference,
                p.Notes,
                p.ReceivedBy,
                p.CreatedAt,
                paymentAllocs);
        }).ToList();

        var totalAccountPayments = mappedAll.Sum(p => p.Amount);
        var totalAllocated = mappedAll.Sum(p => p.AllocatedAmount);
        var totalUnallocated = mappedAll.Sum(p => p.UnallocatedAmount);

        var filtered = request.UnallocatedOnly
            ? mappedAll.Where(p => p.UnallocatedAmount > 0m).ToList()
            : mappedAll;

        var totalCount = filtered.Count;
        var pageItems = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return new CustomerPaymentsOverviewDto(
            request.CustomerId,
            totalAccountPayments,
            totalAllocated,
            totalUnallocated,
            new PagedResult<CustomerAccountPaymentDto>(pageItems, totalCount, page, pageSize));
    }
}
