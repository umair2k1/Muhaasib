using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.OpeningBalances;

public static class OpeningBalanceCategory
{
    public const string Customers = "Customers";
    public const string Suppliers = "Suppliers";
    public const string Savings = "Savings";
    public const string Inventory = "Inventory";
    public const string ShopCash = "ShopCash";
    public const string WorkerCash = "WorkerCash";
    public const string Bank = "Bank";
    public const string Upi = "Upi";
    public const string CardClearing = "CardClearing";
    public const string PendingVerificationClearing = "PendingVerificationClearing";

    public static readonly IReadOnlyList<string> Ordered = new[]
    {
        Customers,
        Suppliers,
        Savings,
        Inventory,
        ShopCash,
        WorkerCash,
        Bank,
        Upi,
        CardClearing,
        PendingVerificationClearing
    };

    public static readonly IReadOnlySet<string> All = new HashSet<string>(Ordered, StringComparer.OrdinalIgnoreCase);

    public static readonly IReadOnlySet<string> AssetCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Customers,
        Inventory,
        ShopCash,
        WorkerCash,
        Bank,
        Upi,
        CardClearing,
        PendingVerificationClearing
    };

    public static readonly IReadOnlySet<string> LiabilityCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Suppliers,
        Savings
    };

    public static readonly IReadOnlySet<string> FinancialAccountCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ShopCash,
        Bank,
        Upi,
        CardClearing,
        PendingVerificationClearing
    };

    public static bool IsValid(string? value)
        => !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim());

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var trimmed = value.Trim();
        foreach (var candidate in Ordered)
        {
            if (string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase))
            {
                canonical = candidate;
                return true;
            }
        }

        return false;
    }

    public static string NormalizeOrThrow(string? value)
    {
        if (!TryNormalize(value, out var canonical))
        {
            throw new DomainValidationException(
                "invalid_opening_balance_category",
                $"Unknown opening-balance category '{value}'. Allowed: {string.Join(", ", Ordered)}.");
        }

        return canonical;
    }

    public static bool IsAsset(string category) => AssetCategories.Contains(category);
    public static bool IsLiability(string category) => LiabilityCategories.Contains(category);

    public static (string AccountCode, string AccountName, string Side) GetControlAccount(string category)
    {
        return NormalizeOrThrow(category) switch
        {
            Customers => ("OB-AR-CUST", "Opening Customer Receivables", OpeningBalanceAccountSide.Asset),
            Suppliers => ("OB-AP-SUPP", "Opening Supplier Payables", OpeningBalanceAccountSide.Liability),
            Savings => ("OB-LIAB-SAV", "Opening Customer Savings Liability", OpeningBalanceAccountSide.Liability),
            Inventory => ("OB-ASSET-INV", "Opening Inventory", OpeningBalanceAccountSide.Asset),
            ShopCash => ("OB-CASH-SHOP", "Opening Shop Cash", OpeningBalanceAccountSide.Asset),
            WorkerCash => ("OB-CASH-WORKER", "Opening Worker-Held Cash", OpeningBalanceAccountSide.Asset),
            Bank => ("OB-BANK", "Opening Bank Balances", OpeningBalanceAccountSide.Asset),
            Upi => ("OB-UPI", "Opening UPI Balances", OpeningBalanceAccountSide.Asset),
            CardClearing => ("OB-CARD-CLR", "Opening Card Settlement Clearing", OpeningBalanceAccountSide.Asset),
            PendingVerificationClearing => ("OB-PEND-CLR", "Opening Pending Verification Clearing", OpeningBalanceAccountSide.Asset),
            _ => throw new DomainValidationException("invalid_opening_balance_category", $"Unknown category '{category}'.")
        };
    }
}

public static class OpeningBalanceAccountSide
{
    public const string Asset = "Asset";
    public const string Liability = "Liability";
    public const string Equity = "Equity";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Asset,
        Liability,
        Equity
    };

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        foreach (var candidate in new[] { Asset, Liability, Equity })
        {
            if (string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase))
            {
                canonical = candidate;
                return true;
            }
        }
        return false;
    }
}

public static class OpeningBalanceEquityAccount
{
    public const string Code = "OPENING-EQUITY";
    public const string Name = "Opening Balance Equity";
}

public static class OpeningBalanceSessionStatus
{
    public const string Draft = "Draft";
    public const string Completed = "Completed";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Draft,
        Completed
    };

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        if (string.Equals(trimmed, Draft, StringComparison.OrdinalIgnoreCase)) { canonical = Draft; return true; }
        if (string.Equals(trimmed, Completed, StringComparison.OrdinalIgnoreCase)) { canonical = Completed; return true; }
        return false;
    }
}

public static class OpeningBalanceBatchStatus
{
    public const string Staged = "Staged";
    public const string Posted = "Posted";
    public const string Discarded = "Discarded";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Staged,
        Posted,
        Discarded
    };

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        foreach (var candidate in new[] { Staged, Posted, Discarded })
        {
            if (string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase))
            {
                canonical = candidate;
                return true;
            }
        }
        return false;
    }
}

public static class OpeningBalanceSourceFormat
{
    public const string Manual = "Manual";
    public const string Csv = "Csv";
    public const string Xlsx = "Xlsx";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Manual,
        Csv,
        Xlsx
    };

    public static string NormalizeOrThrow(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            var trimmed = value.Trim();
            foreach (var candidate in new[] { Manual, Csv, Xlsx })
            {
                if (string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }
        }

        throw new DomainValidationException(
            "invalid_opening_balance_format",
            $"Unsupported import source format '{value}'. Allowed: Manual, Csv, Xlsx.");
    }
}

public static class OpeningBalanceLimits
{
    public const int MaxRowsPerBatch = 5_000;
    public const int MaxFileSizeBytes = 5 * 1024 * 1024; // 5 MiB
    public const int MaxBatchNumberLength = 48;
    public const int MaxFileNameLength = 255;
    public const int MaxEntityKeyLength = 256;
    public const int MaxRefLength = 128;
    public const int MaxNotesLength = 500;
    public const int MaxDeviceIdLength = 128;
    public const int MaxOperationIdLength = 128;
    public const int MaxPayloadHashLength = 64;
    public const int MaxAccountCodeLength = 32;
    public const int MaxAccountNameLength = 120;
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;
}
