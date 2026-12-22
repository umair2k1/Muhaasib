using System.Text;
using FluentAssertions;
using QuestPDF.Infrastructure;
using SixLabors.ImageSharp;
using Muhaasib.Application.Reporting.BusinessLedger;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Reporting.InventoryExport;
using Muhaasib.Application.Reporting.MonthlySales;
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
                Other: 40000m,
                Total: 150000m
            ),
            ByCategory: new List<CategorySalesDto>
            {
                new("Pressure Cooker", 100000m, 2),
                new("Kitchen Accessories", 30000m, 4)
            },
            ItemizedLog: new List<ItemizedSaleLineDto>
            {
                new("INV-001", DateOnly.FromDateTime(DateTime.UtcNow), "John Doe", "Prestige 5L Cooker", 1, 80000m, 65000m, 12203.39m, "354455667788990", "Cash"),
                new("INV-002", DateOnly.FromDateTime(DateTime.UtcNow), "Jane Smith", "Thermosteel Flask", 2, 2000m, 1200m, 305.08m, null, "UPI")
            },
            CollectedAmount: 150000m,
            OutstandingAmount: 0m
        );

        var bytes = renderer.RenderDailySales(dto, "Apex Kitchen Central");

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
                new("Prestige 5L Cooker", "Pressure Cooker", 15, 2600m, 3490m, 18m, "7615", "TTK Prestige", "351122334455667 +14 more"),
                new("Thermosteel Flask", "Kitchen Accessories", 50, 680m, 999m, 18m, "9617", "Milton Hub", null)
            }
        );

        var bytes = renderer.RenderInventoryExport(dto, "Apex Kitchen Central");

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
            Payments: new PaymentBreakdownDto(0m, 0m, 0m, 0m),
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
    public void RenderMonthlySales_AndBusinessLedger_PopulatedAndEmpty_ProduceValidPdf()
    {
        var renderer = new ReportPdfRenderer();

        var monthly = new MonthlySalesReportDto(
            2026, 12, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31),
            new SalesSummaryDto(150000m, 110000m, 40000m, 22881.36m, 3, 4),
            new PaymentBreakdownDto(50000m, 60000m, 0m, 110000m, 0m, 0m),
            110000m, 40000m, 5000m,
            new[]
            {
                new MonthlyBranchSalesDto(
                    Guid.NewGuid(), "Main Shop",
                    new SalesSummaryDto(150000m, 110000m, 40000m, 22881.36m, 3, 4),
                    new PaymentBreakdownDto(50000m, 60000m, 0m, 110000m, 0m, 0m),
                    110000m, 40000m, 5000m)
            },
            new[] { new CategorySalesDto("Pressure Cooker", 150000m, 4) },
            new[] { new MonthlyProductSalesDto(Guid.NewGuid(), "Prestige 5L", "Pressure Cooker", 4, 150000m, 110000m, 40000m, 22881.36m) },
            Array.Empty<DailySalesTotalDto>());

        var monthlyBytes = renderer.RenderMonthlySales(monthly, "Apex Kitchen");
        Encoding.ASCII.GetString(monthlyBytes[..4]).Should().Be("%PDF");

        var emptyLedger = new CompleteBusinessLedgerDto(
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31),
            Array.Empty<BusinessLedgerEntryDto>(),
            Array.Empty<BusinessLedgerClassificationSummaryDto>(),
            new BusinessLedgerReconciliationDto(
                0, 0m, 0m, 0m, true, 0m, 0m, true, 0m, 0m, true, 0m, 0m, true, true,
                0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m));

        var emptyLedgerBytes = renderer.RenderBusinessLedger(emptyLedger, "Apex Kitchen");
        Encoding.ASCII.GetString(emptyLedgerBytes[..4]).Should().Be("%PDF");

        var ledger = emptyLedger with
        {
            Entries = new[]
            {
                new BusinessLedgerEntryDto(
                    new DateOnly(2026, 12, 1), DateTimeOffset.UtcNow,
                    BusinessLedgerClassification.SalesRevenue, "Sales Revenue", "TaxInvoice (Active)",
                    "Sales", "INV-1", Guid.NewGuid(), "Main Shop", "Invoice INV-1", 0m, 1000m, "Cash")
            },
            ByClassification = new[]
            {
                new BusinessLedgerClassificationSummaryDto(
                    BusinessLedgerClassification.SalesRevenue, "Sales Revenue", 1, 0m, 1000m, -1000m, true, false)
            },
            Reconciliation = emptyLedger.Reconciliation with
            {
                TotalEntries = 1, GrandTotalCredit = 1000m, NetMovement = -1000m, GrossSalesRevenue = 1000m, NetSalesRevenue = 1000m
            }
        };

        var ledgerBytes = renderer.RenderBusinessLedger(ledger, "Apex Kitchen");
        Encoding.ASCII.GetString(ledgerBytes[..4]).Should().Be("%PDF");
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
            Payments: new PaymentBreakdownDto(50000m, 60000m, 40000m, 150000m),
            ByCategory: new List<CategorySalesDto>
            {
                new("Pressure Cooker", 100000m, 2),
                new("Kitchen Accessories", 30000m, 4)
            },
            ItemizedLog: new List<ItemizedSaleLineDto>
            {
                new("INV-001", DateOnly.FromDateTime(DateTime.UtcNow), "John Doe", "Prestige 5L Cooker", 1, 80000m, 65000m, 12203.39m, "354455667788990", "Cash")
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
