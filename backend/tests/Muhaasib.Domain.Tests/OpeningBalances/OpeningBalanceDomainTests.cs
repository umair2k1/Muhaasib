using System.IO.Compression;
using System.Text;
using FluentAssertions;
using Muhaasib.Application.OpeningBalances;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.OpeningBalances;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Wasooli;
using Xunit;

namespace Muhaasib.Domain.Tests.OpeningBalances;

public class OpeningBalanceDomainTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 4, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly CutoverDate = new(2026, 4, 1);

    [Fact]
    public void JournalPair_ForAssetCategory_PostsDebitAssetAndCreditEquity()
    {
        var (sub, eq) = OpeningBalanceJournalEntry.CreateBalancedPair(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            OpeningBalanceCategory.Customers,
            12500.50m,
            CutoverDate,
            "CustomerLedger",
            "OBM-1:1",
            Guid.NewGuid(),
            branchId: null,
            notes: "Opening udhaar",
            recordedByUserId: Guid.NewGuid(),
            deviceId: "dev-1",
            operationId: "op-1",
            createdAt: FixedNow);

        sub.AccountCode.Should().Be("OB-AR-CUST");
        sub.AccountSide.Should().Be(OpeningBalanceAccountSide.Asset);
        sub.Debit.Should().Be(12500.50m);
        sub.Credit.Should().Be(0m);

        eq.AccountCode.Should().Be(OpeningBalanceEquityAccount.Code);
        eq.AccountSide.Should().Be(OpeningBalanceAccountSide.Equity);
        eq.Debit.Should().Be(0m);
        eq.Credit.Should().Be(12500.50m);
    }

    [Fact]
    public void JournalPair_ForLiabilityCategory_PostsDebitEquityAndCreditLiability()
    {
        var (sub, eq) = OpeningBalanceJournalEntry.CreateBalancedPair(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            OpeningBalanceCategory.Savings,
            4000m,
            CutoverDate,
            "CustomerSavingsLedger",
            "sav-1",
            Guid.NewGuid(),
            branchId: null,
            notes: "Opening savings liability",
            recordedByUserId: Guid.NewGuid(),
            deviceId: "dev-1",
            operationId: "op-2",
            createdAt: FixedNow);

        sub.AccountCode.Should().Be("OB-LIAB-SAV");
        sub.AccountSide.Should().Be(OpeningBalanceAccountSide.Liability);
        sub.Debit.Should().Be(0m);
        sub.Credit.Should().Be(4000m);

        eq.AccountCode.Should().Be(OpeningBalanceEquityAccount.Code);
        eq.Debit.Should().Be(4000m);
        eq.Credit.Should().Be(0m);
    }

    [Fact]
    public void JournalPair_RejectsZeroOrExcessPrecision()
    {
        var actZero = () => OpeningBalanceJournalEntry.CreateBalancedPair(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            OpeningBalanceCategory.ShopCash, 0m, CutoverDate,
            "FinancialAccountLedger", "ref", null, null, null, Guid.NewGuid(), "d", null, FixedNow);
        actZero.Should().Throw<DomainValidationException>();

        var act3dp = () => OpeningBalanceJournalEntry.CreateBalancedPair(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            OpeningBalanceCategory.ShopCash, 10.125m, CutoverDate,
            "FinancialAccountLedger", "ref", null, null, null, Guid.NewGuid(), "d", null, FixedNow);
        act3dp.Should().Throw<DomainValidationException>();
    }

    [Fact]
    public void InventoryCostPool_ApplyOpeningBalance_BlendsPooledWacAcrossLocations()
    {
        var pool = InventoryCostPool.Create(Guid.NewGuid(), Guid.NewGuid(), null, 0m, 0, FixedNow);

        var first = pool.ApplyOpeningBalance(10, 100m, FixedNow);
        first.NewTotalQty.Should().Be(10);
        first.NewAvgCost.Should().Be(100m);

        var second = pool.ApplyOpeningBalance(10, 200m, FixedNow);
        second.NewTotalQty.Should().Be(20);
        second.NewAvgCost.Should().Be(150m);
        pool.AverageUnitCost.Should().Be(150m);
    }

    [Fact]
    public void CustomerSavingsLedgerEntry_CreateOpeningBalance_RequiresNoPaymentMode()
    {
        var entry = CustomerSavingsLedgerEntry.CreateOpeningBalance(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            2500m,
            CutoverDate,
            "OBM-1:1",
            "Migrated savings",
            Guid.NewGuid(),
            "dev-1",
            "op-1",
            FixedNow);

        entry.EntryType.Should().Be(SavingsLedgerEntryType.OpeningBalance);
        entry.Credit.Should().Be(2500m);
        entry.Debit.Should().Be(0m);
        entry.PaymentMode.Should().BeNull();
        entry.BranchId.Should().BeNull();
    }

    [Fact]
    public void WorkerCashLedgerEntry_CreateOpeningBalance_PostsDebitWithoutCollectionId()
    {
        var entry = WorkerCashLedgerEntry.CreateOpeningBalance(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            3200m,
            CutoverDate,
            "OBM-1:1",
            Guid.NewGuid(),
            FixedNow,
            "dev-1",
            "op-1");

        entry.EntryType.Should().Be(WorkerCashLedgerEntryType.OpeningBalance);
        entry.Debit.Should().Be(3200m);
        entry.Credit.Should().Be(0m);
        entry.CollectionId.Should().BeNull();
        entry.DepositId.Should().BeNull();
        entry.RefId.Should().Be("OBM-1:1");
    }

    [Fact]
    public void MigrationSession_SignOff_ClosesAndBlocksSubsequentChanges()
    {
        var session = OpeningBalanceMigrationSession.Create(Guid.NewGuid(), CutoverDate, Guid.NewGuid(), FixedNow);
        session.IsCompleted.Should().BeFalse();

        session.SignOff(Guid.NewGuid(), "dev-owner", "Reconciled to Tally", FixedNow);
        session.IsCompleted.Should().BeTrue();
        session.Status.Should().Be(OpeningBalanceSessionStatus.Completed);

        var actReconfigure = () => session.Configure(CutoverDate.AddDays(1), "{}", FixedNow);
        actReconfigure.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("opening_balance_already_closed");

        var actReSign = () => session.SignOff(Guid.NewGuid(), "dev-owner", "again", FixedNow);
        actReSign.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("opening_balance_already_closed");
    }

    [Fact]
    public void CsvCodec_RoundTripsQuotedMultilineAndNeutralizesFormulaInjection()
    {
        var headers = new[] { "name", "notes", "opening_balance" };
        var rows = new IReadOnlyList<string>[]
        {
            new[] { "Ramesh, Sons", "Line 1\nLine 2", "1500.50" },
            new[] { "=CMD|'/C calc'!A0", "+1234", "200.00" }
        };

        var bytes = OpeningBalanceCsvCodec.WriteUtf8(headers, rows);
        var csvText = Encoding.UTF8.GetString(bytes);
        csvText.Should().Contain("'=CMD|'/C calc'!A0");

        var parsed = OpeningBalanceCsvCodec.ReadUtf8(bytes);
        parsed.Headers.Should().Equal("name", "notes", "opening_balance");
        parsed.Rows.Should().HaveCount(2);
        parsed.Rows[0].Cells["name"].Should().Be("Ramesh, Sons");
        parsed.Rows[0].Cells["notes"].Should().Be("Line 1\nLine 2");
        parsed.Rows[0].Cells["opening_balance"].Should().Be("1500.50");
    }

    [Fact]
    public void XlsxCodec_CombinedWorkbookTemplate_RoundTripsEveryCategorySheet()
    {
        var (bytes, contentType, fileName) = OpeningBalanceTemplates.BuildCombinedWorkbookTemplate();
        contentType.Should().Be(OpeningBalanceXlsxCodec.ContentType);
        fileName.Should().EndWith(".xlsx");
        bytes.Length.Should().BeGreaterThan(500);

        foreach (var category in OpeningBalanceCategory.Ordered)
        {
            var table = OpeningBalanceXlsxCodec.ReadSheet(bytes, category);
            var def = OpeningBalanceTemplates.Get(category);
            table.Headers.Should().Equal(def.Headers);
            table.Rows.Should().HaveCount(def.SampleRows.Count);
        }
    }

    [Fact]
    public void InventoryCostPool_ApplyOpeningBalance_RejectsQuantityOverflow()
    {
        var pool = InventoryCostPool.Create(Guid.NewGuid(), Guid.NewGuid(), null, 0m, 1m, FixedNow);
        var act = () => pool.ApplyOpeningBalance(Muhaasib.Domain.Common.QuantityRules.MaxQuantity, 10m, FixedNow);
        act.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_quantity");
    }

    [Fact]
    public void JournalEntry_Rehydrate_CanonicalizesAccountSide()
    {
        var entry = OpeningBalanceJournalEntry.Rehydrate(
            1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            OpeningBalanceCategory.Customers, "OB-AR-CUST", "Opening Customer Receivables",
            "asset", 100m, 0m, CutoverDate, "CustomerLedger", "ref-1", null, null, null,
            Guid.NewGuid(), "dev-1", null, FixedNow);

        entry.AccountSide.Should().Be(OpeningBalanceAccountSide.Asset);
    }

    [Fact]
    public void CsvCodec_RejectsExcessFieldsAndGarbageAfterClosingQuote()
    {
        var excess = Encoding.UTF8.GetBytes("name,opening_balance\nAsha,1,234.00\n");
        var actExcess = () => OpeningBalanceCsvCodec.ReadUtf8(excess);
        actExcess.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_opening_balance_file");

        var quotedOk = Encoding.UTF8.GetBytes("name,opening_balance\nAsha,\"1,234.00\"\n");
        var parsedOk = OpeningBalanceCsvCodec.ReadUtf8(quotedOk);
        parsedOk.Rows[0].Cells["opening_balance"].Should().Be("1,234.00");

        var trailingGarbage = Encoding.UTF8.GetBytes("name,opening_balance\nAsha,\"10\"00\n");
        var actTrailing = () => OpeningBalanceCsvCodec.ReadUtf8(trailingGarbage);
        actTrailing.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_opening_balance_file");
    }

    [Fact]
    public void XlsxCodec_MultiSheetWorkbook_RejectsMissingCategorySheet()
    {
        var bytes = OpeningBalanceXlsxCodec.WriteWorkbook(new[]
        {
            new OpeningBalanceXlsxCodec.SheetSpec("Customers", new[] { "name", "opening_balance" }, new IReadOnlyList<string>[] { new[] { "Asha", "100" } }),
            new OpeningBalanceXlsxCodec.SheetSpec("Inventory", new[] { "branch_code", "qty" }, new IReadOnlyList<string>[] { new[] { "S1", "5" } })
        });

        var act = () => OpeningBalanceXlsxCodec.ReadSheet(bytes, "Suppliers");
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_opening_balance_file");
    }

    [Fact]
    public void XlsxCodec_RejectsMacroWorkbookAndDtdEntities()
    {
        var (validBytes, _, _) = OpeningBalanceTemplates.BuildCategoryTemplate("Customers", "xlsx");
        // Confirm baseline workbook parses cleanly before injecting macro entry.
        OpeningBalanceXlsxCodec.ReadSheet(validBytes, "Customers").Rows.Should().NotBeEmpty();

        using var macroMs = new MemoryStream();
        macroMs.Write(validBytes, 0, validBytes.Length);
        using (var zip = new ZipArchive(macroMs, ZipArchiveMode.Update, leaveOpen: true))
        {
            using var s = zip.CreateEntry("xl/vbaProject.bin").Open();
            s.Write(new byte[] { 1, 2, 3 });
        }

        var actMacro = () => OpeningBalanceXlsxCodec.ReadSheet(macroMs.ToArray(), "Customers");
        actMacro.Should().Throw<DomainValidationException>()
            .WithMessage("*Macro*")
            .Which.Code.Should().Be("invalid_opening_balance_file");

        using var dtdMs = new MemoryStream();
        using (var zip = new ZipArchive(dtdMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var s = zip.CreateEntry("xl/workbook.xml").Open();
            var xml = "<!DOCTYPE foo [<!ENTITY xxe \"boom\">]><workbook/>";
            s.Write(Encoding.UTF8.GetBytes(xml));
        }

        var actDtd = () => OpeningBalanceXlsxCodec.ReadSheet(dtdMs.ToArray());
        actDtd.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_opening_balance_file");
    }

    [Fact]
    public void XlsxCodec_ReadsSharedStringsAndSparseCells()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteText(zip, "[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>");
            WriteText(zip, "xl/workbook.xml",
                """
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                          xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets><sheet name="Customers" sheetId="1" r:id="rId1"/></sheets>
                </workbook>
                """);
            WriteText(zip, "xl/_rels/workbook.xml.rels",
                """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                </Relationships>
                """);
            WriteText(zip, "xl/sharedStrings.xml",
                """
                <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <si><t>name</t></si>
                  <si><t>phone</t></si>
                  <si><t>opening_balance</t></si>
                  <si><t>Asha Stores</t></si>
                </sst>
                """);
            // Intentionally skip phone (B2) to verify column-letter alignment places 750.25 under C (opening_balance).
            WriteText(zip, "xl/worksheets/sheet1.xml",
                """
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1">
                      <c r="A1" t="s"><v>0</v></c>
                      <c r="B1" t="s"><v>1</v></c>
                      <c r="C1" t="s"><v>2</v></c>
                    </row>
                    <row r="2">
                      <c r="A2" t="s"><v>3</v></c>
                      <c r="C2"><v>750.25</v></c>
                    </row>
                  </sheetData>
                </worksheet>
                """);
        }

        var parsed = OpeningBalanceXlsxCodec.ReadSheet(ms.ToArray(), "Customers");
        parsed.Rows.Should().HaveCount(1);
        parsed.Rows[0].Cells["name"].Should().Be("Asha Stores");
        parsed.Rows[0].Cells["phone"].Should().BeEmpty();
        parsed.Rows[0].Cells["opening_balance"].Should().Be("750.25");
    }

    private static void WriteText(ZipArchive zip, string path, string content)
    {
        using var s = zip.CreateEntry(path).Open();
        s.Write(Encoding.UTF8.GetBytes(content));
    }
}
