using FluentValidation;

namespace Muhaasib.Application.Catalog.Products.CreateProduct;

public class CreateProductValidator : AbstractValidator<CreateProductCommand>
{
    public CreateProductValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Product name is required.");

        RuleFor(x => x.Category)
            .Must(c => c!.Trim().Length <= 100)
            .WithErrorCode("invalid_product_category")
            .WithMessage("Product category must be 100 characters or fewer.")
            .When(x => !string.IsNullOrWhiteSpace(x.Category));

        RuleFor(x => x.Mrp)
            .GreaterThanOrEqualTo(0)
            .WithErrorCode("invalid_mrp")
            .WithMessage("MRP cannot be negative.")
            .When(x => x.Mrp.HasValue);

        RuleFor(x => x.ExchangePrice)
            .GreaterThanOrEqualTo(0)
            .WithErrorCode("invalid_exchange_price")
            .WithMessage("Exchange price cannot be negative.")
            .When(x => x.ExchangePrice.HasValue);

        RuleForEach(x => x.Variants).ChildRules(v =>
        {
            v.RuleFor(i => i.Sku).NotEmpty().MaximumLength(64);
            v.RuleFor(i => i.Name).NotEmpty().MaximumLength(150);
            v.RuleFor(i => i.SellPrice).GreaterThanOrEqualTo(0);
            v.RuleFor(i => i.PurchasePrice).GreaterThanOrEqualTo(0);
            v.RuleFor(i => i.Mrp).GreaterThanOrEqualTo(0).When(i => i.Mrp.HasValue);
            v.RuleFor(i => i.ExchangePrice).GreaterThanOrEqualTo(0).When(i => i.ExchangePrice.HasValue);
        });

        RuleFor(x => x.SellPrice)
            .GreaterThanOrEqualTo(0)
            .WithMessage("Sell price cannot be negative.");

        RuleFor(x => x.PurchasePrice)
            .GreaterThanOrEqualTo(0)
            .WithMessage("Purchase price cannot be negative.");

        RuleFor(x => x.GstRate)
            .GreaterThanOrEqualTo(0)
            .WithMessage("GST rate cannot be negative.");
    }
}
