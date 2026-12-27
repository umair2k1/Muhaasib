using System.Text.Json;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Suppliers;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Purchasing;

namespace Muhaasib.Application.Purchasing.Extraction.ConfirmPurchaseExtractionDraft;

public sealed record ConfirmPurchaseExtractionDraftCommand(
    Guid DraftId,
    bool HumanConfirmed,
    uint ExpectedRowVersion,
    int ConfirmedLineCount,
    decimal ConfirmedTotalAmount,
    string? DuplicateOverrideReason = null)
    : IRequest<ConfirmPurchaseExtractionDraftResult>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.PurchasesManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "purchases.extraction_drafts.confirm";
    public bool IdempotencyRequired => false;
}

public sealed class ConfirmPurchaseExtractionDraftValidator : AbstractValidator<ConfirmPurchaseExtractionDraftCommand>
{
    public ConfirmPurchaseExtractionDraftValidator()
    {
        RuleFor(x => x.DraftId).NotEmpty();
        RuleFor(x => x.ConfirmedLineCount)
            .GreaterThan(0)
            .WithErrorCode("extraction_confirmation_mismatch")
            .WithMessage("Confirmed line count must be greater than zero.");
        RuleFor(x => x.ConfirmedTotalAmount)
            .GreaterThanOrEqualTo(0m)
            .WithErrorCode("extraction_confirmation_mismatch")
            .WithMessage("Confirmed total amount cannot be negative.");
    }
}

public sealed class ConfirmPurchaseExtractionDraftHandler
    : IRequestHandler<ConfirmPurchaseExtractionDraftCommand, ConfirmPurchaseExtractionDraftResult>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IAppDbContext _db;
    private readonly IInvoiceOcrModuleGate _gate;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInventoryStockService _stockService;
    private readonly ISupplierLedgerService _supplierLedger;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public ConfirmPurchaseExtractionDraftHandler(
        IAppDbContext db,
        IInvoiceOcrModuleGate gate,
        IAccessScope scope,
        IBranchContext branchContext,
        IInventoryStockService stockService,
        ISupplierLedgerService supplierLedger,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _gate = gate;
        _scope = scope;
        _branchContext = branchContext;
        _stockService = stockService;
        _supplierLedger = supplierLedger;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<ConfirmPurchaseExtractionDraftResult> Handle(ConfirmPurchaseExtractionDraftCommand request, CancellationToken ct)
    {
        await _gate.EnsureEnabledAsync(ct);

        var draft = await _db.Set<PurchaseExtractionDraft>()
            .FirstOrDefaultAsync(d => d.TenantId == _scope.TenantId && d.Id == request.DraftId, ct)
            ?? throw new DomainException("extraction_draft_not_found", $"Extraction draft '{request.DraftId}' was not found.");

        if (!_scope.HasBranchAccess(draft.BranchId))
            throw new DomainException("forbidden", "You do not have access to this branch's extraction drafts.");

        if (draft.RowVersion != request.ExpectedRowVersion)
            throw new DomainException("extraction_draft_stale_state", "This extraction draft was modified elsewhere. Reload and try again.");

        // Enforce explicit review, humanConfirmed == true, line count, and total checks before touching ledger.
        draft.EnsureReadyToConfirm(
            request.HumanConfirmed,
            request.ConfirmedLineCount,
            request.ConfirmedTotalAmount);

        if (_branchContext.CurrentBranchId.HasValue && _branchContext.CurrentBranchId.Value != draft.BranchId)
        {
            throw new DomainValidationException(
                "branch_context_mismatch",
                "Active branch context must match the extraction draft's receiving branch.");
        }

        var attachment = await _db.Set<DocumentAttachment>().AsNoTracking()
            .FirstOrDefaultAsync(
                a => a.TenantId == _scope.TenantId
                     && a.Id == draft.SourceAttachmentId
                     && a.OwnerType == DocumentOwnerType.PurchaseExtractionDraft
                     && a.OwnerId == draft.Id
                     && a.Status == DocumentAttachmentStatus.Active,
                ct)
            ?? throw new DomainValidationException(
                "extraction_source_attachment_missing",
                "The retained active source invoice document could not be verified for this extraction draft.");

        ReviewedInvoicePayload reviewed;
        try
        {
            reviewed = JsonSerializer.Deserialize<ReviewedInvoicePayload>(draft.ReviewedPayloadJson!, JsonOptions)
                ?? throw new DomainValidationException("invalid_extraction_draft_record", "Reviewed extraction payload is empty.");
        }
        catch (JsonException)
        {
            throw new DomainValidationException("invalid_extraction_draft_record", "Reviewed extraction payload JSON is malformed.");
        }

        var lineInputs = reviewed.Lines
            .Select(l => new PurchaseInvoiceLineInput(
                l.ProductId,
                l.Qty,
                l.PurchaseRate,
                l.ProductVariantId,
                l.LineDiscount,
                l.HsnCode,
                l.GstRate,
                l.IsTaxCreditable,
                l.Imeis,
                l.Unit,
                l.NewProduct))
            .ToList();

        var effectiveBranchContext = new FixedBranchContext(draft.BranchId);
        var effectiveOverrideReason = request.DuplicateOverrideReason ?? reviewed.DuplicateOverrideReason;

        var outcome = await PurchaseInvoicePostingService.PostAsync(
            _db,
            _scope,
            effectiveBranchContext,
            _stockService,
            _supplierLedger,
            _audit,
            _clock,
            _clientContext,
            _operationContext,
            new PurchaseInvoicePostRequest(
                PurchaseDate: reviewed.PurchaseDate,
                Lines: lineInputs,
                SupplierId: reviewed.SupplierId,
                SupplierName: reviewed.SupplierName,
                SupplierPhone: reviewed.SupplierPhone,
                SupplierAddress: reviewed.SupplierAddress,
                SupplierGstin: reviewed.SupplierGstin,
                SellerName: reviewed.SellerName,
                SellerPhone: reviewed.SellerPhone,
                SellerAddress: reviewed.SellerAddress,
                SupplierInvoiceNo: reviewed.SupplierInvoiceNo,
                DocumentClassification: reviewed.DocumentClassification,
                PlaceOfSupplyStateCode: reviewed.PlaceOfSupplyStateCode,
                Freight: reviewed.Freight,
                PurchaseDiscount: reviewed.PurchaseDiscount,
                NonCreditableTax: reviewed.NonCreditableTax,
                OtherAdjustments: reviewed.OtherAdjustments,
                PrintedBillTotal: reviewed.PrintedBillTotal,
                AmountPaid: reviewed.AmountPaid,
                PaymentMode: reviewed.PaymentMode,
                PaymentAccountId: reviewed.PaymentAccountId,
                SupplierPaymentApprovalRequestId: reviewed.SupplierPaymentApprovalRequestId,
                DuplicateOverrideReason: effectiveOverrideReason,
                ImportBatchId: null,
                MirrorSingleLinePaymentTerms: false,
                AuditAction: "purchase_invoice.created_from_ocr_draft",
                SourceExtractionDraftId: draft.Id,
                SourceAttachmentId: attachment.Id),
            ct);

        // Guard against GST/branch context drift between review and confirmation.
        if (Money.Round2(outcome.Invoice.TotalAmount) != Money.Round2(request.ConfirmedTotalAmount)
            || outcome.Invoice.Lines.Count != request.ConfirmedLineCount)
        {
            throw new DomainValidationException(
                "extraction_confirmation_mismatch",
                "Computed purchase invoice total or line count changed since review. Re-review the draft before confirming.");
        }

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        draft.ConfirmAndPost(
            humanConfirmed: request.HumanConfirmed,
            confirmedLineCount: request.ConfirmedLineCount,
            confirmedTotalAmount: request.ConfirmedTotalAmount,
            postedPurchaseInvoiceId: outcome.Invoice.Id,
            confirmedByUserId: _scope.UserId,
            confirmedByDeviceId: deviceId,
            confirmedAt: _clock.UtcNow);

        await _audit.WriteAsync(
            draft.BranchId,
            action: "purchase_extraction_draft.confirmed_posted",
            entityType: nameof(PurchaseExtractionDraft),
            entityId: draft.Id.ToString(),
            changes: new
            {
                draft.Status,
                draft.SourceAttachmentId,
                draft.PostedPurchaseInvoiceId,
                draft.ConfirmedByUserId,
                draft.ConfirmedByDeviceId,
                draft.ConfirmedAt,
                ConfirmedLineCount = request.ConfirmedLineCount,
                ConfirmedTotalAmount = Money.Round2(request.ConfirmedTotalAmount)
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

        return new ConfirmPurchaseExtractionDraftResult(
            PurchaseExtractionDraftMapper.ToDto(draft, attachment),
            outcome.Dto);
    }

    private sealed class FixedBranchContext : IBranchContext
    {
        public FixedBranchContext(Guid branchId) => CurrentBranchId = branchId;
        public Guid? CurrentBranchId { get; }
        public bool HasBranchContext => true;
    }
}
