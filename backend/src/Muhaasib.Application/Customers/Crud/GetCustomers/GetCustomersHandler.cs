using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Domain.Customers;

namespace Muhaasib.Application.Customers.Crud.GetCustomers;

public class GetCustomersHandler : IRequestHandler<GetCustomersQuery, PagedResult<CustomerListItemDto>>
{
    private readonly IAppDbContext _db;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IAccessScope _scope;

    public GetCustomersHandler(
        IAppDbContext db,
        ICustomerLedgerService ledgerService,
        IAccessScope scope)
    {
        _db = db;
        _ledgerService = ledgerService;
        _scope = scope;
    }

    public async Task<PagedResult<CustomerListItemDto>> Handle(GetCustomersQuery request, CancellationToken ct)
    {
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : Math.Min(request.PageSize, 100);

        var query = _db.Set<Customer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.TenantId == _scope.TenantId);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            query = _db.SearchCustomers(query, _scope.TenantId, request.Search);
        }

        if (!string.IsNullOrWhiteSpace(request.Label))
        {
            query = _db.FilterCustomersByLabel(query, _scope.TenantId, request.Label);
        }

        var totalCount = await query.CountAsync(ct);

        var customers = await query
            .OrderBy(c => c.Name)
            .ThenBy(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = new List<CustomerListItemDto>(customers.Count);
        foreach (var c in customers)
        {
            var balance = await _ledgerService.GetConsolidatedBalanceAsync(c.Id, ct);
            items.Add(new CustomerListItemDto(
                c.Id,
                c.Name,
                c.Phone,
                c.TotalPurchases,
                balance,
                c.Address,
                c.Labels.ToArray()));
        }

        return new PagedResult<CustomerListItemDto>(items, totalCount, page, pageSize);
    }
}
