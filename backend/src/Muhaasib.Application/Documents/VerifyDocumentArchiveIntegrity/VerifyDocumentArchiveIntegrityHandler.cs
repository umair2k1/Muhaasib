using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Documents.VerifyDocumentArchiveIntegrity;

public sealed record VerifyDocumentArchiveIntegrityQuery(
    bool IncludeRemoved = false) : IRequest<DocumentArchiveVerificationResult>, IRequiresOwner, IReadOnlyRequest;

public sealed class VerifyDocumentArchiveIntegrityHandler
    : IRequestHandler<VerifyDocumentArchiveIntegrityQuery, DocumentArchiveVerificationResult>
{
    private readonly IAppDbContext _db;
    private readonly IObjectStorageService _storage;
    private readonly IHybridEncryptionService _crypto;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;

    public VerifyDocumentArchiveIntegrityHandler(
        IAppDbContext db,
        IObjectStorageService storage,
        IHybridEncryptionService crypto,
        IAccessScope scope,
        IBusinessClock clock)
    {
        _db = db;
        _storage = storage;
        _crypto = crypto;
        _scope = scope;
        _clock = clock;
    }

    public async Task<DocumentArchiveVerificationResult> Handle(
        VerifyDocumentArchiveIntegrityQuery request,
        CancellationToken ct)
    {
        var query = _db.Set<DocumentAttachment>().AsNoTracking()
            .Where(d => d.TenantId == _scope.TenantId);

        if (!request.IncludeRemoved)
        {
            query = query.Where(d => d.Status == DocumentAttachmentStatus.Active);
        }

        var attachments = await query
            .OrderBy(d => d.UploadedAt)
            .ToListAsync(ct);

        var issues = new List<DocumentArchiveIssueDto>();
        var validCount = 0;

        foreach (var attachment in attachments)
        {
            try
            {
                await DocumentStorageHelper.FetchAndDecryptAsync(_db, _storage, _crypto, attachment, ct);
                validCount++;
            }
            catch (DomainException ex)
            {
                issues.Add(new DocumentArchiveIssueDto(
                    attachment.Id,
                    attachment.OwnerType,
                    attachment.OwnerId,
                    attachment.StorageBucket,
                    attachment.StorageKey,
                    ex.Code,
                    ex.Message));
            }
        }

        return new DocumentArchiveVerificationResult(
            TotalChecked: attachments.Count,
            ValidCount: validCount,
            IssueCount: issues.Count,
            VerifiedAt: _clock.UtcNow,
            Issues: issues);
    }
}
