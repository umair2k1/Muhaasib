using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Purchasing;

namespace Muhaasib.Application.Purchasing.GetPurchaseInvoices;

public record GetPurchaseInvoicesQuery(
    Guid? SupplierId = null,
    Guid? BranchId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    string? DocumentClassification = null,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<PurchaseInvoiceSummaryDto>>, IReadOnlyRequest;

public record GetPurchaseInvoiceByIdQuery(Guid InvoiceId)
    : IRequest<PurchaseInvoiceDto>, IReadOnlyRequest;

public class GetPurchaseInvoicesHandler : IRequestHandler<GetPurchaseInvoicesQuery, PagedResult<PurchaseInvoiceSummaryDto>>
{
    private readonly IAppDbContext _db;

    public GetPurchaseInvoicesHandler(IAppDbContext db) => _db = db;

    public async Task<PagedResult<PurchaseInvoiceSummaryDto>> Handle(GetPurchaseInvoicesQuery request, CancellationToken ct)
    {
        var query = _db.Set<PurchaseInvoice>().AsNoTracking();

        if (request.SupplierId.HasValue)
            query = query.Where(pi => pi.SupplierId == request.SupplierId.Value);

        if (request.BranchId.HasValue)
            query = query.Where(pi => pi.BranchId == request.BranchId.Value);

        if (request.FromDate.HasValue)
            query = query.Where(pi => pi.PurchaseDate >= request.FromDate.Value);

        if (request.ToDate.HasValue)
            query = query.Where(pi => pi.PurchaseDate <= request.ToDate.Value);

        if (!string.IsNullOrWhiteSpace(request.DocumentClassification))
        {
            var canonical = PurchaseDocumentClassification.NormalizeOrThrow(request.DocumentClassification);
            query = query.Where(pi => pi.DocumentClassification == canonical);
        }

        var totalCount = await query.CountAsync(ct);
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : Math.Min(request.PageSize, 100);

        var items = await query
            .OrderByDescending(pi => pi.PurchaseDate)
            .ThenByDescending(pi => pi.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(pi => new PurchaseInvoiceSummaryDto(
                pi.Id,
                pi.BranchId,
                pi.SupplierId,
                pi.SupplierName,
                pi.SupplierInvoiceNo,
                pi.FinancialYear,
                pi.PurchaseDate,
                pi.DocumentClassification,
                pi.Lines.Count,
                pi.Subtotal,
                pi.LineDiscountTotal,
                pi.TotalTax,
                pi.CreditableTaxTotal,
                pi.NonCreditableTaxTotal,
                pi.TotalLandedCost,
                pi.TotalAmount,
                pi.PrintedBillTotal,
                pi.RoundOffVariance,
                pi.AmountPaid,
                pi.OutstandingAmount,
                pi.PaymentMode,
                pi.PaymentAccountId,
                pi.SupplierPaymentApprovalRequestId,
                pi.DuplicateOverrideByUserId,
                pi.DuplicateOverrideReason,
                pi.CreatedAt,
                pi.RowVersion,
                pi.SourceExtractionDraftId,
                pi.SourceAttachmentId))
            .ToListAsync(ct);

        return new PagedResult<PurchaseInvoiceSummaryDto>(items, totalCount, page, pageSize);
    }
}

public class GetPurchaseInvoiceByIdHandler : IRequestHandler<GetPurchaseInvoiceByIdQuery, PurchaseInvoiceDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetPurchaseInvoiceByIdHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<PurchaseInvoiceDto> Handle(GetPurchaseInvoiceByIdQuery request, CancellationToken ct)
    {
        var invoice = await _db.Set<PurchaseInvoice>()
            .AsNoTracking()
            .Include(pi => pi.Lines)
            .FirstOrDefaultAsync(pi => pi.TenantId == _scope.TenantId && pi.Id == request.InvoiceId, ct)
            ?? throw new DomainException("purchase_invoice_not_found", $"Purchase invoice '{request.InvoiceId}' was not found.");

        if (!_scope.HasBranchAccess(invoice.BranchId))
            throw new DomainException("forbidden", "You do not have access to this purchase invoice's location.");

        return await PurchaseInvoicePostingService.LoadInvoiceDtoAsync(_db, _scope.TenantId, invoice, ct: ct);
    }
}
