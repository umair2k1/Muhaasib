using MediatR;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Documents.ArchiveGeneratedDocument;

public sealed class ArchiveGeneratedDocumentHandler
    : IRequestHandler<ArchiveGeneratedDocumentCommand, DocumentAttachmentDto>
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

    public ArchiveGeneratedDocumentHandler(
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

    public async Task<DocumentAttachmentDto> Handle(ArchiveGeneratedDocumentCommand request, CancellationToken ct)
    {
        if (!DocumentOwnerType.TryNormalize(request.OwnerType, out var canonicalOwnerType)
            || canonicalOwnerType is not (DocumentOwnerType.SaleInvoice
                or DocumentOwnerType.SupplierReturn
                or DocumentOwnerType.CreditNote
                or DocumentOwnerType.DebitNote
                or DocumentOwnerType.DeliveryChallan
                or DocumentOwnerType.PaymentReceipt
                or DocumentOwnerType.Report))
        {
            throw new DomainValidationException(
                "attachment_invalid_owner_type",
                "Only SALE_INVOICE, SUPPLIER_RETURN, CREDIT_NOTE, DEBIT_NOTE, DELIVERY_CHALLAN, PAYMENT_RECEIPT, and REPORT documents can be archived via this operation.");
        }

        DocumentStorageHelper.EnsurePermissionForOwner(_scope, canonicalOwnerType, isWrite: true);
        var branchId = await DocumentStorageHelper.ResolveOwnerBranchAsync(_db, _scope, canonicalOwnerType, request.OwnerId, ct);

        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext)
            ?? RequestAttribution.Normalize(request.IdempotencyKey);
        var (attachment, bucket, key) = await DocumentStorageHelper.EncryptAndUploadAsync(
            _db,
            _storage,
            _options,
            _crypto,
            _scope,
            _clientContext,
            _clock,
            _audit,
            canonicalOwnerType,
            request.OwnerId,
            branchId,
            request.FileBytes,
            request.OriginalFileName,
            request.DeclaredContentType,
            operationId,
            ct,
            _postCommit);

        try
        {
            await _db.Set<DocumentAttachment>().AddAsync(attachment, ct);
            await _audit.WriteAsync(
                branchId,
                action: "document_attachment.archived",
                entityType: nameof(DocumentAttachment),
                entityId: attachment.Id.ToString(),
                changes: new
                {
                    attachment.OwnerType,
                    attachment.OwnerId,
                    attachment.DocumentKind,
                    attachment.OriginalFileName,
                    attachment.ContentType,
                    attachment.SizeBytes,
                    attachment.PlaintextSha256,
                    attachment.StorageBucket,
                    attachment.StorageKey,
                    attachment.StorageSha256,
                    attachment.IsEncrypted,
                    attachment.EncryptionKeyVersion,
                    attachment.UploadedByDeviceId,
                    attachment.OperationId
                },
                ct: ct);

            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            await DocumentStorageHelper.TryCleanupUncommittedBlobAsync(_storage, bucket, key);
            throw;
        }

        return DocumentStorageHelper.ToDto(attachment);
    }
}
