using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Documents.GetDocumentAttachments;

public sealed record GetDocumentAttachmentsQuery(
    string OwnerType,
    Guid OwnerId,
    bool IncludeRemoved = false) : IRequest<IReadOnlyList<DocumentAttachmentDto>>, IReadOnlyRequest;

public sealed record GetDocumentAttachmentByIdQuery(Guid Id) : IRequest<DocumentAttachmentDto>, IReadOnlyRequest;

public sealed class GetDocumentAttachmentsHandler
    : IRequestHandler<GetDocumentAttachmentsQuery, IReadOnlyList<DocumentAttachmentDto>>,
      IRequestHandler<GetDocumentAttachmentByIdQuery, DocumentAttachmentDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetDocumentAttachmentsHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<DocumentAttachmentDto>> Handle(GetDocumentAttachmentsQuery request, CancellationToken ct)
    {
        if (!DocumentOwnerType.TryNormalize(request.OwnerType, out var canonicalOwnerType))
            throw new DomainValidationException("attachment_invalid_owner_type", $"Invalid document owner type '{request.OwnerType}'.");

        DocumentStorageHelper.EnsurePermissionForOwner(_scope, canonicalOwnerType, isWrite: false);
        var resolvedOwnerId = request.OwnerId;
        if (canonicalOwnerType == DocumentOwnerType.Purchase)
        {
            var resolved = await DocumentStorageHelper.ResolvePurchaseInvoiceOwnerAsync(_db, _scope, request.OwnerId, ct);
            resolvedOwnerId = resolved.ResolvedOwnerId;
        }
        else
        {
            await DocumentStorageHelper.ResolveOwnerBranchAsync(_db, _scope, canonicalOwnerType, request.OwnerId, ct);
        }

        var query = _db.Set<DocumentAttachment>().AsNoTracking()
            .Where(d => d.TenantId == _scope.TenantId
                        && d.OwnerType == canonicalOwnerType
                        && d.OwnerId == resolvedOwnerId);

        if (!request.IncludeRemoved)
        {
            query = query.Where(d => d.Status == DocumentAttachmentStatus.Active);
        }

        var rows = await query
            .OrderByDescending(d => d.UploadedAt)
            .ToListAsync(ct);

        if (canonicalOwnerType == DocumentOwnerType.Purchase)
        {
            var sourceAttachmentId = await _db.Set<Muhaasib.Domain.Purchasing.PurchaseInvoice>().AsNoTracking()
                .Where(pi => pi.TenantId == _scope.TenantId && pi.Id == resolvedOwnerId)
                .Select(pi => pi.SourceAttachmentId)
                .FirstOrDefaultAsync(ct);

            if (sourceAttachmentId.HasValue && rows.All(r => r.Id != sourceAttachmentId.Value))
            {
                var sourceQuery = _db.Set<DocumentAttachment>().AsNoTracking()
                    .Where(d => d.TenantId == _scope.TenantId && d.Id == sourceAttachmentId.Value);
                if (!request.IncludeRemoved)
                {
                    sourceQuery = sourceQuery.Where(d => d.Status == DocumentAttachmentStatus.Active);
                }

                var sourceAttachment = await sourceQuery.FirstOrDefaultAsync(ct);
                if (sourceAttachment is not null)
                {
                    rows.Add(sourceAttachment);
                    rows = rows.OrderByDescending(d => d.UploadedAt).ToList();
                }
            }
        }

        return rows.Select(DocumentStorageHelper.ToDto).ToList();
    }

    public async Task<DocumentAttachmentDto> Handle(GetDocumentAttachmentByIdQuery request, CancellationToken ct)
    {
        var attachment = await _db.Set<DocumentAttachment>().AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == request.Id && d.TenantId == _scope.TenantId, ct)
            ?? throw new DomainException("attachment_not_found", $"Document attachment '{request.Id}' was not found.");

        DocumentStorageHelper.EnsurePermissionForOwner(_scope, attachment.OwnerType, isWrite: false);
        DocumentStorageHelper.EnsureBranchAccess(_scope, attachment.BranchId);

        return DocumentStorageHelper.ToDto(attachment);
    }
}
