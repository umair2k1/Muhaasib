using FluentValidation;

namespace Muhaasib.Application.Sales.CreditNotes;

public class CreateCreditNoteValidator : AbstractValidator<CreateCreditNoteCommand>
{
    public CreateCreditNoteValidator()
    {
        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("Reason is required.")
            .MaximumLength(Muhaasib.Domain.Sales.CreditNote.MaxReasonLength)
            .Must(NoNul).WithMessage("Reason must not contain NUL characters.");

        RuleFor(x => x.PlaceOfSupplyStateCode)
            .Matches(@"^(0[1-9]|[12][0-9]|3[0-8]|97|99)$")
            .When(x => !string.IsNullOrWhiteSpace(x.PlaceOfSupplyStateCode))
            .WithMessage("PlaceOfSupplyStateCode must be a valid 2-digit Indian GST state code (01-38, 97, or 99).");

        RuleFor(x => x.CustomerName)
            .MaximumLength(200)
            .Must(NoNul).WithMessage("CustomerName must not contain NUL characters.");
        RuleFor(x => x.CustomerGstin)
            .MaximumLength(20)
            .Must(NoNul).WithMessage("CustomerGstin must not contain NUL characters.");

        When(x => x.IsNoBillReturn, () =>
        {
            RuleFor(x => x.OriginalSaleId)
                .Null().WithMessage("OriginalSaleId must be omitted for a no-bill return.");
            RuleFor(x => x.NoBillApprovalRequestId)
                .NotEmpty().WithMessage("Owner approval request ID is required for a no-bill return.");
            RuleFor(x => x.EvidenceNotes)
                .NotEmpty().WithMessage("Evidence details are required for a no-bill return.")
                .MaximumLength(Muhaasib.Domain.Sales.CreditNote.MaxEvidenceLength)
                .Must(NoNul).WithMessage("Evidence details must not contain NUL characters.");
            RuleFor(x => x.NoBillLines)
                .NotEmpty().WithMessage("At least one return line is required for a no-bill return.");
            RuleForEach(x => x.NoBillLines).ChildRules(line =>
            {
                line.RuleFor(l => l.ItemName)
                    .NotEmpty()
                    .MaximumLength(200)
                    .Must(NoNul).WithMessage("ItemName must not contain NUL characters.");
                line.RuleFor(l => l.Category)
                    .MaximumLength(100)
                    .Must(NoNul).WithMessage("Category must not contain NUL characters.");
                line.RuleFor(l => l.HsnCode)
                    .MaximumLength(32)
                    .Must(NoNul).WithMessage("HsnCode must not contain NUL characters.");
                line.RuleFor(l => l.Imei)
                    .MaximumLength(128)
                    .Must(NoNul).WithMessage("Imei must not contain NUL characters.");
                line.RuleFor(l => l.Qty).GreaterThan(0);
                line.RuleFor(l => l.UnitPrice).GreaterThanOrEqualTo(0);
                line.RuleFor(l => l.GstRate)
                    .InclusiveBetween(0m, 100m)
                    .Must(r => decimal.Round(r, 2) == r)
                    .WithMessage("GstRate must be between 0 and 100 with at most 2 decimal places.");
            });
        });

        When(x => !x.IsNoBillReturn, () =>
        {
            RuleFor(x => x.OriginalSaleId)
                .NotEmpty().WithMessage("OriginalSaleId is required unless IsNoBillReturn is true.");
            RuleFor(x => x.RefundAmount)
                .GreaterThan(0)
                .When(x => x.RefundAmount.HasValue);
        });
    }

    private static bool NoNul(string? value) => value is null || !value.Contains('\0');
}
