using FluentValidation;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Purchasing.StockIn;

public class StockInValidator : AbstractValidator<StockInCommand>
{
    public StockInValidator()
    {
        RuleFor(x => x.ProductId)
            .NotEmpty().WithMessage("Product ID is required.");

        RuleFor(x => x.Qty)
            .GreaterThan(0).WithMessage("Purchase quantity must be positive.");

        RuleFor(x => x.PurchaseRate)
            .GreaterThanOrEqualTo(0).WithMessage("Purchase rate cannot be negative.");

        RuleFor(x => x.Freight)
            .GreaterThanOrEqualTo(0).WithMessage("Freight cannot be negative.");

        RuleFor(x => x.PurchaseDiscount)
            .GreaterThanOrEqualTo(0).WithMessage("Purchase discount cannot be negative.");

        RuleFor(x => x.NonCreditableTax)
            .GreaterThanOrEqualTo(0).WithMessage("Non-creditable tax cannot be negative.");

        RuleFor(x => x)
            .Must(x => TryComputeAllocatedTotal(x, out _))
            .WithErrorCode("invalid_landed_cost")
            .WithMessage("Total landed purchase cost cannot be negative.")
            .When(x => x.Qty > 0 && x.PurchaseRate >= 0m && x.Freight >= 0m && x.PurchaseDiscount >= 0m && x.NonCreditableTax >= 0m);

        RuleFor(x => x.AmountPaid)
            .GreaterThanOrEqualTo(0m)
            .WithErrorCode("invalid_payment_amount")
            .WithMessage("Amount paid cannot be negative.");

        RuleFor(x => x)
            .Must(x => !TryComputeAllocatedTotal(x, out var total) || Money.Round2(x.AmountPaid) <= total)
            .WithErrorCode("payment_exceeds_total")
            .WithMessage("Amount paid cannot exceed total purchase amount.");

        RuleFor(x => x.PaymentAccountId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithErrorCode("invalid_payment_account_id")
            .WithMessage("Payment account ID cannot be empty.");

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
            .WithMessage("Supplier invoice number is required when classifying a purchase as INVOICED.");

        RuleFor(x => x.SupplierInvoiceNo)
            .Must(s => s is null || !s.Contains('\0'))
            .WithErrorCode("invalid_supplier_invoice_no")
            .WithMessage("Supplier invoice number cannot contain NUL characters.");

        RuleFor(x => x.SupplierPaymentApprovalRequestId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithErrorCode("invalid_approval_record")
            .WithMessage("SupplierPaymentApprovalRequestId cannot be empty.");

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

        When(x => x.Imeis != null && x.Imeis.Count > 0, () =>
        {
            RuleFor(x => x)
                .Must(x => x.Imeis!.Count == x.Qty)
                .WithMessage("The number of IMEIs must exactly match the purchase quantity.");

            RuleForEach(x => x.Imeis)
                .NotEmpty().WithMessage("IMEI cannot be empty.");

            RuleFor(x => x.Imeis)
                .Must(imeis => imeis == null || imeis.Distinct(StringComparer.OrdinalIgnoreCase).Count() == imeis.Count)
                .WithMessage("Duplicate IMEI submitted in the same request.");
        });
    }

    private static bool TryComputeAllocatedTotal(StockInCommand cmd, out decimal totalLandedCost)
    {
        try
        {
            var allocation = new LandedCostBreakdown(
                    cmd.Freight,
                    cmd.PurchaseDiscount,
                    cmd.NonCreditableTax,
                    cmd.OtherAdjustments)
                .Allocate(cmd.Qty, cmd.PurchaseRate);
            totalLandedCost = allocation.TotalLandedCost;
            return true;
        }
        catch (DomainValidationException)
        {
            totalLandedCost = 0m;
            return false;
        }
    }
}
