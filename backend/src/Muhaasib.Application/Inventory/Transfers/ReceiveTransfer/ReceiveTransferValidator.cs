using FluentValidation;

namespace Muhaasib.Application.Inventory.Transfers.ReceiveTransfer;

public class ReceiveTransferValidator : AbstractValidator<ReceiveTransferCommand>
{
    public ReceiveTransferValidator()
    {
        RuleFor(x => x.TransferId)
            .NotEmpty().WithMessage("Transfer ID is required.");

        When(x => x.ReceivedQty.HasValue, () =>
        {
            RuleFor(x => x.ReceivedQty!.Value)
                .GreaterThanOrEqualTo(0).WithMessage("Received quantity cannot be negative.");
        });

        RuleFor(x => x.DamagedQty)
            .GreaterThanOrEqualTo(0).WithMessage("Damaged quantity cannot be negative.");

        RuleFor(x => x.ShortQty)
            .GreaterThanOrEqualTo(0).WithMessage("Shortage quantity cannot be negative.");

        When(x => x.DamagedQty > 0 || x.ShortQty > 0 || x.CloseRemainderAsShortage, () =>
        {
            RuleFor(x => x.DiscrepancyReason)
                .NotEmpty().WithMessage("A discrepancy reason is required when recording damaged or short stock.")
                .MaximumLength(500);
        });

        When(x => x.Notes != null, () =>
        {
            RuleFor(x => x.Notes!)
                .MaximumLength(1000);
        });
    }
}
