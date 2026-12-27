using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Documents.RemoveDocumentAttachment;

public sealed record RemoveDocumentAttachmentCommand(
    Guid AttachmentId,
    string Reason) : IRequest<DocumentAttachmentDto>, IRequiresOwner, IHighImpactOperation, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "documents.remove";
    public bool IdempotencyRequired => false;
}

public sealed class RemoveDocumentAttachmentValidator : AbstractValidator<RemoveDocumentAttachmentCommand>
{
    public RemoveDocumentAttachmentValidator()
    {
        RuleFor(x => x.AttachmentId).NotEmpty();
        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("A reason is required to remove an attachment.")
            .MaximumLength(DocumentAttachment.MaxRemovalReasonLength);
    }
}

public sealed class RemoveDocumentAttachmentHandler
    : IRequestHandler<RemoveDocumentAttachmentCommand, DocumentAttachmentDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;

    public RemoveDocumentAttachmentHandler(
        IAppDbContext db,
        IAccessScope scope,
        IClientRequestContext clientContext,
        IBusinessClock clock,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _clientContext = clientContext;
        _clock = clock;
        _audit = audit;
    }

    public async Task<DocumentAttachmentDto> Handle(RemoveDocumentAttachmentCommand request, CancellationToken ct)
    {
        var attachment = await _db.Set<DocumentAttachment>()
            .FirstOrDefaultAsync(d => d.Id == request.AttachmentId && d.TenantId == _scope.TenantId, ct)
            ?? throw new DomainException("attachment_not_found", $"Document attachment '{request.AttachmentId}' was not found.");

        if (attachment.OwnerType == DocumentOwnerType.PurchaseExtractionDraft)
        {
            throw new DomainException(
                "attachment_locked_by_extraction_draft",
                "Source documents linked to OCR/AI extraction drafts are immutable for audit traceability and cannot be removed.");
        }

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        attachment.MarkRemoved(_scope.UserId, deviceId, _clock.UtcNow, request.Reason);

        await _audit.WriteAsync(
            attachment.BranchId,
            action: "document_attachment.removed",
            entityType: nameof(DocumentAttachment),
            entityId: attachment.Id.ToString(),
            changes: new
            {
                attachment.OwnerType,
                attachment.OwnerId,
                attachment.StorageKey,
                attachment.PlaintextSha256,
                attachment.RemovalReason,
                attachment.RemovedByDeviceId
            },
            ct: ct);

        await _db.SaveChangesAsync(ct);
        return DocumentStorageHelper.ToDto(attachment);
    }
}
