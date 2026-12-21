using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Documents.DownloadDocumentAttachment;

public sealed record DownloadDocumentAttachmentQuery(Guid Id) : IRequest<DocumentContentResult>, IReadOnlyRequest;

public sealed class DownloadDocumentAttachmentHandler
    : IRequestHandler<DownloadDocumentAttachmentQuery, DocumentContentResult>
{
    private readonly IAppDbContext _db;
    private readonly IObjectStorageService _storage;
    private readonly IHybridEncryptionService _crypto;
    private readonly IAccessScope _scope;

    public DownloadDocumentAttachmentHandler(
        IAppDbContext db,
        IObjectStorageService storage,
        IHybridEncryptionService crypto,
        IAccessScope scope)
    {
        _db = db;
        _storage = storage;
        _crypto = crypto;
        _scope = scope;
    }

    public async Task<DocumentContentResult> Handle(DownloadDocumentAttachmentQuery request, CancellationToken ct)
    {
        var attachment = await _db.Set<DocumentAttachment>().AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == request.Id && d.TenantId == _scope.TenantId, ct)
            ?? throw new DomainException("attachment_not_found", $"Document attachment '{request.Id}' was not found.");

        DocumentStorageHelper.EnsurePermissionForOwner(_scope, attachment.OwnerType, isWrite: false);
        DocumentStorageHelper.EnsureBranchAccess(_scope, attachment.BranchId);

        if (attachment.Status == DocumentAttachmentStatus.Removed && !_scope.IsOwner)
        {
            throw new DomainException("attachment_not_found", $"Document attachment '{request.Id}' is no longer active.");
        }

        var content = await DocumentStorageHelper.FetchAndDecryptAsync(_db, _storage, _crypto, attachment, ct);
        return new DocumentContentResult(DocumentStorageHelper.ToDto(attachment), content);
    }
}
