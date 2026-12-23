using System.IO.Compression;
using FluentAssertions;
using Muhaasib.Application.Reporting;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Reporting.DateRangeSales;
using Muhaasib.Application.Reporting.DiscountsAndReturns;
using Muhaasib.Application.Reporting.ProfitAndLoss;
using Muhaasib.Application.Reporting.StockAdjustments;
using Muhaasib.Application.Reporting.SupplierOutstanding;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Domain.Tests.Reporting;

public class OperationalAndPnlReportsExportAndValidatorTests
{
    [Fact]
    public void ProfitAndLossCalculator_SubtractsDiscountsReturnsAndExpensesWithoutDoubleCounting()
    {
        // Sold item list price ₹1,000, line discount ₹50, regular bill discount ₹30, savings benefit ₹20
        // => Sale.GrandTotal (grossSalesRevenueAfterDiscounts) = ₹900
        // Sales return = ₹100 (sellable return COGS = ₹60, damaged return = ₹40 info only)
        // Gross COGS = ₹500
        // Purchase return credited ₹220 against cost basis ₹200 => variance +₹20
        // Operating expenses = ₹150
        var m = ProfitAndLossCalculator.Compute(
            grossSalesRevenueAfterDiscounts: 900m,
            lineDiscounts: 50m,
            regularBillDiscounts: 30m,
            savingsBenefitDiscounts: 20m,
            salesReturns: 100m,
            grossCogs: 500m,
            returnedSellableCogs: 60m,
            returnedDamagedValue: 40m,
            purchaseReturnsTotal: 220m,
            purchaseReturnsCostBasis: 200m,
            operatingExpenses: 150m);

        m.TotalDiscounts.Should().Be(100m);
        m.GrossSalesBeforeDiscounts.Should().Be(1000m);
        m.GrossSalesRevenue.Should().Be(900m);
        m.NetSalesRevenue.Should().Be(800m);
        m.NetCogs.Should().Be(440m); // damaged return (40) is NOT subtracted from COGS
        m.ReturnedDamagedValue.Should().Be(40m);
        m.PurchaseReturnVariance.Should().Be(20m);
        m.GrossProfit.Should().Be(380m); // 800 - 440 + 20
        m.NetProfit.Should().Be(230m);   // 380 - 150
    }

    [Fact]
    public void Validators_RejectInvalidDateRangesAndFilters()
    {
        var d1 = new DateOnly(2026, 12, 10);
        var d2 = new DateOnly(2026, 12, 1);
        var dFar = d2.AddDays(400);

        new GetDateRangeSalesReportValidator().Validate(new GetDateRangeSalesReportQuery(d1, d2)).IsValid.Should().BeFalse();
        new GetDateRangeSalesReportValidator().Validate(new GetDateRangeSalesReportQuery(d2, dFar)).IsValid.Should().BeFalse();
        new GetDateRangeSalesReportValidator().Validate(new GetDateRangeSalesReportQuery(d2, d1, Category: "bad\0cat")).IsValid.Should().BeFalse();
        new GetDateRangeSalesReportValidator().Validate(new GetDateRangeSalesReportQuery(d2, d1, Category: "Cookers")).IsValid.Should().BeTrue();

        new GetDiscountsAndReturnsReportValidator().Validate(new GetDiscountsAndReturnsReportQuery(d1, d2)).IsValid.Should().BeFalse();
        new GetDiscountsAndReturnsReportValidator().Validate(new GetDiscountsAndReturnsReportQuery(d2, dFar)).IsValid.Should().BeFalse();
        new GetDiscountsAndReturnsReportValidator().Validate(new GetDiscountsAndReturnsReportQuery(d2, d1)).IsValid.Should().BeTrue();

        new GetSupplierOutstandingReportValidator().Validate(new GetSupplierOutstandingReportQuery(Search: "a\0b")).IsValid.Should().BeFalse();
        new GetSupplierOutstandingReportValidator().Validate(new GetSupplierOutstandingReportQuery(Search: new string('x', 201))).IsValid.Should().BeFalse();
        new GetSupplierOutstandingReportValidator().Validate(new GetSupplierOutstandingReportQuery(Search: "Prestige")).IsValid.Should().BeTrue();

        new GetStockAdjustmentsReportValidator().Validate(new GetStockAdjustmentsReportQuery(d1, d2)).IsValid.Should().BeFalse();
        new GetStockAdjustmentsReportValidator().Validate(new GetStockAdjustmentsReportQuery(d2, d1, MovementTypes: new[] { "Sale" })).IsValid.Should().BeFalse();
        new GetStockAdjustmentsReportValidator().Validate(new GetStockAdjustmentsReportQuery(d2, d1, MovementTypes: new[] { "adjustment", "DamagedAdjustment" })).IsValid.Should().BeTrue();
        new GetStockAdjustmentsReportValidator().Validate(new GetStockAdjustmentsReportQuery(d2, d1, DeviceId: "dev\01")).IsValid.Should().BeFalse();

        new GetProfitAndLossReportValidator().Validate(new GetProfitAndLossReportQuery(d1, d2)).IsValid.Should().BeFalse();
        new GetProfitAndLossReportValidator().Validate(new GetProfitAndLossReportQuery(d2, dFar)).IsValid.Should().BeFalse();
        new GetProfitAndLossReportValidator().Validate(new GetProfitAndLossReportQuery(d2, d1)).IsValid.Should().BeTrue();

        // DateOnly.MaxValue cannot be advanced by 1 day for exclusive UTC range bounds.
        var maxDate = DateOnly.MaxValue;
        new GetDateRangeSalesReportValidator().Validate(new GetDateRangeSalesReportQuery(maxDate, maxDate)).IsValid.Should().BeFalse();
        new GetDiscountsAndReturnsReportValidator().Validate(new GetDiscountsAndReturnsReportQuery(maxDate, maxDate)).IsValid.Should().BeFalse();
        new GetStockAdjustmentsReportValidator().Validate(new GetStockAdjustmentsReportQuery(maxDate, maxDate)).IsValid.Should().BeFalse();
        new GetProfitAndLossReportValidator().Validate(new GetProfitAndLossReportQuery(maxDate, maxDate)).IsValid.Should().BeFalse();
    }

    [Fact]
    public void AllocateInvoiceTotalsAcrossLines_NeverProducesNegativeSharesAndReconcilesHeaderGst()
    {
        // 6 lines of 0.01 sharing GrandTotal 0.03 must never produce a negative share.
        var tinyShares = ReportAggregationHelpers.AllocateNonNegativeShares(
            0.03m, new[] { 0.01m, 0.01m, 0.01m, 0.01m, 0.01m, 0.01m });
        tinyShares.Should().OnlyContain(s => s >= 0m);
        tinyShares.Sum().Should().Be(0.03m);

        // Invoice with pre-discount line GST 305.08 (152.54 + 152.54) and 200 bill discount => header GST 274.58.
        var tenantId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var sale = Sale.CreateTaxInvoice(
            tenantId, branchId, "INV-1", DateTimeOffset.UtcNow, null, "Walk-in", null,
            1525.42m, 137.29m, 137.29m, 1800m, 200m, 1800m, PaymentMode.Cash, null, null, Guid.NewGuid());
        var line1 = SaleItem.Create(tenantId, sale.Id, Guid.NewGuid(), "Item A", "Cat", 1, 1000m, 600m, "7615", false, 847.46m, 76.27m, 76.27m, null);
        var line2 = SaleItem.Create(tenantId, sale.Id, Guid.NewGuid(), "Item B", "Cat", 1, 1000m, 600m, "7615", false, 847.46m, 76.27m, 76.27m, null);

        var allocated = ReportAggregationHelpers.AllocateInvoiceTotalsAcrossLines(
            new[] { sale },
            new Dictionary<Guid, List<SaleItem>> { [sale.Id] = new() { line1, line2 } });

        allocated.Values.Sum(v => v.Revenue).Should().Be(1800m);
        allocated.Values.Sum(v => v.Gst).Should().Be(274.58m);
        allocated.Values.Should().OnlyContain(v => v.Revenue >= 0m && v.Gst >= 0m);
    }

    [Fact]
    public void ExportWriters_NeutralizeFormulasAndProduceValidXlsxWorkbooks()
    {
        var from = new DateOnly(2026, 11, 1);
        var to = new DateOnly(2026, 11, 30);
        var branchId = Guid.NewGuid();
        var prodId = Guid.NewGuid();
        var sales = new SalesSummaryDto(1000m, 600m, 400m, 152.54m, 1, 2);
        var payments = new PaymentBreakdownDto(600m, 400m, 0m, 1000m, 0m, 0m);

        var drs = new DateRangeSalesReportDto(
            from, to, null, null, false, sales, payments, 1000m, 0m, 250m,
            new[] { new DateRangeBranchSalesDto(branchId, "=Shop A", sales, payments, 1000m, 0m, 250m) },
            new[] { new CategorySalesDto("+Cookers", 1000m, 2) },
            new[] { new DateRangeProductVariantSalesDto(prodId, null, "@Prestige 5L", "Red", "SKU-1", "+Cookers", 2, 50m, 1000m, 600m, 400m, 152.54m) });

        var drsCsv = DateRangeSalesExportWriter.ToCsv(drs);
        drsCsv.Should().Contain("'=Shop A").And.Contain("'+Cookers").And.Contain("'@Prestige 5L");
        AssertValidXlsx(DateRangeSalesExportWriter.ToXlsx(drs));

        var disc = new DiscountSummaryDto(50m, 30m, 20m, 50m, 100m, 1);
        var dar = new DiscountsAndReturnsReportDto(
            from, to, disc, 1, 100m, 0m, 100m, 0m, 1, 2, 220m,
            new[] { new BranchDiscountsAndReturnsDto(branchId, "Shop A", disc, 1, 100m, 1, 2, 220m) },
            new[] { new SalesReturnDetailDto(from, branchId, "Shop A", "Refund", "INV-1", "=Evil", 100m, "Damaged") },
            new[] { new PurchaseReturnDetailDto(to, branchId, "Shop A", "RET-1", Guid.NewGuid(), "+Sup", 2, 220m, "PayableDeduction", "Broken") });

        var darCsv = DiscountsAndReturnsExportWriter.ToCsv(dar);
        darCsv.Should().Contain("'=Evil").And.Contain("'+Sup");
        AssertValidXlsx(DiscountsAndReturnsExportWriter.ToXlsx(dar));

        var sup = new SupplierOutstandingReportDto(
            null, 1, 1, 0, 100m, 1000m, 400m, 200m, 500m, 0m, 500m,
            new[] { new SupplierOutstandingRowDto(Guid.NewGuid(), "=Acme", "9800000000", "Cookers", 100m, 1000m, 400m, 200m, 1100m, 600m, 500m, 500m, 0m) });

        SupplierOutstandingExportWriter.ToCsv(sup).Should().Contain("'=Acme");
        AssertValidXlsx(SupplierOutstandingExportWriter.ToXlsx(sup));

        var adj = new StockAdjustmentsReportDto(
            from, to, 1, 0, 3, -3, -1500m,
            new[] { new StockAdjustmentTypeSummaryDto("DamagedAdjustment", 1, 0, 3, -3, -1500m) },
            new[] { new StockAdjustmentBranchSummaryDto(branchId, "Shop A", 1, 0, 3, -3, -1500m) },
            new[] { new StockAdjustmentEntryDto(1, from, DateTimeOffset.UtcNow, branchId, "Shop A", prodId, "Cooker", null, null, null, "DamagedAdjustment", -3, 500m, -1500m, "DamagedStock", "ref-1", null, "=dropped", Guid.NewGuid(), "Owner", "dev-1", "op-1") });

        StockAdjustmentsExportWriter.ToCsv(adj).Should().Contain("'=dropped");
        AssertValidXlsx(StockAdjustmentsExportWriter.ToXlsx(adj));

        var pnlMetrics = ProfitAndLossCalculator.Compute(900m, 50m, 30m, 20m, 100m, 500m, 60m, 40m, 220m, 200m, 150m);
        var pnl = new ProfitAndLossReportDto(
            from, to, pnlMetrics, 25m,
            new[] { new ExpenseCategoryLineDto("=Rent", 150m) },
            new[] { new BranchProfitAndLossDto(branchId, "Shop A", pnlMetrics) },
            new ExcludedNonPnlItemsDto(500m, 200m, 50m, 1000m, 700m));

        var pnlCsv = ProfitAndLossExportWriter.ToCsv(pnl);
        pnlCsv.Should().Contain("'=Rent").And.Contain("Savings Deposits (Liability),500.00").And.Contain("Net Profit,230.00");
        AssertValidXlsx(ProfitAndLossExportWriter.ToXlsx(pnl));
    }

    private static void AssertValidXlsx(byte[] bytes)
    {
        bytes.Length.Should().BeGreaterThan(100);
        bytes[0].Should().Be((byte)'P');
        bytes[1].Should().Be((byte)'K');
        using var ms = new MemoryStream(bytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        zip.Entries.Should().Contain(e => e.FullName == "xl/workbook.xml");
    }
}
