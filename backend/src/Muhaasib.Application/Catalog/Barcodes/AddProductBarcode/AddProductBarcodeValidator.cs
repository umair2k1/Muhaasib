using FluentValidation;

namespace Muhaasib.Application.Catalog.Barcodes.AddProductBarcode;

public class AddProductBarcodeValidator : AbstractValidator<AddProductBarcodeCommand>
{
    public AddProductBarcodeValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty();
        RuleFor(x => x.VariantId).NotEmpty();
        RuleFor(x => x.Barcode).NotEmpty().MaximumLength(64);
    }
}
