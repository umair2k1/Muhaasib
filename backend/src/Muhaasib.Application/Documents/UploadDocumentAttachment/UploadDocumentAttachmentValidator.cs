using FluentValidation;
using Muhaasib.Domain.Documents;

namespace Muhaasib.Application.Documents.UploadDocumentAttachment;

public sealed class UploadDocumentAttachmentValidator : AbstractValidator<UploadDocumentAttachmentCommand>
{
    public UploadDocumentAttachmentValidator()
    {
        RuleFor(x => x.OwnerId)
            .NotEmpty().WithMessage("Owner ID is required.");

        RuleFor(x => x.OwnerType)
            .NotEmpty()
            .Must(t => DocumentOwnerType.TryNormalize(t, out var canonical)
                       && canonical is DocumentOwnerType.Purchase or DocumentOwnerType.Expense)
            .WithMessage("Owner type must be PURCHASE or EXPENSE.");

        RuleFor(x => x.DeclaredContentType)
            .NotEmpty().WithMessage("Content type is required.");

        RuleFor(x => x.FileBytes)
            .NotNull().WithMessage("File content is required.")
            .Must(b => b is { Length: > 0 }).WithMessage("File content cannot be empty.");

        RuleFor(x => x.FileSha256)
            .NotEmpty()
            .Length(DocumentAttachment.Sha256HexLength);
    }
}
