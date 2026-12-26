using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Purchasing;

namespace Muhaasib.Application.Purchasing.Extraction.GetPurchaseExtractionDrafts;

public sealed record GetInvoiceOcrStatusQuery : IRequest<InvoiceOcrStatusDto>, IReadOnlyRequest;

public sealed record GetPurchaseExtractionDraftsQuery(
    Guid? BranchId = null,
    string? Status = null,
    int Page = 1,
    int PageSize = 50)
    : IRequest<PagedResult<PurchaseExtractionDraftSummaryDto>>, IRequiresPermission, IReadOnlyRequest
{
    public string RequiredPermission => PermissionCatalog.PurchasesManage;
}

public sealed record GetPurchaseExtractionDraftByIdQuery(Guid DraftId)
    : IRequest<PurchaseExtractionDraftDto>, IRequiresPermission, IReadOnlyRequest
{
    public string RequiredPermission => PermissionCatalog.PurchasesManage;
}

public sealed class GetInvoiceOcrStatusHandler : IRequestHandler<GetInvoiceOcrStatusQuery, InvoiceOcrStatusDto>
{
    private readonly IInvoiceOcrModuleGate _gate;

    public GetInvoiceOcrStatusHandler(IInvoiceOcrModuleGate gate) => _gate = gate;

    public async Task<InvoiceOcrStatusDto> Handle(GetInvoiceOcrStatusQuery request, CancellationToken ct)
    {
        var enabled = await _gate.IsEnabledAsync(ct);
        return new InvoiceOcrStatusDto(
            Enabled: enabled,
            OnDeviceOnly: true,
            Mode: "ON_DEVICE_HUMAN_CONFIRMED");
    }
}

public sealed class GetPurchaseExtractionDraftsHandler
    : IRequestHandler<GetPurchaseExtractionDraftsQuery, PagedResult<PurchaseExtractionDraftSummaryDto>>
{
    private readonly IAppDbContext _db;
    private readonly IInvoiceOcrModuleGate _gate;

    public GetPurchaseExtractionDraftsHandler(IAppDbContext db, IInvoiceOcrModuleGate gate)
    {
        _db = db;
        _gate = gate;
    }

    public async Task<PagedResult<PurchaseExtractionDraftSummaryDto>> Handle(GetPurchaseExtractionDraftsQuery request, CancellationToken ct)
    {
        await _gate.EnsureEnabledAsync(ct);

        var query = _db.Set<PurchaseExtractionDraft>().AsNoTracking();

        if (request.BranchId.HasValue)
            query = query.Where(d => d.BranchId == request.BranchId.Value);

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!PurchaseExtractionDraftStatus.TryNormalize(request.Status, out var canonicalStatus))
            {
                throw new DomainValidationException(
                    "invalid_extraction_draft_status",
                    $"Invalid extraction draft status '{request.Status}'.");
            }
            query = query.Where(d => d.Status == canonicalStatus);
        }

        var totalCount = await query.CountAsync(ct);
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : Math.Min(request.PageSize, 100);

        var items = await query
            .OrderByDescending(d => d.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<PurchaseExtractionDraftSummaryDto>(
            items.Select(PurchaseExtractionDraftMapper.ToSummaryDto).ToList(),
            totalCount,
            page,
            pageSize);
    }
}

public sealed class GetPurchaseExtractionDraftByIdHandler
    : IRequestHandler<GetPurchaseExtractionDraftByIdQuery, PurchaseExtractionDraftDto>
{
    private readonly IAppDbContext _db;
    private readonly IInvoiceOcrModuleGate _gate;
    private readonly IAccessScope _scope;

    public GetPurchaseExtractionDraftByIdHandler(
        IAppDbContext db,
        IInvoiceOcrModuleGate gate,
        IAccessScope scope)
    {
        _db = db;
        _gate = gate;
        _scope = scope;
    }

    public async Task<PurchaseExtractionDraftDto> Handle(GetPurchaseExtractionDraftByIdQuery request, CancellationToken ct)
    {
        await _gate.EnsureEnabledAsync(ct);

        var draft = await _db.Set<PurchaseExtractionDraft>().AsNoTracking()
            .FirstOrDefaultAsync(d => d.TenantId == _scope.TenantId && d.Id == request.DraftId, ct)
            ?? throw new DomainException("extraction_draft_not_found", $"Extraction draft '{request.DraftId}' was not found.");

        if (!_scope.HasBranchAccess(draft.BranchId))
            throw new DomainException("forbidden", "You do not have access to this branch's extraction drafts.");

        var attachment = await _db.Set<DocumentAttachment>().AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Id == draft.SourceAttachmentId, ct)
            ?? throw new DomainException("extraction_source_attachment_missing", "The source document for this extraction draft could not be found.");

        return PurchaseExtractionDraftMapper.ToDto(draft, attachment);
    }
}
