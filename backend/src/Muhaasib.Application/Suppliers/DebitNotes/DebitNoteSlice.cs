using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Suppliers.DebitNotes;

public record DebitNoteItemDto(
    Guid Id,
    Guid SupplierReturnItemId,
    Guid? ProductId,
    string ItemName,
    string? HsnSnapshot,
    decimal GstRate,
    decimal Qty,
    decimal ReturnRate,
    decimal Taxable,
    decimal Cgst,
    decimal Sgst,
    decimal Igst,
    decimal LineTotal,
    string[]? ImeiNumbers);

public record DebitNoteSummaryDto(
    Guid Id,
    Guid BranchId,
    string DebitNoteNumber,
    DateOnly DebitNoteDate,
    Guid SupplierReturnId,
    Guid? PurchaseId,
    string? SupplierInvoiceNumber,
    Guid SupplierId,
    string SupplierName,
    bool IsInterState,
    string SettlementType,
    decimal TotalQty,
    decimal TotalTaxable,
    decimal TotalCgst,
    decimal TotalSgst,
    decimal TotalIgst,
    decimal GrandTotal,
    string? Reason,
    DateTimeOffset CreatedAt);

public record DebitNoteDetailDto(
    Guid Id,
    Guid BranchId,
    string DebitNoteNumber,
    DateOnly DebitNoteDate,
    Guid SupplierReturnId,
    Guid? PurchaseId,
    string? SupplierInvoiceNumber,
    Guid SupplierId,
    string SupplierName,
    string? SupplierGstin,
    string? SupplierPhone,
    string? SupplierAddress,
    string? PlaceOfSupplyStateCode,
    bool IsInterState,
    string SettlementType,
    string? Reason,
    string? Notes,
    decimal TotalQty,
    decimal TotalTaxable,
    decimal TotalCgst,
    decimal TotalSgst,
    decimal TotalIgst,
    decimal GrandTotal,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId,
    string? OperationId,
    IReadOnlyList<DebitNoteItemDto> Items);

public record GetDebitNotesQuery(
    Guid? BranchId = null,
    Guid? SupplierId = null,
    Guid? SupplierReturnId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<DebitNoteSummaryDto>>, IReportingRequest, IRequiresPermission
{
    public string RequiredPermission => "purchases:manage";
}

public sealed class GetDebitNotesHandler : IRequestHandler<GetDebitNotesQuery, PagedResult<DebitNoteSummaryDto>>
{
    private readonly IReportingDbContext _db;

    public GetDebitNotesHandler(IReportingDbContext db) => _db = db;

    public async Task<PagedResult<DebitNoteSummaryDto>> Handle(GetDebitNotesQuery request, CancellationToken ct)
    {
        var query = _db.Set<DebitNote>().AsNoTracking();
        if (request.BranchId.HasValue) query = query.Where(d => d.BranchId == request.BranchId.Value);
        if (request.SupplierId.HasValue) query = query.Where(d => d.SupplierId == request.SupplierId.Value);
        if (request.SupplierReturnId.HasValue) query = query.Where(d => d.SupplierReturnId == request.SupplierReturnId.Value);
        if (request.FromDate.HasValue) query = query.Where(d => d.DebitNoteDate >= request.FromDate.Value);
        if (request.ToDate.HasValue) query = query.Where(d => d.DebitNoteDate <= request.ToDate.Value);

        var total = await query.CountAsync(ct);
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 200);

        var items = await query
            .OrderByDescending(d => d.DebitNoteDate)
            .ThenByDescending(d => d.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(d => new DebitNoteSummaryDto(
                d.Id, d.BranchId, d.DebitNoteNumber, d.DebitNoteDate, d.SupplierReturnId,
                d.PurchaseId, d.SupplierInvoiceNumber, d.SupplierId, d.SupplierName,
                d.IsInterState, d.SettlementType, d.TotalQty, d.TotalTaxable,
                d.TotalCgst, d.TotalSgst, d.TotalIgst, d.GrandTotal, d.Reason, d.CreatedAt))
            .ToListAsync(ct);

        return new PagedResult<DebitNoteSummaryDto>(items, total, page, pageSize);
    }
}

public record GetDebitNoteByIdQuery(Guid Id) : IRequest<DebitNoteDetailDto>, IRepeatableReadRequest, IRequiresPermission
{
    public string RequiredPermission => "purchases:manage";
}

public sealed class GetDebitNoteByIdHandler : IRequestHandler<GetDebitNoteByIdQuery, DebitNoteDetailDto>
{
    private readonly IAppDbContext _db;

    public GetDebitNoteByIdHandler(IAppDbContext db) => _db = db;

    public async Task<DebitNoteDetailDto> Handle(GetDebitNoteByIdQuery request, CancellationToken ct)
    {
        var dn = await _db.Set<DebitNote>()
            .AsNoTracking()
            .Include(d => d.Items)
            .FirstOrDefaultAsync(d => d.Id == request.Id, ct)
            ?? throw new DomainValidationException("debit_note_not_found", $"Debit note '{request.Id}' was not found.");

        return new DebitNoteDetailDto(
            dn.Id, dn.BranchId, dn.DebitNoteNumber, dn.DebitNoteDate, dn.SupplierReturnId,
            dn.PurchaseId, dn.SupplierInvoiceNumber, dn.SupplierId, dn.SupplierName,
            dn.SupplierGstin, dn.SupplierPhone, dn.SupplierAddress, dn.PlaceOfSupplyStateCode,
            dn.IsInterState, dn.SettlementType, dn.Reason, dn.Notes, dn.TotalQty,
            dn.TotalTaxable, dn.TotalCgst, dn.TotalSgst, dn.TotalIgst, dn.GrandTotal,
            dn.CreatedBy, dn.CreatedAt, dn.DeviceId, dn.OperationId,
            dn.Items.Select(i => new DebitNoteItemDto(
                i.Id, i.SupplierReturnItemId, i.ProductId, i.ItemName, i.HsnSnapshot,
                i.GstRate, i.Qty, i.ReturnRate, i.Taxable, i.Cgst, i.Sgst, i.Igst,
                i.LineTotal, i.ImeiNumbers)).ToList());
    }
}
