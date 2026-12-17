using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Sales.Warranties.GetWarrantyRegistrations;

public record GetWarrantyRegistrationsQuery(
    string? SerialStatus = null,
    string? WarrantyStatus = null,
    Guid? BranchId = null,
    Guid? CustomerId = null,
    Guid? SaleId = null,
    string? Search = null,
    bool MissingSerialsOnly = false,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<WarrantyRegistrationDto>>, IRepeatableReadRequest;
