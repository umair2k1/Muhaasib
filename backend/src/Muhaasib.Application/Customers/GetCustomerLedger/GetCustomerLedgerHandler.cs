using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Customers.GetCustomerLedger;

public class GetCustomerLedgerHandler : IRequestHandler<GetCustomerLedgerQuery, PagedResult<CustomerLedgerEntryDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetCustomerLedgerHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<PagedResult<CustomerLedgerEntryDto>> Handle(GetCustomerLedgerQuery request, CancellationToken ct)
    {
        var customerExists = await _db.Set<Customer>().IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(c => c.TenantId == _scope.TenantId && c.Id == request.CustomerId, ct);

        if (!customerExists)
        {
            throw new DomainValidationException("customer_not_found", $"Customer '{request.CustomerId}' was not found.");
        }

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : Math.Min(request.PageSize, 100);

        // Branch-scoped detail query per Decision 4 / P-506 two-query pattern.
        // Uses standard query filters (IAccessScope branch filtering).
        var baseQuery = _db.Set<CustomerLedgerEntry>()
            .AsNoTracking()
            .Where(e => e.CustomerId == request.CustomerId);

        if (request.BranchId.HasValue)
        {
            baseQuery = baseQuery.Where(e => e.BranchId == request.BranchId.Value);
        }

        var totalCount = await baseQuery.CountAsync(ct);

        var query = from e in baseQuery
                    join b in _db.Set<Branch>().AsNoTracking() on e.BranchId equals b.Id into branchJoin
                    from b in branchJoin.DefaultIfEmpty()
                    join u in _db.Set<CustomerUdhaari>().AsNoTracking() on e.CustomerUdhaariId equals (Guid?)u.Id into udhaariJoin
                    from u in udhaariJoin.DefaultIfEmpty()
                    orderby e.EntryDate descending, e.Id descending
                    select new
                    {
                        e.Id,
                        e.EntryType,
                        e.Debit,
                        e.Credit,
                        e.BranchId,
                        BranchName = b != null ? b.Name : null,
                        e.EntryDate,
                        e.RefId,
                        e.SaleId,
                        e.CreatedAt,
                        e.CustomerUdhaariId,
                        UdhaariType = u != null ? u.UdhaariType : null,
                        UdhaariNumber = u != null ? u.UdhaariNumber : null
                    };

        var rows = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var udhaariIds = rows
            .Where(r => r.CustomerUdhaariId.HasValue)
            .Select(r => r.CustomerUdhaariId!.Value)
            .Distinct()
            .ToList();

        var reversedSet = udhaariIds.Count == 0
            ? new HashSet<Guid>()
            : (await _db.Set<CustomerUdhaariReversal>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.TenantId == _scope.TenantId && udhaariIds.Contains(r.CustomerUdhaariId))
                .Select(r => r.CustomerUdhaariId)
                .ToListAsync(ct)).ToHashSet();

        var items = rows.Select(r => new CustomerLedgerEntryDto(
            r.Id,
            r.EntryType,
            r.Debit,
            r.Credit,
            r.BranchId,
            r.BranchName,
            r.EntryDate,
            r.RefId,
            r.SaleId,
            r.CreatedAt,
            r.CustomerUdhaariId,
            r.UdhaariType,
            r.UdhaariNumber,
            r.CustomerUdhaariId.HasValue && reversedSet.Contains(r.CustomerUdhaariId.Value)))
            .ToList();

        return new PagedResult<CustomerLedgerEntryDto>(items, totalCount, page, pageSize);
    }
}
