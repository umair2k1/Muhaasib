using FluentValidation;

namespace Muhaasib.Application.Sales.CreditNotes;

public class CreateCreditNoteValidator : AbstractValidator<CreateCreditNoteCommand>
{
    public CreateCreditNoteValidator()
    {
        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("Reason is required.")
            .MaximumLength(Muhaasib.Domain.Sales.CreditNote.MaxReasonLength);

        RuleFor(x => x.PlaceOfSupplyStateCode)
            .Matches(@"^(0[1-9]|[12][0-9]|3[0-8]|97|99)$")
            .When(x => !string.IsNullOrWhiteSpace(x.PlaceOfSupplyStateCode))
            .WithMessage("PlaceOfSupplyStateCode must be a valid 2-digit Indian GST state code (01-38, 97, or 99).");

        When(x => x.IsNoBillReturn, () =>
        {
            RuleFor(x => x.OriginalSaleId)
                .Null().WithMessage("OriginalSaleId must be omitted for a no-bill return.");
            RuleFor(x => x.NoBillApprovalRequestId)
                .NotEmpty().WithMessage("Owner approval request ID is required for a no-bill return.");
            RuleFor(x => x.EvidenceNotes)
                .NotEmpty().WithMessage("Evidence details are required for a no-bill return.")
                .MaximumLength(Muhaasib.Domain.Sales.CreditNote.MaxEvidenceLength);
            RuleFor(x => x.NoBillLines)
                .NotEmpty().WithMessage("At least one return line is required for a no-bill return.");
            RuleForEach(x => x.NoBillLines).ChildRules(line =>
            {
                line.RuleFor(l => l.ItemName).NotEmpty();
                line.RuleFor(l => l.Qty).GreaterThan(0);
                line.RuleFor(l => l.UnitPrice).GreaterThanOrEqualTo(0);
                line.RuleFor(l => l.GstRate).GreaterThanOrEqualTo(0);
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
}
