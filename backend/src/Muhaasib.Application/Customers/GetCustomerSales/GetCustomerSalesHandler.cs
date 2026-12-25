using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Sales.Search;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Customers.GetCustomerSales;

public class GetCustomerSalesHandler : IRequestHandler<GetCustomerSalesQuery, PagedResult<SaleSummaryDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetCustomerSalesHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<PagedResult<SaleSummaryDto>> Handle(GetCustomerSalesQuery request, CancellationToken ct)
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

        var query = _db.Set<Sale>()
            .AsNoTracking()
            .Where(s => s.CustomerId == request.CustomerId);

        if (request.BranchId.HasValue)
        {
            query = query.Where(s => s.BranchId == request.BranchId.Value);
        }

        if (request.UnpaidOnly)
        {
            query = query.Where(s =>
                s.Status == SaleStatus.Active
                && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                && (s.GrandTotal - s.AmountPaid - s.ExchangeCreditApplied) > 0m);
        }

        var totalCount = await query.CountAsync(ct);

        var items = await query
            .OrderByDescending(s => s.SaleDate)
            .ThenByDescending(s => s.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(s => new SaleSummaryDto(
                s.Id,
                s.InvoiceNumber,
                s.SaleDate,
                s.CustomerName ?? "",
                s.GrandTotal,
                s.AmountPaid,
                Math.Max(0m, s.GrandTotal - s.AmountPaid - s.ExchangeCreditApplied),
                s.Status,
                s.InvoiceType,
                s.PaymentMode,
                s.BranchId,
                s.DueDate))
            .ToListAsync(ct);

        return new PagedResult<SaleSummaryDto>(items, totalCount, page, pageSize);
    }
}
