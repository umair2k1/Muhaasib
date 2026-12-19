using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Sales.Search;

namespace Muhaasib.Application.Customers.GetCustomerSales;

public record GetCustomerSalesQuery(
    Guid CustomerId,
    int Page = 1,
    int PageSize = 50,
    Guid? BranchId = null,
    bool UnpaidOnly = false) : IRequest<PagedResult<SaleSummaryDto>>, IReadOnlyRequest;
