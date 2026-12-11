using System.Text;
using FluentAssertions;
using QuestPDF.Infrastructure;
using SixLabors.ImageSharp;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Reporting.InventoryExport;
using Muhaasib.Infrastructure.Printing;

namespace Muhaasib.IntegrationTests.Printing;

public class ReportPdfRendererTests
{
    static ReportPdfRendererTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    [Fact]
    public void RenderDailySales_FullData_ProducesValidPdf()
    {
        // (a) rendering a daily sales report with full seeded data succeeds and produces valid PDF bytes
        var renderer = new ReportPdfRenderer();
        var dto = new DailySalesReportDto(
            Date: DateOnly.FromDateTime(DateTime.UtcNow),
            Sales: new SalesSummaryDto(
                Revenue: 150000m,
                BuyingCost: 120000m,
                Profit: 30000m,
                GstCollected: 22881.36m,
                InvoiceCount: 5,
                ItemsSold: 7
            ),
            Inventory: new InventorySummaryDto(
                TotalStockVolume: 120,
                StockWorthAtCost: 850000m,
                RetailValuation: 1100000m,
                LowStockCount: 4,
                OutOfStockCount: 1
            ),
            Payments: new PaymentBreakdownDto(
                Cash: 50000m,
                Upi: 60000m,
                Finance: 40000m,
                Other: 0m,
                Total: 150000m
            ),
            ByCategory: new List<CategorySalesDto>
            {
                new("NewPhone", 100000m, 2),
                new("Accessory", 30000m, 4)
            },
            ItemizedLog: new List<ItemizedSaleLineDto>
            {
                new("INV-001", DateOnly.FromDateTime(DateTime.UtcNow), "John Doe", "Galaxy S24", 1, 80000m, 65000m, 12203.39m, "354455667788990", "Cash"),
                new("INV-002", DateOnly.FromDateTime(DateTime.UtcNow), "Jane Smith", "Case Cover", 2, 2000m, 1200m, 305.08m, null, "UPI")
            },
            CollectedAmount: 150000m,
            OutstandingAmount: 0m
        );

        var bytes = renderer.RenderDailySales(dto, "Super Mobile Central");

        bytes.Should().NotBeNull();
        bytes.Length.Should().BeGreaterThan(100);
        var magic = Encoding.ASCII.GetString(bytes[..4]);
        magic.Should().Be("%PDF");
    }

    [Fact]
    public void RenderInventoryExport_PhysicalItems_ProducesValidPdf()
    {
        var renderer = new ReportPdfRenderer();
        var dto = new InventoryExportDto(
            PhysicalItems: new List<PhysicalInventoryExportRowDto>
            {
                new("iPhone 15", "NewPhone", 15, 65000m, 75000m, 18m, "8517", "Apple India", "351122334455667 +14 more"),
                new("Type-C Cable", "Accessory", 50, 200m, 500m, 18m, "8544", "Cable Hub", null)
            }
        );

        var bytes = renderer.RenderInventoryExport(dto, "Super Mobile Central");

        bytes.Should().NotBeNull();
        bytes.Length.Should().BeGreaterThan(100);
        var magic = Encoding.ASCII.GetString(bytes[..4]);
        magic.Should().Be("%PDF");
    }

    [Fact]
    public void Render_EmptyCollections_SucceedsWithoutThrowing()
    {
        // (c) rendering with EMPTY itemized logs / empty inventory lists (a quiet day/empty catalog) still succeeds without throwing
        var renderer = new ReportPdfRenderer();

        var emptyDailySales = new DailySalesReportDto(
            Date: DateOnly.FromDateTime(DateTime.UtcNow),
            Sales: new SalesSummaryDto(0m, 0m, 0m, 0m, 0, 0),
            Inventory: new InventorySummaryDto(0, 0m, 0m, 0, 0),
            Payments: new PaymentBreakdownDto(0m, 0m, 0m, 0m, 0m),
            ByCategory: Array.Empty<CategorySalesDto>(),
            ItemizedLog: Array.Empty<ItemizedSaleLineDto>(),
            CollectedAmount: 0m,
            OutstandingAmount: 0m
        );

        var dailySalesBytes = renderer.RenderDailySales(emptyDailySales);
        dailySalesBytes.Should().NotBeNull();
        dailySalesBytes.Length.Should().BeGreaterThan(100);
        Encoding.ASCII.GetString(dailySalesBytes[..4]).Should().Be("%PDF");

        var emptyInventory = new InventoryExportDto(
            PhysicalItems: Array.Empty<PhysicalInventoryExportRowDto>()
        );

        var inventoryBytes = renderer.RenderInventoryExport(emptyInventory);
        inventoryBytes.Should().NotBeNull();
        inventoryBytes.Length.Should().BeGreaterThan(100);
        Encoding.ASCII.GetString(inventoryBytes[..4]).Should().Be("%PDF");
    }

    [Fact]
    public void RenderDailySales_WithShopBrandingAndLogoBytes_ProducesValidPdf()
    {
        var renderer = new ReportPdfRenderer();

        using var img = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(32, 32);
        using var ms = new MemoryStream();
        img.SaveAsPng(ms);
        var logoBytes = ms.ToArray();

        var branding = new ShopBranding(
            ShopName: "Apex Retail Chain - Branch 01",
            Address: "100 MG Road, Bangalore",
            Phone: "9876543210",
            Email: "b01@apexretail.in",
            Gstin: "29ABCDE1234F1Z5",
            LogoBytes: logoBytes
        );

        var dto = new DailySalesReportDto(
            Date: DateOnly.FromDateTime(DateTime.UtcNow),
            Sales: new SalesSummaryDto(150000m, 120000m, 30000m, 22881.36m, 5, 7),
            Inventory: new InventorySummaryDto(120, 850000m, 1100000m, 4, 1),
            Payments: new PaymentBreakdownDto(50000m, 60000m, 40000m, 0m, 150000m),
            ByCategory: new List<CategorySalesDto>
            {
                new("NewPhone", 100000m, 2),
                new("Accessory", 30000m, 4)
            },
            ItemizedLog: new List<ItemizedSaleLineDto>
            {
                new("INV-001", DateOnly.FromDateTime(DateTime.UtcNow), "John Doe", "Galaxy S24", 1, 80000m, 65000m, 12203.39m, "354455667788990", "Cash")
            },
            CollectedAmount: 150000m,
            OutstandingAmount: 0m
        );

        var bytes = renderer.RenderDailySales(dto, branding);

        bytes.Should().NotBeNull();
        bytes.Length.Should().BeGreaterThan(500);
        Encoding.ASCII.GetString(bytes[..4]).Should().Be("%PDF");
    }
}
