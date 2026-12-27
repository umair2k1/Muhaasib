using System.Text.Json.Serialization;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Documents.ReplaceDocumentAttachment;

public sealed record ReplaceDocumentAttachmentCommand(
    Guid AttachmentId,
    [property: JsonIgnore] byte[] FileBytes,
    string FileSha256,
    string OriginalFileName,
    string DeclaredContentType,
    string Reason) : IRequest<DocumentAttachmentDto>, IRequiresOwner, IHighImpactOperation, IIdempotentRequest, IReadCommittedWriteRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "documents.replace";
    public bool IdempotencyRequired => false;
}

public sealed class ReplaceDocumentAttachmentValidator : AbstractValidator<ReplaceDocumentAttachmentCommand>
{
    public ReplaceDocumentAttachmentValidator()
    {
        RuleFor(x => x.AttachmentId).NotEmpty();
        RuleFor(x => x.DeclaredContentType).NotEmpty();
        RuleFor(x => x.FileBytes)
            .NotNull()
            .Must(b => b is { Length: > 0 }).WithMessage("Replacement file cannot be empty.");
        RuleFor(x => x.FileSha256)
            .NotEmpty()
            .Length(DocumentAttachment.Sha256HexLength);
        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("A reason is required to replace an attachment.")
            .MaximumLength(DocumentAttachment.MaxRemovalReasonLength);
    }
}

public sealed class ReplaceDocumentAttachmentHandler
    : IRequestHandler<ReplaceDocumentAttachmentCommand, DocumentAttachmentDto>
{
    private readonly IAppDbContext _db;
    private readonly IObjectStorageService _storage;
    private readonly ObjectStorageOptions _options;
    private readonly IHybridEncryptionService _crypto;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;
    private readonly IOperationContext _operationContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly TransactionPostCommitContext? _postCommit;

    public ReplaceDocumentAttachmentHandler(
        IAppDbContext db,
        IObjectStorageService storage,
        IOptions<ObjectStorageOptions> options,
        IHybridEncryptionService crypto,
        IAccessScope scope,
        IClientRequestContext clientContext,
        IOperationContext operationContext,
        IBusinessClock clock,
        IAuditWriter audit,
        TransactionPostCommitContext? postCommit = null)
    {
        _db = db;
        _storage = storage;
        _options = options.Value;
        _crypto = crypto;
        _scope = scope;
        _clientContext = clientContext;
        _operationContext = operationContext;
        _clock = clock;
        _audit = audit;
        _postCommit = postCommit;
    }

    public async Task<DocumentAttachmentDto> Handle(ReplaceDocumentAttachmentCommand request, CancellationToken ct)
    {
        var existing = await _db.Set<DocumentAttachment>()
            .FirstOrDefaultAsync(d => d.Id == request.AttachmentId && d.TenantId == _scope.TenantId, ct)
            ?? throw new DomainException("attachment_not_found", $"Document attachment '{request.AttachmentId}' was not found.");

        if (existing.OwnerType == DocumentOwnerType.PurchaseExtractionDraft)
        {
            throw new DomainException(
                "attachment_locked_by_extraction_draft",
                "Source documents linked to OCR/AI extraction drafts are immutable for audit traceability and cannot be replaced.");
        }

        if (existing.Status == DocumentAttachmentStatus.Removed)
            throw new DomainValidationException("attachment_already_removed", "This document attachment has already been removed or replaced.");

        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext)
            ?? RequestAttribution.Normalize(request.IdempotencyKey);

        var (replacement, bucket, key) = await DocumentStorageHelper.EncryptAndUploadAsync(
            _db,
            _storage,
            _options,
            _crypto,
            _scope,
            _clientContext,
            _clock,
            _audit,
            existing.OwnerType,
            existing.OwnerId,
            existing.BranchId,
            request.FileBytes,
            request.OriginalFileName,
            request.DeclaredContentType,
            operationId,
            ct,
            _postCommit);

        try
        {
            await _db.Set<DocumentAttachment>().AddAsync(replacement, ct);
            await _db.SaveChangesAsync(ct); // Ensure replacement row exists before FK update on existing.

            var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
            existing.MarkRemoved(_scope.UserId, deviceId, _clock.UtcNow, request.Reason, replacement.Id);

            await _audit.WriteAsync(
                existing.BranchId,
                action: "document_attachment.replaced",
                entityType: nameof(DocumentAttachment),
                entityId: existing.Id.ToString(),
                changes: new
                {
                    existing.OwnerType,
                    existing.OwnerId,
                    PreviousAttachmentId = existing.Id,
                    ReplacementAttachmentId = replacement.Id,
                    PreviousStorageKey = existing.StorageKey,
                    ReplacementStorageKey = replacement.StorageKey,
                    PreviousPlaintextSha256 = existing.PlaintextSha256,
                    ReplacementPlaintextSha256 = replacement.PlaintextSha256,
                    existing.RemovalReason,
                    existing.RemovedByDeviceId
                },
                ct: ct);

            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            await DocumentStorageHelper.TryCleanupUncommittedBlobAsync(_storage, bucket, key);
            throw;
        }

        return DocumentStorageHelper.ToDto(replacement);
    }
}
