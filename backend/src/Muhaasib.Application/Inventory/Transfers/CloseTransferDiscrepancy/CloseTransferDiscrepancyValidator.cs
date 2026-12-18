using FluentValidation;

namespace Muhaasib.Application.Inventory.Transfers.CloseTransferDiscrepancy;

public class CloseTransferDiscrepancyValidator : AbstractValidator<CloseTransferDiscrepancyCommand>
{
    public CloseTransferDiscrepancyValidator()
    {
        RuleFor(x => x.TransferId)
            .NotEmpty().WithMessage("Transfer ID is required.");

        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("A discrepancy reason is required.")
            .MaximumLength(500);
    }
}
