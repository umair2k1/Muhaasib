using FluentValidation;
using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Suppliers;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Purchasing.CreatePurchaseInvoice;

public record CreatePurchaseInvoiceCommand(
    DateOnly PurchaseDate,
    IReadOnlyList<PurchaseInvoiceLineInput> Lines,
    Guid? SupplierId = null,
    string? SupplierName = null,
    string? SupplierPhone = null,
    string? SupplierAddress = null,
    string? SupplierGstin = null,
    string? SellerName = null,
    string? SellerPhone = null,
    string? SellerAddress = null,
    string? SupplierInvoiceNo = null,
    string? DocumentClassification = null,
    string? PlaceOfSupplyStateCode = null,
    decimal Freight = 0m,
    decimal PurchaseDiscount = 0m,
    decimal NonCreditableTax = 0m,
    decimal OtherAdjustments = 0m,
    decimal? PrintedBillTotal = null,
    decimal AmountPaid = 0m,
    string? PaymentMode = null,
    Guid? PaymentAccountId = null,
    Guid? SupplierPaymentApprovalRequestId = null,
    string? DuplicateOverrideReason = null,
    Guid? SourceExtractionDraftId = null)
    : IRequest<PurchaseInvoiceDto>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.PurchasesManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "purchases.create_invoice";
    public bool IdempotencyRequired => false;
}

public class CreatePurchaseInvoiceValidator : AbstractValidator<CreatePurchaseInvoiceCommand>
{
    public CreatePurchaseInvoiceValidator()
    {
        RuleFor(x => x.Lines)
            .NotEmpty()
            .WithErrorCode("purchase_lines_required")
            .WithMessage("A purchase invoice must contain at least one line item.");

        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l)
                .Must(l => (l.ProductId.HasValue && l.ProductId.Value != Guid.Empty) ^ (l.NewProduct is not null))
                .WithErrorCode("invalid_inline_product")
                .WithMessage("Each line must specify either an existing ProductId or a NewProduct object, not both.");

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
                .WithErrorCode("invalid_variant_id")
                .WithMessage("Product variant ID cannot be empty.");

            line.RuleFor(l => l.Qty)
                .GreaterThan(0m)
                .WithErrorCode("invalid_quantity")
                .WithMessage("Line quantity must be positive.")
                .Must(QuantityRules.HasValidScale)
                .WithErrorCode("invalid_quantity_precision")
                .WithMessage("Line quantity cannot have more than 3 decimal places.");

            line.RuleFor(l => l.PurchaseRate)
                .GreaterThanOrEqualTo(0m)
                .WithErrorCode("invalid_purchase_rate")
                .WithMessage("Line purchase rate cannot be negative.");

            line.RuleFor(l => l.LineDiscount)
                .GreaterThanOrEqualTo(0m)
                .WithErrorCode("invalid_line_discount")
                .WithMessage("Line discount cannot be negative.");

            line.RuleFor(l => l.GstRate)
                .InclusiveBetween(0m, 100m)
                .When(l => l.GstRate.HasValue)
                .WithErrorCode("invalid_gst_rate")
                .WithMessage("GST rate must be between 0 and 100.");

            line.RuleFor(l => l.HsnCode)
                .Must(h => h is null || (!h.Contains('\0') && h.Trim().Length <= 32))
                .WithErrorCode("invalid_hsn_code")
                .WithMessage("HSN code cannot contain NUL characters or exceed 32 characters.");
        });

        RuleFor(x => x.Freight)
            .GreaterThanOrEqualTo(0m)
            .WithErrorCode("invalid_freight")
            .WithMessage("Freight cannot be negative.");

        RuleFor(x => x.PurchaseDiscount)
            .GreaterThanOrEqualTo(0m)
            .WithErrorCode("invalid_purchase_discount")
            .WithMessage("Purchase discount cannot be negative.");

        RuleFor(x => x.NonCreditableTax)
            .GreaterThanOrEqualTo(0m)
            .WithErrorCode("invalid_non_creditable_tax")
            .WithMessage("Non-creditable tax cannot be negative.");

        RuleFor(x => x.PrintedBillTotal)
            .Must(v => !v.HasValue || v.Value >= 0m)
            .WithErrorCode("invalid_printed_bill_total")
            .WithMessage("Printed bill total cannot be negative.");

        RuleFor(x => x.AmountPaid)
            .GreaterThanOrEqualTo(0m)
            .WithErrorCode("invalid_payment_amount")
            .WithMessage("Amount paid cannot be negative.");

        RuleFor(x => x.PaymentAccountId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithErrorCode("invalid_payment_account_id")
            .WithMessage("Payment account ID cannot be empty.");

        RuleFor(x => x.SupplierPaymentApprovalRequestId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithErrorCode("invalid_approval_record")
            .WithMessage("SupplierPaymentApprovalRequestId cannot be empty.");

        RuleFor(x => x.DocumentClassification)
            .Must(dc => string.IsNullOrWhiteSpace(dc) || PurchaseDocumentClassification.IsValid(dc))
            .WithErrorCode("invalid_document_classification")
            .WithMessage("DocumentClassification must be INVOICED, UNBILLED, or NO_FORMAL_INVOICE.");

        RuleFor(x => x.SupplierInvoiceNo)
            .NotEmpty()
            .When(x => !string.IsNullOrWhiteSpace(x.DocumentClassification)
                && PurchaseDocumentClassification.TryNormalize(x.DocumentClassification, out var dc)
                && string.Equals(dc, PurchaseDocumentClassification.Invoiced, StringComparison.Ordinal))
            .WithErrorCode("supplier_invoice_no_required")
            .WithMessage("Supplier invoice number is required when classifying a purchase invoice as INVOICED.");

        RuleFor(x => x.SupplierInvoiceNo)
            .Must(s => s is null || (!s.Contains('\0') && s.Trim().Length <= 100))
            .WithErrorCode("invalid_supplier_invoice_no")
            .WithMessage("Supplier invoice number cannot contain NUL characters or exceed 100 characters.");

        RuleFor(x => x.DuplicateOverrideReason)
            .Must(s => s is null || (!s.Contains('\0') && s.Trim().Length <= 500))
            .WithErrorCode("invalid_duplicate_override_reason")
            .WithMessage("Duplicate override reason cannot contain NUL characters or exceed 500 characters.");

        RuleFor(x => x)
            .Must(x =>
            {
                var paid = Money.Round2(x.AmountPaid);
                if (paid > 0m)
                {
                    if (string.IsNullOrWhiteSpace(x.PaymentMode) || !SupplierPaymentMode.IsValid(x.PaymentMode))
                        return false;
                    return !string.Equals(SupplierPaymentMode.Normalize(x.PaymentMode), SupplierPaymentMode.Credit, StringComparison.Ordinal);
                }

                if (string.IsNullOrWhiteSpace(x.PaymentMode))
                    return true;

                return SupplierPaymentMode.IsValid(x.PaymentMode)
                    && string.Equals(SupplierPaymentMode.Normalize(x.PaymentMode), SupplierPaymentMode.Credit, StringComparison.Ordinal);
            })
            .WithErrorCode("invalid_payment_mode")
            .WithMessage("Payment mode must be a valid non-Credit mode when amount paid > 0, and Credit (or omitted) when amount paid = 0.");

        RuleFor(x => x)
            .Must(x =>
            {
                if (x.Lines is null || x.Lines.Count == 0)
                    return true;
                // When any line specifies a non-base Unit or lacks a resolved ProductId, defer comparison until handler validation/UoM conversion.
                if (x.Lines.Any(l => !string.IsNullOrWhiteSpace(l.Unit) || l.NewProduct is not null || !l.ProductId.HasValue))
                    return true;
                try
                {
                    var specs = x.Lines
                        .Select(l => new PurchaseInvoiceLineSpec(
                            l.ProductId!.Value, l.ProductVariantId, l.Qty, l.PurchaseRate,
                            l.LineDiscount, l.HsnCode, l.GstRate ?? 0m, l.IsTaxCreditable))
                        .ToList();
                    var allocation = PurchaseInvoiceAllocator.Allocate(
                        specs, x.Freight, x.PurchaseDiscount, x.NonCreditableTax, x.OtherAdjustments, isInterState: false);
                    return Money.Round2(x.AmountPaid) <= allocation.TotalAmount;
                }
                catch (DomainValidationException)
                {
                    return true;
                }
            })
            .WithErrorCode("payment_exceeds_total")
            .WithMessage("Amount paid cannot exceed total invoice amount.");
    }
}

public class CreatePurchaseInvoiceHandler : IRequestHandler<CreatePurchaseInvoiceCommand, PurchaseInvoiceDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInventoryStockService _stockService;
    private readonly ISupplierLedgerService _supplierLedger;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public CreatePurchaseInvoiceHandler(
        IAppDbContext db,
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
        _scope = scope;
        _branchContext = branchContext;
        _stockService = stockService;
        _supplierLedger = supplierLedger;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<PurchaseInvoiceDto> Handle(CreatePurchaseInvoiceCommand request, CancellationToken ct)
    {
        if (request.SourceExtractionDraftId.HasValue)
        {
            throw new DomainValidationException(
                "extraction_draft_direct_post_forbidden",
                "AI-extracted drafts cannot be posted directly. Review and confirm them via /api/purchases/extraction-drafts/{id}/confirm.");
        }

        var outcome = await PurchaseInvoicePostingService.PostAsync(
            _db,
            _scope,
            _branchContext,
            _stockService,
            _supplierLedger,
            _audit,
            _clock,
            _clientContext,
            _operationContext,
            new PurchaseInvoicePostRequest(
                PurchaseDate: request.PurchaseDate,
                Lines: request.Lines,
                SupplierId: request.SupplierId,
                SupplierName: request.SupplierName,
                SupplierPhone: request.SupplierPhone,
                SupplierAddress: request.SupplierAddress,
                SupplierGstin: request.SupplierGstin,
                SellerName: request.SellerName,
                SellerPhone: request.SellerPhone,
                SellerAddress: request.SellerAddress,
                SupplierInvoiceNo: request.SupplierInvoiceNo,
                DocumentClassification: request.DocumentClassification,
                PlaceOfSupplyStateCode: request.PlaceOfSupplyStateCode,
                Freight: request.Freight,
                PurchaseDiscount: request.PurchaseDiscount,
                NonCreditableTax: request.NonCreditableTax,
                OtherAdjustments: request.OtherAdjustments,
                PrintedBillTotal: request.PrintedBillTotal,
                AmountPaid: request.AmountPaid,
                PaymentMode: request.PaymentMode,
                PaymentAccountId: request.PaymentAccountId,
                SupplierPaymentApprovalRequestId: request.SupplierPaymentApprovalRequestId,
                DuplicateOverrideReason: request.DuplicateOverrideReason,
                ImportBatchId: null,
                MirrorSingleLinePaymentTerms: false,
                AuditAction: "purchase_invoice.created"),
            ct);

        return outcome.Dto;
    }
}
