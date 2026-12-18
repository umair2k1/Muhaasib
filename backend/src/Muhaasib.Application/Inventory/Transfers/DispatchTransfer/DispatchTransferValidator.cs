using FluentValidation;

namespace Muhaasib.Application.Inventory.Transfers.DispatchTransfer;

public class DispatchTransferValidator : AbstractValidator<DispatchTransferCommand>
{
    public DispatchTransferValidator()
    {
        RuleFor(x => x.TransferId)
            .NotEmpty().WithMessage("Transfer ID is required.");
    }
}
