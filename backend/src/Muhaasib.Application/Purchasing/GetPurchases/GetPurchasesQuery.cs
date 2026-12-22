using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Purchasing.GetPurchases;

public record GetPurchasesQuery(
    Guid? ProductId = null,
    Guid? BranchId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    string? DocumentClassification = null,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<PurchaseDto>>, IReadOnlyRequest;
