using FluentValidation;

namespace Muhaasib.Application.Inventory.StockCounts;

public class ReconcileStockCountValidator : AbstractValidator<ReconcileStockCountCommand>
{
    public ReconcileStockCountValidator()
    {
        RuleFor(x => x.SessionId)
            .NotEmpty().WithMessage("Session ID is required.");
    }
}
