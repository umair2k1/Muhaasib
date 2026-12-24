using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Suppliers.GetReturns;

public class GetSupplierReturnsHandler : IRequestHandler<GetSupplierReturnsQuery, PagedResult<SupplierReturnSummaryDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetSupplierReturnsHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<PagedResult<SupplierReturnSummaryDto>> Handle(GetSupplierReturnsQuery request, CancellationToken ct)
    {
        if (request.BranchId.HasValue && !_scope.HasBranchAccess(request.BranchId.Value))
        {
            throw new DomainException("forbidden", "You do not have access to this branch.");
        }

        var query = _db.Set<SupplierReturn>().AsNoTracking();

        if (request.SupplierId.HasValue)
        {
            query = query.Where(r => r.SupplierId == request.SupplierId.Value);
        }

        if (request.BranchId.HasValue)
        {
            query = query.Where(r => r.BranchId == request.BranchId.Value);
        }
        else if (!_scope.AllBranches)
        {
            var allowedBranches = _scope.BranchIds;
            query = query.Where(r => allowedBranches.Contains(r.BranchId));
        }

        if (!string.IsNullOrWhiteSpace(request.SettlementType))
        {
            var trimmed = request.SettlementType.Trim();
            if (!SettlementType.IsValid(trimmed))
            {
                throw new DomainValidationException("invalid_settlement_type", $"Unknown settlement type '{trimmed}'.");
            }
            query = query.Where(r => r.SettlementType == trimmed);
        }

        if (request.FromDate.HasValue)
        {
            query = query.Where(r => r.ReturnDate >= request.FromDate.Value);
        }

        if (request.ToDate.HasValue)
        {
            query = query.Where(r => r.ReturnDate <= request.ToDate.Value);
        }

        var totalCount = await query.CountAsync(ct);
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : Math.Min(request.PageSize, 100);

        if (totalCount == 0 || (page - 1) * pageSize >= totalCount)
        {
            return new PagedResult<SupplierReturnSummaryDto>(
                Array.Empty<SupplierReturnSummaryDto>(), totalCount, page, pageSize);
        }

        var items = await (
            from r in query
            join s in _db.Set<Supplier>().AsNoTracking() on r.SupplierId equals s.Id into supplierGroup
            from s in supplierGroup.DefaultIfEmpty()
            orderby r.ReturnDate descending, r.CreatedAt descending, r.Id descending
            select new SupplierReturnSummaryDto(
                r.Id,
                r.BranchId,
                r.ReturnNumber,
                r.ReturnDate,
                r.SupplierId,
                s != null ? s.Name : "Supplier",
                r.TotalQty,
                r.TotalAmount,
                r.SettlementType,
                r.Reason,
                r.Notes,
                r.CreatedBy,
                r.CreatedAt)
        )
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<SupplierReturnSummaryDto>(items, totalCount, page, pageSize);
    }
}
