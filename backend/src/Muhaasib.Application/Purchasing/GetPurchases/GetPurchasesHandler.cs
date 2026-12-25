using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Purchasing;

namespace Muhaasib.Application.Purchasing.GetPurchases;

public class GetPurchasesHandler : IRequestHandler<GetPurchasesQuery, PagedResult<PurchaseDto>>
{
    private readonly IAppDbContext _db;

    public GetPurchasesHandler(IAppDbContext db)
    {
        _db = db;
    }

    public async Task<PagedResult<PurchaseDto>> Handle(GetPurchasesQuery request, CancellationToken ct)
    {
        var query = _db.Set<Purchase>().AsNoTracking();

        if (request.ProductId.HasValue)
        {
            query = query.Where(p => p.ProductId == request.ProductId.Value);
        }

        if (request.BranchId.HasValue)
        {
            query = query.Where(p => p.BranchId == request.BranchId.Value);
        }

        if (request.FromDate.HasValue)
        {
            query = query.Where(p => p.PurchaseDate >= request.FromDate.Value);
        }

        if (request.ToDate.HasValue)
        {
            query = query.Where(p => p.PurchaseDate <= request.ToDate.Value);
        }

        if (!string.IsNullOrWhiteSpace(request.DocumentClassification))
        {
            var canonicalClassification = PurchaseDocumentClassification.NormalizeOrThrow(request.DocumentClassification);
            query = query.Where(p => p.DocumentClassification == canonicalClassification);
        }

        var totalCount = await query.CountAsync(ct);

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : request.PageSize;

        var items = await (
                from p in query
                join pi in _db.Set<PurchaseInvoice>().AsNoTracking() on p.PurchaseInvoiceId equals pi.Id
                orderby p.PurchaseDate descending, p.CreatedAt descending
                select new PurchaseDto(
                    p.Id,
                    p.BranchId,
                    p.ProductId,
                    p.Qty,
                    p.PurchaseRate,
                    p.SupplierId,
                    p.SupplierName,
                    p.SupplierPhone,
                    p.SupplierAddress,
                    p.SellerName,
                    p.SellerPhone,
                    p.SellerAddress,
                    p.SupplierInvoiceNo,
                    p.PurchaseDate,
                    p.CreatedBy,
                    p.CreatedAt,
                    p.ProductVariantId,
                    p.Freight,
                    p.PurchaseDiscount,
                    p.NonCreditableTax,
                    p.OtherAdjustments,
                    p.TotalLandedCost,
                    p.RecognizedUnitCost,
                    p.TotalAmount,
                    p.AmountPaid,
                    p.OutstandingAmount,
                    p.PaymentMode,
                    p.PaymentAccountId,
                    p.DocumentClassification,
                    p.ReclassifiedByUserId,
                    p.ReclassifiedAt,
                    p.ReclassificationReason,
                    p.SupplierPaymentApprovalRequestId,
                    pi.RowVersion))
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<PurchaseDto>(items, totalCount, page, pageSize);
    }
}
