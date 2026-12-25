using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Suppliers.GetReturns;

public record SupplierReturnSummaryDto(
    Guid Id,
    Guid BranchId,
    string ReturnNumber,
    DateOnly ReturnDate,
    Guid SupplierId,
    string SupplierName,
    decimal TotalQty,
    decimal TotalAmount,
    string SettlementType,
    string? Reason,
    string? Notes,
    Guid CreatedBy,
    DateTimeOffset CreatedAt);

public record GetSupplierReturnsQuery(
    Guid? SupplierId = null,
    Guid? BranchId = null,
    string? SettlementType = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<SupplierReturnSummaryDto>>, IReadOnlyRequest, IRequiresPermission
{
    public string RequiredPermission => "purchases:manage";
}
