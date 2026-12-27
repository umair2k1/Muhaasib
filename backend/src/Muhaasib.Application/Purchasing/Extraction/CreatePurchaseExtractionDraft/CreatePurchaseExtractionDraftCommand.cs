using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Documents;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Purchasing;

namespace Muhaasib.Application.Purchasing.Extraction.CreatePurchaseExtractionDraft;

public sealed record CreatePurchaseExtractionDraftCommand(
    [property: JsonIgnore] byte[] FileBytes,
    string FileSha256,
    string OriginalFileName,
    string DeclaredContentType,
    string PayloadJson)
    : IRequest<PurchaseExtractionDraftDto>, IRequiresPermission, IIdempotentRequest, IReadCommittedWriteRequest
{
    public string RequiredPermission => PermissionCatalog.PurchasesManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "purchases.extraction_drafts.create";
    public bool IdempotencyRequired => false;
}

public sealed class CreatePurchaseExtractionDraftValidator : AbstractValidator<CreatePurchaseExtractionDraftCommand>
{
    public CreatePurchaseExtractionDraftValidator()
    {
        RuleFor(x => x.DeclaredContentType)
            .NotEmpty()
            .WithErrorCode("attachment_invalid_type")
            .WithMessage("Source document content type is required.");

        RuleFor(x => x.FileBytes)
            .NotNull()
            .Must(b => b is { Length: > 0 })
            .WithErrorCode("attachment_empty")
            .WithMessage("A source invoice image or PDF is required for every OCR extraction draft.");

        RuleFor(x => x.FileSha256)
            .NotEmpty()
            .Length(DocumentAttachment.Sha256HexLength)
            .WithErrorCode("invalid_attachment_record");

        RuleFor(x => x.PayloadJson)
            .NotEmpty()
            .MaximumLength(256 * 1024)
            .WithErrorCode("extraction_invalid_payload")
            .WithMessage("Extraction payload JSON is required and must not exceed 256 KB.");
    }
}

public sealed class CreatePurchaseExtractionDraftHandler
    : IRequestHandler<CreatePurchaseExtractionDraftCommand, PurchaseExtractionDraftDto>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IAppDbContext _db;
    private readonly IInvoiceOcrModuleGate _gate;
    private readonly IObjectStorageService _storage;
    private readonly ObjectStorageOptions _storageOptions;
    private readonly IHybridEncryptionService _crypto;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IClientRequestContext _clientContext;
    private readonly IOperationContext _operationContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly TransactionPostCommitContext? _postCommit;

    public CreatePurchaseExtractionDraftHandler(
        IAppDbContext db,
        IInvoiceOcrModuleGate gate,
        IObjectStorageService storage,
        Microsoft.Extensions.Options.IOptions<ObjectStorageOptions> storageOptions,
        IHybridEncryptionService crypto,
        IAccessScope scope,
        IBranchContext branchContext,
        IClientRequestContext clientContext,
        IOperationContext operationContext,
        IBusinessClock clock,
        IAuditWriter audit,
        TransactionPostCommitContext? postCommit = null)
    {
        _db = db;
        _gate = gate;
        _storage = storage;
        _storageOptions = storageOptions.Value;
        _crypto = crypto;
        _scope = scope;
        _branchContext = branchContext;
        _clientContext = clientContext;
        _operationContext = operationContext;
        _clock = clock;
        _audit = audit;
        _postCommit = postCommit;
    }

    public async Task<PurchaseExtractionDraftDto> Handle(CreatePurchaseExtractionDraftCommand request, CancellationToken ct)
    {
        await _gate.EnsureEnabledAsync(ct);

        var branchId = _branchContext.CurrentBranchId
            ?? throw new DomainException("branch_context_required", "This operation requires branch context.");

        if (!_scope.HasBranchAccess(branchId))
            throw new DomainException("forbidden", "You do not have access to this branch.");

        var branchCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(_db, _scope.TenantId, branchId, ct);
        if (!branchCaps.Branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Location '{branchCaps.Branch.Code}' is inactive.");
        if (!branchCaps.HoldsInventory)
        {
            throw new DomainValidationException(
                "non_inventory_location_not_allowed",
                $"Location '{branchCaps.Branch.Name}' ({branchCaps.Branch.LocationType}) is not configured to hold inventory.");
        }

        CreatePurchaseExtractionDraftPayload payload;
        try
        {
            payload = JsonSerializer.Deserialize<CreatePurchaseExtractionDraftPayload>(request.PayloadJson, JsonOptions)
                ?? throw new DomainValidationException("extraction_invalid_payload", "Extraction payload JSON cannot be null.");
        }
        catch (JsonException)
        {
            throw new DomainValidationException("extraction_invalid_payload", "Extraction payload JSON is malformed.");
        }

        if (payload.Extracted is null)
            throw new DomainValidationException("extraction_invalid_payload", "Extracted invoice object is required.");

        if (!payload.OnDeviceProcessed)
        {
            throw new DomainValidationException(
                "extraction_must_be_on_device",
                "Invoice OCR/AI extraction must run on-device; third-party cloud extraction is not permitted.");
        }

        var normalizedLines = NormalizeExtractedLines(payload.Extracted.Lines);
        var normalizedExtracted = payload.Extracted with { Lines = normalizedLines };
        var extractedJson = JsonSerializer.Serialize(normalizedExtracted, JsonOptions);

        var lineCount = normalizedLines.Count;
        var unmatchedCount = normalizedLines.Count(l => l.MatchStatus == ExtractionMatchStatus.Unmatched || !l.MatchedProductId.HasValue);
        var uncertainCount = normalizedLines.Count(l =>
            l.IsUncertain || l.MatchStatus is ExtractionMatchStatus.FuzzyMatch or ExtractionMatchStatus.Unmatched);

        var draftId = Guid.NewGuid();
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext)
            ?? RequestAttribution.Normalize(request.IdempotencyKey);
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);

        // Atomically validate, encrypt, and upload original source invoice via #27 substrate.
        var (attachment, bucket, key) = await DocumentStorageHelper.EncryptAndUploadAsync(
            _db,
            _storage,
            _storageOptions,
            _crypto,
            _scope,
            _clientContext,
            _clock,
            _audit,
            DocumentOwnerType.PurchaseExtractionDraft,
            draftId,
            branchId,
            request.FileBytes,
            request.OriginalFileName,
            request.DeclaredContentType,
            operationId,
            ct,
            _postCommit);

        var draft = PurchaseExtractionDraft.Create(
            id: draftId,
            tenantId: _scope.TenantId,
            branchId: branchId,
            sourceAttachmentId: attachment.Id,
            extractionSource: payload.ExtractionSource,
            extractionEngine: payload.ExtractionEngine,
            extractionEngineVersion: payload.ExtractionEngineVersion,
            onDeviceProcessed: payload.OnDeviceProcessed,
            extractedPayloadJson: extractedJson,
            rawOcrText: payload.RawOcrText,
            supplierInvoiceNo: normalizedExtracted.SupplierInvoiceNo,
            supplierName: normalizedExtracted.SupplierName,
            purchaseDate: normalizedExtracted.PurchaseDate,
            lineCount: lineCount,
            uncertainLineCount: uncertainCount,
            unmatchedLineCount: unmatchedCount,
            createdByUserId: _scope.UserId,
            createdByDeviceId: deviceId,
            operationId: operationId,
            createdAt: _clock.UtcNow);

        try
        {
            await _db.Set<DocumentAttachment>().AddAsync(attachment, ct);
            await _db.Set<PurchaseExtractionDraft>().AddAsync(draft, ct);
            await _audit.WriteAsync(
                branchId,
                action: "purchase_extraction_draft.created",
                entityType: nameof(PurchaseExtractionDraft),
                entityId: draft.Id.ToString(),
                changes: new
                {
                    draft.SourceAttachmentId,
                    draft.ExtractionSource,
                    draft.ExtractionEngine,
                    draft.ExtractionEngineVersion,
                    draft.OnDeviceProcessed,
                    draft.Status,
                    draft.SupplierInvoiceNo,
                    draft.SupplierName,
                    draft.PurchaseDate,
                    draft.LineCount,
                    draft.UncertainLineCount,
                    draft.UnmatchedLineCount,
                    attachment.PlaintextSha256,
                    attachment.OriginalFileName,
                    attachment.ContentType
                },
                ct: ct);

            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            await DocumentStorageHelper.TryCleanupUncommittedBlobAsync(_storage, bucket, key);
            throw;
        }

        return PurchaseExtractionDraftMapper.ToDto(draft, attachment);
    }

    private static List<ExtractedInvoiceLinePayload> NormalizeExtractedLines(IReadOnlyList<ExtractedInvoiceLinePayload>? rawLines)
    {
        if (rawLines is null || rawLines.Count == 0)
            return new List<ExtractedInvoiceLinePayload>();

        if (rawLines.Count > 200)
            throw new DomainValidationException("extraction_invalid_payload", "Extracted invoice cannot exceed 200 line items.");

        var seenLineNumbers = new HashSet<int>();
        var result = new List<ExtractedInvoiceLinePayload>(rawLines.Count);
        for (var i = 0; i < rawLines.Count; i++)
        {
            var line = rawLines[i];
            var lineNumber = line.LineNumber > 0 ? line.LineNumber : i + 1;
            if (!seenLineNumbers.Add(lineNumber))
                throw new DomainValidationException("extraction_invalid_payload", $"Duplicate line number {lineNumber} in extracted payload.");

            if (!ExtractionMatchStatus.TryNormalize(line.MatchStatus, out var canonicalMatch))
            {
                throw new DomainValidationException(
                    "extraction_invalid_payload",
                    $"Invalid match status '{line.MatchStatus}' on extracted line {lineNumber}.");
            }

            if (line.MatchConfidencePercent is < 0 or > 100)
                throw new DomainValidationException("extraction_invalid_payload", $"Match confidence on line {lineNumber} must be between 0 and 100.");

            if (line.MatchedProductId == Guid.Empty || line.MatchedProductVariantId == Guid.Empty)
                throw new DomainValidationException("extraction_invalid_payload", $"Line {lineNumber} cannot use an empty product or variant GUID.");

            var isUnmatched = canonicalMatch == ExtractionMatchStatus.Unmatched || !line.MatchedProductId.HasValue;
            if (isUnmatched)
                canonicalMatch = ExtractionMatchStatus.Unmatched;

            var isUncertain = isUnmatched
                || canonicalMatch == ExtractionMatchStatus.FuzzyMatch
                || line.IsUncertain
                || line.MatchConfidencePercent < 90;

            result.Add(line with
            {
                LineNumber = lineNumber,
                MatchStatus = canonicalMatch,
                IsUncertain = isUncertain
            });
        }

        return result;
    }
}
