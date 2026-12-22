using Muhaasib.Domain.OpeningBalances;

namespace Muhaasib.Application.OpeningBalances;

public static class OpeningBalanceTemplates
{
    public sealed record TemplateDefinition(
        string Category,
        IReadOnlyList<string> Headers,
        IReadOnlyList<IReadOnlyList<string>> SampleRows,
        string Description);

    private static readonly Dictionary<string, TemplateDefinition> Definitions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [OpeningBalanceCategory.Customers] = new(
                OpeningBalanceCategory.Customers,
                new[] { "external_ref", "name", "phone", "gstin", "address", "labels", "credit_limit", "opening_balance", "notes" },
                new[]
                {
                    new[] { "CUST-001", "Ramesh Traders", "9876543210", "", "Main Bazaar", "Wholesale;VIP", "50000.00", "12500.00", "Opening udhaar from legacy register" }
                },
                "Customer master & opening outstanding receivable balance (udhaar). Debit increases receivable, balanced against OPENING-EQUITY."),

            [OpeningBalanceCategory.Suppliers] = new(
                OpeningBalanceCategory.Suppliers,
                new[] { "external_ref", "name", "phone", "address", "brand_or_category", "opening_balance", "notes" },
                new[]
                {
                    new[] { "SUP-001", "Metro Distributors", "9811122233", "Industrial Area", "Electronics", "35000.00", "Opening payable from legacy ledger" }
                },
                "Supplier master & opening payable balance. Credit increases payable, balanced against OPENING-EQUITY."),

            [OpeningBalanceCategory.Savings] = new(
                OpeningBalanceCategory.Savings,
                new[] { "external_ref", "customer_phone", "customer_name", "opening_balance", "notes" },
                new[]
                {
                    new[] { "SAV-001", "9876543210", "Ramesh Traders", "2500.00", "Opening customer savings scheme liability" }
                },
                "Customer savings scheme liability balances (strictly separate from udhaar). No cash movement; balanced against OPENING-EQUITY."),

            [OpeningBalanceCategory.Inventory] = new(
                OpeningBalanceCategory.Inventory,
                new[] { "external_ref", "branch_code", "sku", "product_name", "category", "sell_price", "gst_rate", "qty", "unit_cost", "notes" },
                new[]
                {
                    new[] { "INV-001", "SH1", "SKU-1001", "Samsung Charger 25W", "Accessories", "1299.00", "18.00", "25", "720.50", "Opening stock count" }
                },
                "Opening inventory quantity & unit cost per location. Updates pooled WAC across locations as explicit OpeningBalance movements (no fabricated purchase)."),

            [OpeningBalanceCategory.ShopCash] = new(
                OpeningBalanceCategory.ShopCash,
                new[] { "external_ref", "branch_code", "account_code", "account_name", "opening_balance", "notes" },
                new[]
                {
                    new[] { "CASH-001", "SH1", "", "Main Shop Cash", "15000.00", "Opening drawer cash" }
                },
                "Opening physical cash balance per shop location (ShopCash account)."),

            [OpeningBalanceCategory.WorkerCash] = new(
                OpeningBalanceCategory.WorkerCash,
                new[] { "external_ref", "worker_email", "branch_code", "opening_balance", "notes" },
                new[]
                {
                    new[] { "WC-001", "collector@example.com", "SH1", "3200.00", "Opening cash held by collection worker" }
                },
                "Opening cash held by collection workers (WorkerCashLedger). Separate from shop cash; no fake collection record created."),

            [OpeningBalanceCategory.Bank] = new(
                OpeningBalanceCategory.Bank,
                new[] { "external_ref", "account_code", "account_name", "bank_name", "account_last4", "opening_balance", "notes" },
                new[]
                {
                    new[] { "BNK-001", "BANK-HDFC", "HDFC Current Account", "HDFC Bank", "4321", "120000.00", "Opening bank balance" }
                },
                "Opening bank account balance (stores only last 4 digits — never full account numbers)."),

            [OpeningBalanceCategory.Upi] = new(
                OpeningBalanceCategory.Upi,
                new[] { "external_ref", "account_code", "account_name", "upi_vpa", "opening_balance", "notes" },
                new[]
                {
                    new[] { "UPI-001", "UPI-MAIN", "Main Shop UPI", "shop@upi", "8500.00", "Opening settled UPI balance" }
                },
                "Opening UPI settlement account balance."),

            [OpeningBalanceCategory.CardClearing] = new(
                OpeningBalanceCategory.CardClearing,
                new[] { "external_ref", "account_code", "account_name", "opening_balance", "notes" },
                new[]
                {
                    new[] { "CRD-001", "CLR-CARD", "Card Settlement Clearing", "4500.00", "Opening pending card settlement" }
                },
                "Opening card clearing balance awaiting bank settlement."),

            [OpeningBalanceCategory.PendingVerificationClearing] = new(
                OpeningBalanceCategory.PendingVerificationClearing,
                new[] { "external_ref", "account_code", "account_name", "opening_balance", "notes" },
                new[]
                {
                    new[] { "CLR-001", "CLR-PENDING", "Pending Verification Clearing", "0.00", "Opening unverified digital payments" }
                },
                "Opening pending-verification clearing balance.")
        };

    public static TemplateDefinition Get(string category)
    {
        var canonical = OpeningBalanceCategory.NormalizeOrThrow(category);
        return Definitions[canonical];
    }

    public static IReadOnlyList<TemplateDefinition> GetAll()
        => OpeningBalanceCategory.Ordered.Select(c => Definitions[c]).ToList();

    public static (byte[] Content, string ContentType, string FileName) BuildCategoryTemplate(string category, string format)
    {
        var def = Get(category);
        var normalizedFormat = (format ?? "csv").Trim().ToLowerInvariant();
        if (normalizedFormat == "xlsx")
        {
            var bytes = OpeningBalanceXlsxCodec.WriteWorkbook(new[]
            {
                new OpeningBalanceXlsxCodec.SheetSpec(def.Category, def.Headers, def.SampleRows)
            });
            return (bytes, OpeningBalanceXlsxCodec.ContentType, $"opening-balance-{def.Category.ToLowerInvariant()}.xlsx");
        }

        if (normalizedFormat == "csv")
        {
            var bytes = OpeningBalanceCsvCodec.WriteUtf8(def.Headers, def.SampleRows);
            return (bytes, "text/csv; charset=utf-8", $"opening-balance-{def.Category.ToLowerInvariant()}.csv");
        }

        throw new Muhaasib.Domain.Exceptions.DomainValidationException(
            "invalid_opening_balance_format",
            $"Unsupported template format '{format}'. Allowed: csv, xlsx.");
    }

    public static (byte[] Content, string ContentType, string FileName) BuildCombinedWorkbookTemplate()
    {
        var sheets = new List<OpeningBalanceXlsxCodec.SheetSpec>
        {
            new(
                "README",
                new[] { "Sheet", "Description", "RequiredColumns" },
                OpeningBalanceCategory.Ordered.Select(cat =>
                {
                    var d = Definitions[cat];
                    return (IReadOnlyList<string>)new[] { d.Category, d.Description, string.Join(", ", d.Headers) };
                }).ToList())
        };

        foreach (var cat in OpeningBalanceCategory.Ordered)
        {
            var d = Definitions[cat];
            sheets.Add(new OpeningBalanceXlsxCodec.SheetSpec(d.Category, d.Headers, d.SampleRows));
        }

        var bytes = OpeningBalanceXlsxCodec.WriteWorkbook(sheets);
        return (bytes, OpeningBalanceXlsxCodec.ContentType, "muhaasib-opening-balances-template.xlsx");
    }
}
