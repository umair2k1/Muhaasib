using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Purchasing.GetPurchases;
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
            .WithMessage("Supplier invoice number is required to reclassify a purchase to INVOICED.");

        RuleFor(x => x.Reason)
            .NotEmpty()
            .WithErrorCode("reclassification_reason_required")
            .WithMessage("Reason is required when reclassifying a purchase document.")
            .MaximumLength(500)
            .WithErrorCode("invalid_reclassification_reason")
            .WithMessage("Reclassification reason cannot exceed 500 characters.");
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

        if (purchase is null)
            throw new DomainException("purchase_not_found", $"Purchase '{request.PurchaseId}' was not found.");

        if (!_scope.HasBranchAccess(purchase.BranchId))
            throw new DomainException("forbidden", "You do not have access to this purchase's location.");

        if (request.ExpectedRowVersion.HasValue && purchase.RowVersion != request.ExpectedRowVersion.Value)
        {
            throw new DomainValidationException(
                "purchase_stale_state",
                "This purchase was modified since you opened it. Please reload and try again.");
        }

        var previousClassification = purchase.DocumentClassification;
        var previousInvoiceNo = purchase.SupplierInvoiceNo;

        purchase.ReclassifyToInvoiced(
            request.SupplierInvoiceNo,
            _scope.UserId,
            _clock.UtcNow,
            request.Reason);

        await _audit.WriteAsync(
            branchId: purchase.BranchId,
            action: "purchase.document_reclassified",
            entityType: "Purchase",
            entityId: purchase.Id.ToString(),
            changes: new
            {
                PreviousClassification = previousClassification,
                NewClassification = purchase.DocumentClassification,
                PreviousSupplierInvoiceNo = previousInvoiceNo,
                NewSupplierInvoiceNo = purchase.SupplierInvoiceNo,
                ReclassifiedByUserId = _scope.UserId,
                purchase.ReclassifiedAt,
                Reason = purchase.ReclassificationReason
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
            purchase.RowVersion);
    }
}
