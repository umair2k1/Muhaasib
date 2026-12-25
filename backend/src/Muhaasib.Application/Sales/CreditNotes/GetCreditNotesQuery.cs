using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.CreditNotes;

public record GetCreditNotesQuery(
    Guid? BranchId = null,
    Guid? OriginalSaleId = null,
    Guid? CustomerId = null,
    bool? NoBillOnly = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<CreditNoteSummaryDto>>, IReportingRequest, IRequiresAnyPermission
{
    public IReadOnlyList<string> RequiredAnyPermissions => SalesReadPermissions;
    internal static readonly string[] SalesReadPermissions =
    {
        Muhaasib.Domain.Identity.PermissionCatalog.PosCheckout,
        Muhaasib.Domain.Identity.PermissionCatalog.SalesRefund,
        Muhaasib.Domain.Identity.PermissionCatalog.SalesReadAnyBranch,
        Muhaasib.Domain.Identity.PermissionCatalog.ReportsProfitView
    };
}

public sealed class GetCreditNotesHandler : IRequestHandler<GetCreditNotesQuery, PagedResult<CreditNoteSummaryDto>>
{
    private readonly IReportingDbContext _db;

    public GetCreditNotesHandler(IReportingDbContext db) => _db = db;

    public async Task<PagedResult<CreditNoteSummaryDto>> Handle(GetCreditNotesQuery request, CancellationToken ct)
    {
        var query = _db.Set<CreditNote>().AsNoTracking();

        if (request.BranchId.HasValue)
            query = query.Where(cn => cn.BranchId == request.BranchId.Value);
        if (request.OriginalSaleId.HasValue)
            query = query.Where(cn => cn.OriginalSaleId == request.OriginalSaleId.Value);
        if (request.CustomerId.HasValue)
            query = query.Where(cn => cn.CustomerId == request.CustomerId.Value);
        if (request.NoBillOnly == true)
            query = query.Where(cn => cn.IsNoBillReturn);
        if (request.FromDate.HasValue)
            query = query.Where(cn => cn.CreditNoteDate >= request.FromDate.Value);
        if (request.ToDate.HasValue)
            query = query.Where(cn => cn.CreditNoteDate <= request.ToDate.Value);

        var total = await query.CountAsync(ct);
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 200);

        var items = await query
            .OrderByDescending(cn => cn.CreditNoteDate)
            .ThenByDescending(cn => cn.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(cn => new CreditNoteSummaryDto(
                cn.Id,
                cn.BranchId,
                cn.CreditNoteNumber,
                cn.CreditNoteDate,
                cn.OriginalSaleId,
                cn.OriginalInvoiceNumber,
                cn.SaleExchangeId,
                cn.CustomerId,
                cn.CustomerName,
                cn.IsInterState,
                cn.IsNoBillReturn,
                cn.NoBillApprovalRequestId,
                cn.TotalTaxable,
                cn.TotalCgst,
                cn.TotalSgst,
                cn.TotalIgst,
                cn.GrandTotal,
                cn.Reason,
                cn.CreatedAt))
            .ToListAsync(ct);

        return new PagedResult<CreditNoteSummaryDto>(items, total, page, pageSize);
    }
}

public record GetCreditNoteByIdQuery(Guid Id) : IRequest<CreditNoteDetailDto>, IRepeatableReadRequest, IRequiresAnyPermission
{
    public IReadOnlyList<string> RequiredAnyPermissions => GetCreditNotesQuery.SalesReadPermissions;
}

public sealed class GetCreditNoteByIdHandler : IRequestHandler<GetCreditNoteByIdQuery, CreditNoteDetailDto>
{
    private readonly IAppDbContext _db;

    public GetCreditNoteByIdHandler(IAppDbContext db) => _db = db;

    public async Task<CreditNoteDetailDto> Handle(GetCreditNoteByIdQuery request, CancellationToken ct)
    {
        var cn = await _db.Set<CreditNote>()
            .AsNoTracking()
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == request.Id, ct)
            ?? throw new DomainValidationException("credit_note_not_found", $"Credit note '{request.Id}' was not found.");

        return CreateCreditNoteHandler.MapToDetailDto(cn);
    }
}
