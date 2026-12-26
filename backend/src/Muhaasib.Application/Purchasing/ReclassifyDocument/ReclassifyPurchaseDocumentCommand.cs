using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Purchasing.GetPurchases;
using Muhaasib.Application.Purchasing.ReclassifyPurchaseInvoice;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Purchasing;

namespace Muhaasib.Application.Purchasing.ReclassifyDocument;

public record ReclassifyPurchaseDocumentCommand(
    Guid PurchaseId,
    string SupplierInvoiceNo,
    string Reason,
    uint? ExpectedRowVersion = null)
    : IRequest<PurchaseDto>, IRequiresPermission, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.PurchasesManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"purchases.reclassify_document:{PurchaseId}";
    public bool IdempotencyRequired => false;
}

public class ReclassifyPurchaseDocumentValidator : AbstractValidator<ReclassifyPurchaseDocumentCommand>
{
    public ReclassifyPurchaseDocumentValidator()
    {
        RuleFor(x => x.PurchaseId)
            .NotEmpty().WithMessage("PurchaseId is required.");

        RuleFor(x => x.SupplierInvoiceNo)
            .NotEmpty()
            .WithErrorCode("supplier_invoice_no_required")
            .WithMessage("Supplier invoice number is required to reclassify a purchase to INVOICED.")
            .Must(s => s is null || (!s.Contains('\0') && s.Trim().Length <= 100))
            .WithErrorCode("invalid_supplier_invoice_no")
            .WithMessage("Supplier invoice number cannot contain NUL characters or exceed 100 characters.");

        RuleFor(x => x.Reason)
            .NotEmpty()
            .WithErrorCode("reclassification_reason_required")
            .WithMessage("Reason is required when reclassifying a purchase document.")
            .MaximumLength(500)
            .WithErrorCode("invalid_reclassification_reason")
            .WithMessage("Reclassification reason cannot exceed 500 characters.")
            .Must(s => s is null || !s.Contains('\0'))
            .WithErrorCode("invalid_reclassification_reason")
            .WithMessage("Reclassification reason cannot contain NUL characters.");
    }
}

public class ReclassifyPurchaseDocumentHandler : IRequestHandler<ReclassifyPurchaseDocumentCommand, PurchaseDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;

    public ReclassifyPurchaseDocumentHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
    }

    public async Task<PurchaseDto> Handle(ReclassifyPurchaseDocumentCommand request, CancellationToken ct)
    {
        var purchase = await _db.Set<Purchase>()
            .FirstOrDefaultAsync(p => p.TenantId == _scope.TenantId && p.Id == request.PurchaseId, ct);

        PurchaseInvoice? invoice;
        if (purchase is not null)
        {
            invoice = await _db.Set<PurchaseInvoice>()
                .Include(pi => pi.Lines)
                .FirstOrDefaultAsync(pi => pi.TenantId == _scope.TenantId && pi.Id == purchase.PurchaseInvoiceId, ct);
        }
        else
        {
            invoice = await _db.Set<PurchaseInvoice>()
                .Include(pi => pi.Lines)
                .FirstOrDefaultAsync(pi => pi.TenantId == _scope.TenantId && pi.Id == request.PurchaseId, ct);
            purchase = invoice?.Lines.OrderBy(l => l.LineNumber).FirstOrDefault();
        }

        if (purchase is null || invoice is null)
            throw new DomainException("purchase_not_found", $"Purchase '{request.PurchaseId}' was not found.");

        if (invoice.Lines.Count > 1)
        {
            throw new DomainValidationException(
                "multi_line_invoice_reclassify_required",
                "Multi-line purchase invoices must be reclassified at the invoice header level (POST /api/purchases/invoices/{id}/reclassify-document).");
        }

        await ReclassifyPurchaseInvoiceHandler.EnsureLiveBranchPermissionAsync(_db, _scope, invoice.BranchId, ct);

        if (request.ExpectedRowVersion.HasValue && invoice.RowVersion != request.ExpectedRowVersion.Value)
        {
            throw new DomainValidationException(
                "purchase_stale_state",
                "This purchase was modified since you opened it. Please reload and try again.");
        }

        if (string.Equals(invoice.DocumentClassification, PurchaseDocumentClassification.Invoiced, StringComparison.Ordinal))
        {
            throw new DomainValidationException(
                "purchase_already_invoiced",
                "This purchase is already classified as INVOICED.");
        }

        var trimmedInvoiceNo = PurchaseInvoiceAllocator.TrimSupplierInvoiceNo(request.SupplierInvoiceNo)
            ?? throw new DomainValidationException(
                "supplier_invoice_no_required",
                "Supplier invoice number is required to reclassify a purchase to INVOICED.");
        var normalizedInvoiceNo = PurchaseInvoiceAllocator.NormalizeSupplierInvoiceNo(trimmedInvoiceNo)!;
        var now = _clock.UtcNow;

        if (invoice.SupplierId.HasValue)
        {
            await PurchaseInvoicePostingService.ResolveDuplicateHandlingAsync(
                _db,
                _scope,
                invoice.SupplierId.Value,
                trimmedInvoiceNo,
                normalizedInvoiceNo,
                invoice.FinancialYear,
                overrideReasonInput: null,
                invoice.ImportBatchId,
                excludeInvoiceId: invoice.Id,
                now,
                ct);
        }

        var previousClassification = invoice.DocumentClassification;
        var previousInvoiceNo = invoice.SupplierInvoiceNo;

        invoice.ReclassifyToInvoiced(trimmedInvoiceNo, _scope.UserId, now, request.Reason);

        await _audit.WriteAsync(
            branchId: invoice.BranchId,
            action: "purchase.document_reclassified",
            entityType: "Purchase",
            entityId: purchase.Id.ToString(),
            changes: new
            {
                PurchaseInvoiceId = invoice.Id,
                PreviousClassification = previousClassification,
                NewClassification = invoice.DocumentClassification,
                PreviousSupplierInvoiceNo = previousInvoiceNo,
                NewSupplierInvoiceNo = invoice.SupplierInvoiceNo,
                ReclassifiedByUserId = _scope.UserId,
                invoice.ReclassifiedAt,
                Reason = invoice.ReclassificationReason
            },
            ct: ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainValidationException(
                "purchase_stale_state",
                "This purchase was modified concurrently. Please reload and try again.");
        }
        catch (DbUpdateException ex) when (ApprovalThresholdHelper.IsUniqueViolationFor(ex, "ux_purchase_invoices_supplier_invoice_fy"))
        {
            throw new DomainException(
                "duplicate_supplier_invoice",
                $"Supplier invoice '{trimmedInvoiceNo}' already exists for this supplier in financial year {invoice.FinancialYear}.");
        }

        return new PurchaseDto(
            purchase.Id,
            purchase.BranchId,
            purchase.ProductId,
            purchase.Qty,
            purchase.PurchaseRate,
            purchase.SupplierId,
            purchase.SupplierName,
            purchase.SupplierPhone,
            purchase.SupplierAddress,
            purchase.SellerName,
            purchase.SellerPhone,
            purchase.SellerAddress,
            purchase.SupplierInvoiceNo,
            purchase.PurchaseDate,
            purchase.CreatedBy,
            purchase.CreatedAt,
            purchase.ProductVariantId,
            purchase.Freight,
            purchase.PurchaseDiscount,
            purchase.NonCreditableTax,
            purchase.OtherAdjustments,
            purchase.TotalLandedCost,
            purchase.RecognizedUnitCost,
            purchase.TotalAmount,
            purchase.AmountPaid,
            purchase.OutstandingAmount,
            purchase.PaymentMode,
            purchase.PaymentAccountId,
            purchase.DocumentClassification,
            purchase.ReclassifiedByUserId,
            purchase.ReclassifiedAt,
            purchase.ReclassificationReason,
            purchase.SupplierPaymentApprovalRequestId,
            invoice.RowVersion);
    }
}
