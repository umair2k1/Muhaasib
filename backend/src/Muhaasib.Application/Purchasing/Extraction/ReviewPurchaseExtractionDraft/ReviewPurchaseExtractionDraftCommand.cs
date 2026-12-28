using System.Text.Json;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tax;

namespace Muhaasib.Application.Purchasing.Extraction.ReviewPurchaseExtractionDraft;

public sealed record ReviewPurchaseExtractionDraftCommand(
    Guid DraftId,
    uint ExpectedRowVersion,
    ReviewedInvoicePayload Reviewed)
    : IRequest<PurchaseExtractionDraftDto>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.PurchasesManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "purchases.extraction_drafts.review";
    public bool IdempotencyRequired => false;
}

public sealed class ReviewPurchaseExtractionDraftValidator : AbstractValidator<ReviewPurchaseExtractionDraftCommand>
{
    public ReviewPurchaseExtractionDraftValidator()
    {
        RuleFor(x => x.DraftId).NotEmpty();
        RuleFor(x => x.Reviewed).NotNull();
        RuleFor(x => x.Reviewed.Lines)
            .NotEmpty()
            .WithErrorCode("purchase_lines_required")
            .WithMessage("A reviewed purchase draft must contain at least one line item.");

        RuleForEach(x => x.Reviewed.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l)
                .Must(l => (l.ProductId.HasValue && l.ProductId.Value != Guid.Empty) ^ (l.NewProduct is not null))
                .WithErrorCode("invalid_inline_product")
                .WithMessage("Each reviewed line must specify either an existing ProductId or a NewProduct object, not both.");
            line.RuleFor(l => l.ProductId)
                .Must(id => !id.HasValue || id.Value != Guid.Empty)
                .WithErrorCode("invalid_product_id")
                .WithMessage("Product ID cannot be empty.");
            line.When(l => l.NewProduct is not null, () =>
            {
                line.RuleFor(l => l.NewProduct!.Name)
                    .NotEmpty()
                    .WithErrorCode("invalid_inline_product")
                    .WithMessage("New product name is required.");
                line.RuleFor(l => l.NewProduct!.Category)
                    .Must(c => c!.Trim().Length <= 100)
                    .WithErrorCode("invalid_product_category")
                    .When(l => !string.IsNullOrWhiteSpace(l.NewProduct!.Category));
                line.RuleFor(l => l.NewProduct!.SellPrice)
                    .GreaterThanOrEqualTo(0m)
                    .WithErrorCode("invalid_sell_price");
                line.RuleFor(l => l.NewProduct!.Mrp)
                    .GreaterThanOrEqualTo(0m)
                    .WithErrorCode("invalid_mrp")
                    .When(l => l.NewProduct!.Mrp.HasValue);
                line.RuleFor(l => l.NewProduct!.ExchangePrice)
                    .GreaterThanOrEqualTo(0m)
                    .WithErrorCode("invalid_exchange_price")
                    .When(l => l.NewProduct!.ExchangePrice.HasValue);
                line.RuleFor(l => l.NewProduct!.GstRate)
                    .InclusiveBetween(0m, 100m)
                    .WithErrorCode("invalid_gst_rate");
                line.RuleFor(l => l.NewProduct!.Barcode)
                    .MaximumLength(64)
                    .WithErrorCode("invalid_barcode_value")
                    .When(l => !string.IsNullOrWhiteSpace(l.NewProduct!.Barcode));
            });
            line.RuleFor(l => l.ProductVariantId)
                .Must(id => !id.HasValue || id.Value != Guid.Empty)
                .WithErrorCode("invalid_variant_id");
            line.RuleFor(l => l.Qty)
                .GreaterThan(0m)
                .WithErrorCode("invalid_quantity")
                .Must(QuantityRules.HasValidScale)
                .WithErrorCode("invalid_quantity_precision");
            line.RuleFor(l => l.PurchaseRate)
                .GreaterThanOrEqualTo(0m)
                .WithErrorCode("invalid_purchase_rate");
            line.RuleFor(l => l.LineDiscount)
                .GreaterThanOrEqualTo(0m)
                .WithErrorCode("invalid_line_discount");
            line.RuleFor(l => l.GstRate)
                .InclusiveBetween(0m, 100m)
                .When(l => l.GstRate.HasValue)
                .WithErrorCode("invalid_gst_rate");
        });
    }
}

public sealed class ReviewPurchaseExtractionDraftHandler
    : IRequestHandler<ReviewPurchaseExtractionDraftCommand, PurchaseExtractionDraftDto>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IAppDbContext _db;
    private readonly IInvoiceOcrModuleGate _gate;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;

    public ReviewPurchaseExtractionDraftHandler(
        IAppDbContext db,
        IInvoiceOcrModuleGate gate,
        IAccessScope scope,
        IClientRequestContext clientContext,
        IBusinessClock clock,
        IAuditWriter audit)
    {
        _db = db;
        _gate = gate;
        _scope = scope;
        _clientContext = clientContext;
        _clock = clock;
        _audit = audit;
    }

    public async Task<PurchaseExtractionDraftDto> Handle(ReviewPurchaseExtractionDraftCommand request, CancellationToken ct)
    {
        await _gate.EnsureEnabledAsync(ct);

        var draft = await _db.Set<PurchaseExtractionDraft>()
            .FirstOrDefaultAsync(d => d.TenantId == _scope.TenantId && d.Id == request.DraftId, ct)
            ?? throw new DomainException("extraction_draft_not_found", $"Extraction draft '{request.DraftId}' was not found.");

        if (!_scope.HasBranchAccess(draft.BranchId))
            throw new DomainException("forbidden", "You do not have access to this branch's extraction drafts.");

        if (draft.RowVersion != request.ExpectedRowVersion)
            throw new DomainException("extraction_draft_stale_state", "This extraction draft was modified elsewhere. Reload and try again.");

        if (draft.Status == PurchaseExtractionDraftStatus.ConfirmedPosted)
            throw new DomainException("extraction_draft_already_posted", "This extraction draft has already been confirmed and posted.");

        if (draft.Status == PurchaseExtractionDraftStatus.Rejected)
            throw new DomainValidationException("extraction_draft_rejected", "Rejected extraction drafts cannot be reviewed or posted.");

        var attachment = await _db.Set<DocumentAttachment>().AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Id == draft.SourceAttachmentId && a.Status == DocumentAttachmentStatus.Active, ct)
            ?? throw new DomainException("extraction_source_attachment_missing", "The active source document for this extraction draft could not be found.");

        var reviewed = request.Reviewed;
        EnsureUncertainMatchesResolved(draft.ExtractedPayloadJson, reviewed.Lines);

        // Validate every referenced supplier/product/variant belongs to this tenant.
        string? supplierGstin = string.IsNullOrWhiteSpace(reviewed.SupplierGstin)
            ? null
            : reviewed.SupplierGstin.Trim().ToUpperInvariant();
        if (reviewed.SupplierId.HasValue)
        {
            var supplier = await _db.Set<Supplier>().AsNoTracking()
                .Where(s => s.TenantId == _scope.TenantId && s.Id == reviewed.SupplierId.Value)
                .Select(s => new { s.Gstin })
                .FirstOrDefaultAsync(ct)
                ?? throw new DomainValidationException("supplier_not_found", "The specified supplier was not found.");
            supplierGstin ??= supplier.Gstin;
        }

        var existingProductLines = reviewed.Lines.Where(l => l.NewProduct is null).ToList();
        var productIds = existingProductLines.Select(l => l.ProductId!.Value).Distinct().ToList();
        if (productIds.Count > 0)
        {
            var existingProductIds = await _db.Set<Product>().AsNoTracking()
                .Where(p => p.TenantId == _scope.TenantId && productIds.Contains(p.Id))
                .Select(p => p.Id)
                .ToListAsync(ct);
            var missingProduct = productIds.Except(existingProductIds).FirstOrDefault();
            if (missingProduct != Guid.Empty)
                throw new DomainValidationException("product_not_found", $"Product '{missingProduct}' was not found.");
        }

        var variantIds = existingProductLines.Where(l => l.ProductVariantId.HasValue).Select(l => l.ProductVariantId!.Value).Distinct().ToList();
        if (variantIds.Count > 0)
        {
            var existingVariants = await _db.Set<ProductVariant>().AsNoTracking()
                .Where(v => v.TenantId == _scope.TenantId && variantIds.Contains(v.Id))
                .Select(v => new { v.Id, v.ProductId })
                .ToDictionaryAsync(v => v.Id, v => v.ProductId, ct);

            foreach (var line in existingProductLines.Where(l => l.ProductVariantId.HasValue))
            {
                if (!existingVariants.TryGetValue(line.ProductVariantId!.Value, out var ownerProductId) || ownerProductId != line.ProductId!.Value)
                {
                    throw new DomainValidationException(
                        "variant_not_found",
                        $"Product variant '{line.ProductVariantId}' does not belong to product '{line.ProductId}'.");
                }
            }
        }

        var branchCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(_db, _scope.TenantId, draft.BranchId, ct);
        var (_, isInterState) = GstSupplyContext.Resolve(branchCaps.Branch.Gstin, supplierGstin, reviewed.PlaceOfSupplyStateCode);

        var lineSpecs = new List<PurchaseInvoiceLineSpec>(reviewed.Lines.Count);
        for (var i = 0; i < reviewed.Lines.Count; i++)
        {
            var line = reviewed.Lines[i];
            QuantityConversionResult converted;
            Guid specProductId;
            Guid? specVariantId;
            string? specHsn = line.HsnCode;
            decimal specGstRate = line.GstRate ?? 0m;

            if (line.NewProduct is not null)
            {
                var np = line.NewProduct;
                var effectiveUom = new EffectiveUom(
                    UnitOfMeasure.Normalize(np.UnitOfMeasure ?? line.Unit),
                    np.AllowDecimalQty);
                converted = QuantityRules.ConvertToBase(
                    line.Qty,
                    line.Unit,
                    effectiveUom,
                    allowZero: false,
                    fieldName: $"Line {i + 1} quantity");
                specProductId = Guid.NewGuid(); // Transient placeholder for preview allocation only; real Product.Id is created atomically on confirm.
                specVariantId = null;
                specGstRate = line.GstRate ?? np.GstRate;
                specHsn = !string.IsNullOrWhiteSpace(line.HsnCode) ? line.HsnCode : np.HsnCode;
            }
            else
            {
                specProductId = line.ProductId!.Value;
                specVariantId = line.ProductVariantId;
                converted = await UomResolutionHelper.ConvertToBaseAsync(
                    _db, _scope.TenantId, specProductId, specVariantId,
                    line.Qty, line.Unit, allowZero: false, fieldName: $"Line {i + 1} quantity", ct: ct);
            }

            lineSpecs.Add(new PurchaseInvoiceLineSpec(
                specProductId,
                specVariantId,
                converted.BaseQty,
                line.PurchaseRate,
                line.LineDiscount,
                specHsn,
                specGstRate,
                line.IsTaxCreditable));
        }

        var trimmedInvoiceNo = PurchaseInvoiceAllocator.TrimSupplierInvoiceNo(reviewed.SupplierInvoiceNo);
        var resolvedClassification = string.IsNullOrWhiteSpace(reviewed.DocumentClassification)
            ? PurchaseDocumentClassification.DefaultForInvoiceNo(trimmedInvoiceNo)
            : PurchaseDocumentClassification.NormalizeOrThrow(reviewed.DocumentClassification);
        if (string.Equals(resolvedClassification, PurchaseDocumentClassification.Invoiced, StringComparison.Ordinal)
            && trimmedInvoiceNo is null)
        {
            throw new DomainValidationException(
                "supplier_invoice_no_required",
                "Supplier invoice number is required when classifying a purchase invoice as INVOICED.");
        }

        var allocation = PurchaseInvoiceAllocator.Allocate(
            lineSpecs,
            reviewed.Freight,
            reviewed.PurchaseDiscount,
            reviewed.NonCreditableTax,
            reviewed.OtherAdjustments,
            isInterState);

        PurchaseInvoice.ValidatePrintedBillTotal(reviewed.PrintedBillTotal, allocation.TotalAmount);
        PurchaseInvoice.ValidateAndResolvePaymentTerms(
            allocation.TotalAmount,
            reviewed.AmountPaid,
            reviewed.PaymentMode,
            reviewed.PaymentAccountId);

        var normalizedReviewed = reviewed with
        {
            SupplierInvoiceNo = trimmedInvoiceNo,
            DocumentClassification = resolvedClassification,
            SupplierGstin = supplierGstin
        };
        var reviewedJson = JsonSerializer.Serialize(normalizedReviewed, JsonOptions);
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);

        draft.ApplyReview(
            reviewedPayloadJson: reviewedJson,
            supplierInvoiceNo: trimmedInvoiceNo,
            supplierName: normalizedReviewed.SupplierName,
            purchaseDate: normalizedReviewed.PurchaseDate,
            lineCount: normalizedReviewed.Lines.Count,
            computedTotalAmount: allocation.TotalAmount,
            reviewedByUserId: _scope.UserId,
            reviewedByDeviceId: deviceId,
            reviewedAt: _clock.UtcNow);

        await _audit.WriteAsync(
            draft.BranchId,
            action: "purchase_extraction_draft.reviewed",
            entityType: nameof(PurchaseExtractionDraft),
            entityId: draft.Id.ToString(),
            changes: new
            {
                draft.Status,
                draft.SupplierInvoiceNo,
                draft.PurchaseDate,
                draft.LineCount,
                draft.ComputedTotalAmount,
                draft.ReviewedByDeviceId
            },
            ct: ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainException("extraction_draft_stale_state", "This extraction draft was modified concurrently. Reload and try again.");
        }

        return PurchaseExtractionDraftMapper.ToDto(draft, attachment);
    }

    private static void EnsureUncertainMatchesResolved(
        string extractedPayloadJson,
        IReadOnlyList<ReviewedInvoiceLineInput> reviewedLines)
    {
        ExtractedInvoicePayload? extracted;
        try
        {
            extracted = JsonSerializer.Deserialize<ExtractedInvoicePayload>(extractedPayloadJson, JsonOptions);
        }
        catch (JsonException)
        {
            return;
        }

        if (extracted?.Lines is not { Count: > 0 })
            return;

        var uncertainByLine = extracted.Lines
            .Where(l => l.IsUncertain || l.MatchStatus is ExtractionMatchStatus.FuzzyMatch or ExtractionMatchStatus.Unmatched)
            .ToDictionary(l => l.LineNumber);

        if (uncertainByLine.Count == 0)
            return;

        foreach (var line in reviewedLines)
        {
            if (line.SourceLineNumber.HasValue && uncertainByLine.TryGetValue(line.SourceLineNumber.Value, out var orig))
            {
                var changedBinding = line.NewProduct is not null
                    || orig.MatchedProductId != line.ProductId
                    || orig.MatchedProductVariantId != line.ProductVariantId;
                if (!changedBinding && !line.UncertainMatchAcknowledged)
                {
                    throw new DomainValidationException(
                        "extraction_uncertain_match_unacknowledged",
                        $"Extracted line {orig.LineNumber} was flagged as uncertain ({orig.MatchStatus}). Re-match it or acknowledge it explicitly during review.");
                }
            }
            else if (!line.SourceLineNumber.HasValue && !line.UncertainMatchAcknowledged && line.NewProduct is null)
            {
                var matchingUncertain = uncertainByLine.Values.FirstOrDefault(u =>
                    u.MatchedProductId.HasValue
                    && u.MatchedProductId == line.ProductId
                    && u.MatchedProductVariantId == line.ProductVariantId);
                if (matchingUncertain is not null)
                {
                    throw new DomainValidationException(
                        "extraction_uncertain_match_unacknowledged",
                        $"Extracted line {matchingUncertain.LineNumber} was flagged as uncertain ({matchingUncertain.MatchStatus}). Re-match it or acknowledge it explicitly during review.");
                }
            }
        }
    }
}
