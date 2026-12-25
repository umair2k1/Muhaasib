using FluentValidation;
using Muhaasib.Domain.Documents;

namespace Muhaasib.Application.Documents.ArchiveGeneratedDocument;

public sealed class ArchiveGeneratedDocumentValidator : AbstractValidator<ArchiveGeneratedDocumentCommand>
{
    public ArchiveGeneratedDocumentValidator()
    {
        RuleFor(x => x.OwnerId)
            .NotEmpty().WithMessage("Owner ID is required.");

        RuleFor(x => x.OwnerType)
            .NotEmpty()
            .Must(t => DocumentOwnerType.TryNormalize(t, out var canonical)
                       && canonical is DocumentOwnerType.SaleInvoice
                           or DocumentOwnerType.SupplierReturn
                           or DocumentOwnerType.CreditNote
                           or DocumentOwnerType.DebitNote
                           or DocumentOwnerType.DeliveryChallan
                           or DocumentOwnerType.PaymentReceipt
                           or DocumentOwnerType.Report)
            .WithMessage("Owner type must be SALE_INVOICE, SUPPLIER_RETURN, CREDIT_NOTE, DEBIT_NOTE, DELIVERY_CHALLAN, PAYMENT_RECEIPT, or REPORT.");

        RuleFor(x => x.DeclaredContentType)
            .NotEmpty()
            .Must(ct => string.Equals(ct?.Trim(), "application/pdf", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Archived generated documents must be PDF files.");

        RuleFor(x => x.FileBytes)
            .NotNull()
            .Must(b => b is { Length: > 0 }).WithMessage("Document content cannot be empty.");

        RuleFor(x => x.FileSha256)
            .NotEmpty()
            .Length(DocumentAttachment.Sha256HexLength);
    }
}
