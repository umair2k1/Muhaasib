using FluentAssertions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Tests.Catalog;

public class ProductBarcodeTests
{
    [Fact]
    public void Create_WithValidManufacturerEan13_NormalizesAndDetectsFormat()
    {
        var ean = InternalBarcodeGenerator.GenerateEan13();
        var barcode = ProductBarcode.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            $"  {ean}  ",
            BarcodeTypes.Manufacturer);

        barcode.Barcode.Should().Be(ean);
        barcode.NormalizedBarcode.Should().Be(ean);
        barcode.BarcodeType.Should().Be(BarcodeTypes.Manufacturer);
        barcode.Format.Should().Be(BarcodeFormats.Ean13);
    }

    [Fact]
    public void Create_WithInvalidEan13CheckDigit_ThrowsDomainValidationException()
    {
        var valid = InternalBarcodeGenerator.GenerateEan13();
        var lastDigit = valid[^1] == '0' ? '1' : '0';
        var invalid = valid[..^1] + lastDigit;

        var act = () => ProductBarcode.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            invalid,
            BarcodeTypes.Manufacturer,
            BarcodeFormats.Ean13);

        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_barcode_value");
    }

    [Fact]
    public void Create_WithEmptyOrOversizedBarcode_ThrowsDomainValidationException()
    {
        var emptyAct = () => ProductBarcode.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "   ", BarcodeTypes.Manufacturer);
        emptyAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_barcode_value");

        var longCode = new string('A', 65);
        var longAct = () => ProductBarcode.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), longCode, BarcodeTypes.Manufacturer);
        longAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_barcode_value");
    }

    [Fact]
    public void InternalBarcodeGenerator_ProducesValidCode128AndEan13()
    {
        var code128 = InternalBarcodeGenerator.GenerateCode128("shop 1");
        code128.Should().StartWith("SHOP1-");

        var ean13 = InternalBarcodeGenerator.GenerateEan13();
        ean13.Should().StartWith("200");
        ean13.Length.Should().Be(13);
        InternalBarcodeGenerator.IsValidEan13(ean13).Should().BeTrue();

        var modules = InternalBarcodeGenerator.EncodeCode128B(code128);
        modules.Length.Should().BeGreaterThan(30);
        modules.First().Should().BeTrue();
        modules.Last().Should().BeTrue();
    }
}
