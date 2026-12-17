using FluentValidation;

namespace Muhaasib.Application.Catalog.Products.UpdateProductVariant;

public class UpdateProductVariantValidator : AbstractValidator<UpdateProductVariantCommand>
{
    public UpdateProductVariantValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty();
        RuleFor(x => x.VariantId).NotEmpty();
        RuleFor(x => x.Sku).NotEmpty().MaximumLength(64).When(x => x.Sku != null);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150).When(x => x.Name != null);
        RuleFor(x => x.SellPrice).GreaterThanOrEqualTo(0).When(x => x.SellPrice.HasValue);
        RuleFor(x => x.PurchasePrice).GreaterThanOrEqualTo(0).When(x => x.PurchasePrice.HasValue);
    }
}
