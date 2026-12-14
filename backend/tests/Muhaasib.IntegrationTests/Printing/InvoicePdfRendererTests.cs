using System.Text;
using FluentAssertions;
using QuestPDF.Infrastructure;
using SixLabors.ImageSharp;
using Muhaasib.Infrastructure.Printing;

namespace Muhaasib.IntegrationTests.Printing;

public class InvoicePdfRendererTests
{
    static InvoicePdfRendererTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    [Fact]
    public void Render_WellFormedDto_ReturnsValidPdfBytes()
    {
        // (a) rendering a well-formed InvoicePdfDto returns a non-empty byte array starting with the PDF magic bytes (%PDF)
        var renderer = new InvoicePdfRenderer();
        var dto = new InvoicePdfDto(
            ShopName: "Super Mobile Hub",
            ShopAddress: "123 Main Street, Bangalore",
            ShopPhone: "9876543210",
            ShopEmail: "contact@supermobile.com",
            ShopGstin: "29ABCDE1234F1Z5",
            InvoiceNumber: "INV-2026-001",
            InvoiceType: "Tax Invoice",
            SaleDate: DateTimeOffset.UtcNow,
            CustomerName: "John Doe",
            CustomerGstin: "29AABCU9603R1ZM",
            Lines: new List<InvoicePdfLineDto>
            {
                new("iPhone 15 Pro", "8517", 1, 120000m, 101694.92m, 9152.54m, 9152.54m, "356789012345678", false)
            },
            TotalTaxable: 101694.92m,
            TotalCgst: 9152.54m,
            TotalSgst: 9152.54m,
            Discount: 0m,
            GrandTotal: 120000m,
            AmountPaid: 120000m,
            Balance: 0m,
            PaymentMode: "Cash",
            Description: "Retail Sale",
            IrnDisplay: null,
            IrnQrDataUrl: null
        );

        var bytes = renderer.Render(dto);

        bytes.Should().NotBeNull();
        bytes.Length.Should().BeGreaterThan(100);
        var header = Encoding.ASCII.GetString(bytes[..4]);
        header.Should().Be("%PDF");
    }

    [Fact]
    public void Render_EveryOptionalFieldNull_Succeeds()
    {
        // (b) rendering succeeds with EVERY optional field null (minimal walk-in cash sale, no GSTIN, no finance, no IRN)
        var renderer = new InvoicePdfRenderer();
        var dto = new InvoicePdfDto(
            ShopName: "Quick Mart",
            ShopAddress: null,
            ShopPhone: null,
            ShopEmail: null,
            ShopGstin: null,
            InvoiceNumber: "INV-0002",
            InvoiceType: "Invoice",
            SaleDate: DateTimeOffset.UtcNow,
            CustomerName: "Walk-in Customer",
            CustomerGstin: null,
            Lines: new List<InvoicePdfLineDto>
            {
                new("Screen Protector", null, 1, 100m, 84.75m, 7.625m, 7.625m, null, false)
            },
            TotalTaxable: 84.75m,
            TotalCgst: 7.625m,
            TotalSgst: 7.625m,
            Discount: 0m,
            GrandTotal: 100m,
            AmountPaid: 100m,
            Balance: 0m,
            PaymentMode: null,
            Description: null,
            IrnDisplay: null,
            IrnQrDataUrl: null
        );

        var bytes = renderer.Render(dto);

        bytes.Should().NotBeNull();
        bytes.Length.Should().BeGreaterThan(100);
        var header = Encoding.ASCII.GetString(bytes[..4]);
        header.Should().Be("%PDF");
    }

    [Fact]
    public void Render_GiftLineAndImeiLine_ProducesNonTrivialByteLengthComparedToSingleLine()
    {
        // (c) rendering with a gift line and an IMEI line both display their respective annotations correctly
        // (at minimum assert the render does not throw and produces a plausible non-trivial byte length
        // for a multi-line invoice vs. a single-line one)
        var renderer = new InvoicePdfRenderer();

        var singleLineDto = new InvoicePdfDto(
            ShopName: "Mobile Planet",
            ShopAddress: null,
            ShopPhone: null,
            ShopEmail: null,
            ShopGstin: null,
            InvoiceNumber: "INV-0003",
            InvoiceType: "Tax Invoice",
            SaleDate: DateTimeOffset.UtcNow,
            CustomerName: "Customer Single",
            CustomerGstin: null,
            Lines: new List<InvoicePdfLineDto>
            {
                new("Phone Case", "3926", 1, 500m, 423.73m, 38.135m, 38.135m, null, false)
            },
            TotalTaxable: 423.73m,
            TotalCgst: 38.135m,
            TotalSgst: 38.135m,
            Discount: 0m,
            GrandTotal: 500m,
            AmountPaid: 500m,
            Balance: 0m,
            PaymentMode: "Cash",
            Description: null,
            IrnDisplay: null,
            IrnQrDataUrl: null
        );

        var multiLineDto = new InvoicePdfDto(
            ShopName: "Kitchen Planet",
            ShopAddress: "Koramangala, Bangalore",
            ShopPhone: "9876543210",
            ShopEmail: "info@kitchenplanet.com",
            ShopGstin: "29ABCDE1234F1Z5",
            InvoiceNumber: "INV-0004",
            InvoiceType: "Tax Invoice",
            SaleDate: DateTimeOffset.UtcNow,
            CustomerName: "Customer Multi",
            CustomerGstin: "29AABCU9603R1ZM",
            Lines: new List<InvoicePdfLineDto>
            {
                new("Prestige Cooker", "7615", 1, 80000m, 67796.61m, 6101.695m, 6101.695m, "990011223344556", false),
                new("Free Serving Spoon Set", "7323", 1, 0m, 0m, 0m, 0m, null, true),
                new("Stainless Frypan", "7323", 1, 2000m, 1694.92m, 152.54m, 152.54m, null, false)
            },
            TotalTaxable: 69491.53m,
            TotalCgst: 6254.235m,
            TotalSgst: 6254.235m,
            Discount: 0m,
            GrandTotal: 82000m,
            AmountPaid: 82000m,
            Balance: 0m,
            PaymentMode: "Card",
            Description: null,
            IrnDisplay: null,
            IrnQrDataUrl: null
        );

        var singleBytes = renderer.Render(singleLineDto);
        var multiBytes = renderer.Render(multiLineDto);

        singleBytes.Should().NotBeNull();
        multiBytes.Should().NotBeNull();
        Encoding.ASCII.GetString(singleBytes[..4]).Should().Be("%PDF");
        Encoding.ASCII.GetString(multiBytes[..4]).Should().Be("%PDF");

        // Multi-line invoice with annotations produces a valid PDF
        multiBytes.Length.Should().BeGreaterThan(singleBytes.Length);
    }

    [Fact]
    public void Render_WithCustomLogoAndRemarks_SucceedsAndProducesValidPdf()
    {
        var renderer = new InvoicePdfRenderer();

        using var img = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(32, 32);
        using var ms = new MemoryStream();
        img.SaveAsPng(ms);
        var logoBytes = ms.ToArray();

        var dto = new InvoicePdfDto(
            ShopName: "Apex Kitchen & Home",
            ShopAddress: "45 Commercial Road, Indiranagar, Bangalore",
            ShopPhone: "9876501234",
            ShopEmail: "info@apexkitchen.in",
            ShopGstin: "29AAAAA0000A1Z5",
            InvoiceNumber: "INV-APEX-0099",
            InvoiceType: "Tax Invoice",
            SaleDate: DateTimeOffset.UtcNow,
            CustomerName: "Karthik Subramanian",
            CustomerGstin: "29BBBBB1111B1Z2",
            Lines: new List<InvoicePdfLineDto>
            {
                new("Preethi Zodiac 750W", "8509", 1, 8490m, 7194.92m, 647.54m, 647.54m, "359911223344556", false, "Mixer Grinder"),
                new("Thermosteel Flask", "9617", 1, 999m, 846.61m, 76.20m, 76.19m, null, false, "Kitchen Accessories")
            },
            TotalTaxable: 8041.53m,
            TotalCgst: 723.74m,
            TotalSgst: 723.73m,
            Discount: 0m,
            GrandTotal: 9489m,
            AmountPaid: 5000m,
            Balance: 4489m,
            PaymentMode: "Credit",
            Description: "Standard retail credit invoice",
            IrnDisplay: null,
            IrnQrDataUrl: null,
            LogoBytes: logoBytes,
            CustomerPhone: "9887766554"
        );

        var bytes = renderer.Render(dto);

        bytes.Should().NotBeNull();
        bytes.Length.Should().BeGreaterThan(500);
        Encoding.ASCII.GetString(bytes[..4]).Should().Be("%PDF");
    }

    [Theory]
    [InlineData(0, "Rupees Zero Only")]
    [InlineData(100, "Rupees One Hundred Only")]
    [InlineData(120000, "Rupees One Lakh Twenty Thousand Only")]
    [InlineData(50000.50, "Rupees Fifty Thousand and Fifty Paise Only")]
    [InlineData(10000000, "Rupees One Crore Only")]
    public void IndianCurrencyWords_ConvertsAmountsAccurately(decimal amount, string expected)
    {
        var result = IndianCurrencyWords.Convert(amount);
        result.Should().Be(expected);
    }
}
