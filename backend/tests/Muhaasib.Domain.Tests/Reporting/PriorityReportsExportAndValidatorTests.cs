using System.IO.Compression;
using System.Text;
using FluentAssertions;
using Muhaasib.Application.OpeningBalances;
using Muhaasib.Application.Reporting;
using Muhaasib.Application.Reporting.BusinessLedger;
using Muhaasib.Application.Reporting.CustomerOutstanding;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Reporting.MonthlySales;

namespace Muhaasib.Domain.Tests.Reporting;

public class PriorityReportsExportAndValidatorTests
{
    [Theory]
    [InlineData(1999, 1)]
    [InlineData(2101, 1)]
    [InlineData(2026, 0)]
    [InlineData(2026, 13)]
    public void MonthlySalesValidator_RejectsOutOfRangeYearOrMonth(int year, int month)
    {
        var validator = new GetMonthlySalesReportValidator();
        var result = validator.Validate(new GetMonthlySalesReportQuery(year, month));
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void MonthlySalesValidator_AcceptsValidYearAndMonth()
    {
        var validator = new GetMonthlySalesReportValidator();
        var result = validator.Validate(new GetMonthlySalesReportQuery(2026, 12));
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void BusinessLedgerValidator_RejectsInvertedRange_TooLongRange_AndUnknownClassification()
    {
        var validator = new GetCompleteBusinessLedgerValidator();

        validator.Validate(new GetCompleteBusinessLedgerQuery(
            new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 1))).IsValid.Should().BeFalse();

        validator.Validate(new GetCompleteBusinessLedgerQuery(
            new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 2))).IsValid.Should().BeFalse();

        var badClass = validator.Validate(new GetCompleteBusinessLedgerQuery(
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5),
            Classifications: new[] { "NOT_A_CLASS" }));
        badClass.IsValid.Should().BeFalse();
        badClass.Errors.Should().Contain(e => e.ErrorMessage.Contains("NOT_A_CLASS"));

        var valid = validator.Validate(new GetCompleteBusinessLedgerQuery(
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31),
            Classifications: new[] { "sales_revenue", "INTERNAL_TRANSFER" }));
        valid.IsValid.Should().BeTrue();
    }

    [Fact]
    public void MonthlySalesExportWriter_CsvAndXlsx_NeutralizeFormulasAndCreateExpectedSheets()
    {
        var report = new MonthlySalesReportDto(
            Year: 2026,
            Month: 12,
            PeriodStart: new DateOnly(2026, 12, 1),
            PeriodEnd: new DateOnly(2026, 12, 31),
            Sales: new SalesSummaryDto(1500m, 1000m, 500m, 228.81m, 2, 3),
            Payments: new PaymentBreakdownDto(1000m, 300m, 0m, 1300m, 0m, 0m),
            CollectedAmount: 1300m,
            OutstandingAmount: 200m,
            SavingsDepositsCollected: 400m,
            ByBranch: new[]
            {
                new MonthlyBranchSalesDto(
                    Guid.NewGuid(), "=HYPERLINK(\"evil\")",
                    new SalesSummaryDto(1500m, 1000m, 500m, 228.81m, 2, 3),
                    new PaymentBreakdownDto(1000m, 300m, 0m, 1300m, 0m, 0m),
                    1300m, 200m, 400m)
            },
            ByCategory: new[] { new CategorySalesDto("Cooker", 1500m, 3) },
            ByProduct: new[] { new MonthlyProductSalesDto(Guid.NewGuid(), "+FormulaItem", "Cooker", 3, 1500m, 1000m, 500m, 228.81m) },
            DailyBreakdown: new[]
            {
                new DailySalesTotalDto(
                    new DateOnly(2026, 12, 1),
                    new SalesSummaryDto(1500m, 1000m, 500m, 228.81m, 2, 3),
                    new PaymentBreakdownDto(1000m, 300m, 0m, 1300m, 0m, 0m),
                    1300m, 200m, 400m)
            });

        var csv = MonthlySalesExportWriter.ToCsv(report);
        csv.Should().Contain("SUMMARY,Consolidated,1500.00,1000.00,500.00,228.81");
        csv.Should().Contain("'=HYPERLINK");
        csv.Should().Contain("'+FormulaItem");

        var csvBytes = ReportAggregationHelpers.ToUtf8CsvBytes(csv);
        csvBytes[..3].Should().Equal(0xEF, 0xBB, 0xBF);

        var xlsx = MonthlySalesExportWriter.ToXlsx(report);
        xlsx.Length.Should().BeGreaterThan(100);
        using var zip = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read);
        var wbEntry = zip.GetEntry("xl/workbook.xml");
        wbEntry.Should().NotBeNull();
        using var reader = new StreamReader(wbEntry!.Open(), Encoding.UTF8);
        var wbXml = reader.ReadToEnd();
        wbXml.Should().Contain("Summary")
            .And.Contain("By Branch")
            .And.Contain("By Category")
            .And.Contain("By Product")
            .And.Contain("Daily Breakdown");

        var parsed = OpeningBalanceXlsxCodec.ReadSheet(xlsx, "By Product");
        parsed.Rows.Should().HaveCount(1);
        parsed.Rows[0].Cells["product"].Should().Be("+FormulaItem");
    }

    [Fact]
    public void BusinessLedgerExportWriter_CsvAndXlsx_IncludeTrialBalanceAndAllSheets()
    {
        var report = new CompleteBusinessLedgerDto(
            From: new DateOnly(2026, 12, 1),
            To: new DateOnly(2026, 12, 5),
            Entries: new[]
            {
                new BusinessLedgerEntryDto(
                    new DateOnly(2026, 12, 1),
                    new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
                    BusinessLedgerClassification.InternalTransfer,
                    BusinessLedgerClassification.LabelFor(BusinessLedgerClassification.InternalTransfer),
                    "TransferOut", "Cash", "TX-1", Guid.NewGuid(), "Main", "=cmd|'/C calc'", 0m, 500m, null),
                new BusinessLedgerEntryDto(
                    new DateOnly(2026, 12, 1),
                    new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
                    BusinessLedgerClassification.InternalTransfer,
                    BusinessLedgerClassification.LabelFor(BusinessLedgerClassification.InternalTransfer),
                    "TransferIn", "Cash", "TX-1", Guid.NewGuid(), "Branch 2", "Cash deposit", 500m, 0m, null)
            },
            ByClassification: new[]
            {
                new BusinessLedgerClassificationSummaryDto(
                    BusinessLedgerClassification.InternalTransfer, "Internal Transfer", 2, 500m, 500m, 0m, false, true)
            },
            Reconciliation: new BusinessLedgerReconciliationDto(
                TotalEntries: 2, GrandTotalDebit: 500m, GrandTotalCredit: 500m, NetMovement: 0m,
                IsClassificationTotalsReconciled: true,
                InternalTransferDebit: 500m, InternalTransferCredit: 500m, IsInternalTransfersBalanced: true,
                SavingsTransferDebit: 0m, SavingsTransferCredit: 0m, IsSavingsTransfersBalanced: true,
                OpeningBalanceDebit: 0m, OpeningBalanceCredit: 0m, IsOpeningBalancesBalanced: true,
                IsBalanced: true,
                GrossSalesRevenue: 0m, SalesReversals: 0m, NetSalesRevenue: 0m,
                CustomerPaymentsTotal: 0m, SavingsDepositsTotal: 0m,
                EmployeeAdvancesDisbursed: 0m, EmployeeAdvancesRepaid: 0m,
                LiabilityPaymentsTotal: 0m, InternalTransfersTotal: 500m,
                ExpensesTotal: 0m, PurchasesTotal: 0m, SupplierPaymentsTotal: 0m, SupplierReturnsTotal: 0m));

        var csv = BusinessLedgerExportWriter.ToCsv(report);
        csv.Should().Contain("TOTAL,Trial Balance Totals");
        csv.Should().Contain("BALANCED,500.00,500.00");
        csv.Should().Contain("'=cmd");

        var xlsx = BusinessLedgerExportWriter.ToXlsx(report);
        using var zip = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read);
        var wbXml = new StreamReader(zip.GetEntry("xl/workbook.xml")!.Open(), Encoding.UTF8).ReadToEnd();
        wbXml.Should().Contain("Summary")
            .And.Contain("By Classification")
            .And.Contain("Ledger Entries");

        // Verify raw XML cell types: amounts & counts are numeric (<c r="..."><v>...</v></c>), NOT inlineStr.
        var classSheetXml = new StreamReader(zip.GetEntry("xl/worksheets/sheet2.xml")!.Open(), Encoding.UTF8).ReadToEnd();
        var doc = System.Xml.Linq.XDocument.Parse(classSheetXml);
        System.Xml.Linq.XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var entryCountCell = doc.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "C2");
        entryCountCell.Attribute("t").Should().BeNull();
        entryCountCell.Element(ns + "v")!.Value.Should().Be("2");
        var debitCell = doc.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "D2");
        debitCell.Attribute("t").Should().BeNull();
        debitCell.Element(ns + "v")!.Value.Should().Be("500.00");

        // Negative net amount in numeric cell must NOT be prefixed with an apostrophe.
        var negReport = report with
        {
            ByClassification = new[]
            {
                new BusinessLedgerClassificationSummaryDto(
                    BusinessLedgerClassification.SalesRevenue, "Sales Revenue", 1, 0m, 1000m, -1000m, true, false)
            }
        };
        var negXlsx = BusinessLedgerExportWriter.ToXlsx(negReport);
        using var negZip = new ZipArchive(new MemoryStream(negXlsx), ZipArchiveMode.Read);
        var negDoc = System.Xml.Linq.XDocument.Parse(
            new StreamReader(negZip.GetEntry("xl/worksheets/sheet2.xml")!.Open(), Encoding.UTF8).ReadToEnd());
        var netCell = negDoc.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "F2");
        netCell.Attribute("t").Should().BeNull();
        netCell.Element(ns + "v")!.Value.Should().Be("-1000.00");

        // Untrusted text remains inlineStr with formula-injection neutralization.
        var entriesXml = new StreamReader(zip.GetEntry("xl/worksheets/sheet3.xml")!.Open(), Encoding.UTF8).ReadToEnd();
        entriesXml.Should().Contain("t=\"inlineStr\"").And.Contain("'=cmd");
    }

    [Fact]
    public void CustomerOutstandingValidator_RejectsNul_Surrogate_AndTooLongSearch()
    {
        var validator = new GetCustomerOutstandingReportValidator();
        validator.Validate(new GetCustomerOutstandingReportQuery(Search: "abc\0def")).IsValid.Should().BeFalse();
        validator.Validate(new GetCustomerOutstandingReportQuery(Search: "bad\uD800")).IsValid.Should().BeFalse();
        validator.Validate(new GetCustomerOutstandingReportQuery(Search: new string('a', 201))).IsValid.Should().BeFalse();
        validator.Validate(new GetCustomerOutstandingReportQuery(Search: "Ravi Verma")).IsValid.Should().BeTrue();
        validator.Validate(new GetCustomerOutstandingReportQuery(Search: null)).IsValid.Should().BeTrue();
    }

    [Fact]
    public void ExportWriters_HandleEmptyDatasets()
    {
        var emptyMonthly = new MonthlySalesReportDto(
            2026, 12, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31),
            new SalesSummaryDto(0m, 0m, 0m, 0m, 0, 0),
            new PaymentBreakdownDto(0m, 0m, 0m, 0m),
            0m, 0m, 0m,
            Array.Empty<MonthlyBranchSalesDto>(),
            Array.Empty<CategorySalesDto>(),
            Array.Empty<MonthlyProductSalesDto>(),
            Array.Empty<DailySalesTotalDto>());

        MonthlySalesExportWriter.ToCsv(emptyMonthly).Should().Contain("SUMMARY,Consolidated,0.00");
        MonthlySalesExportWriter.ToXlsx(emptyMonthly).Length.Should().BeGreaterThan(100);

        var emptyLedger = new CompleteBusinessLedgerDto(
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1),
            Array.Empty<BusinessLedgerEntryDto>(),
            Array.Empty<BusinessLedgerClassificationSummaryDto>(),
            new BusinessLedgerReconciliationDto(
                0, 0m, 0m, 0m, true, 0m, 0m, true, 0m, 0m, true, 0m, 0m, true, true,
                0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m));

        BusinessLedgerExportWriter.ToCsv(emptyLedger).Should().Contain("BALANCED,0.00,0.00");
        BusinessLedgerExportWriter.ToXlsx(emptyLedger).Length.Should().BeGreaterThan(100);
    }
}
