namespace Muhaasib.LoadTest;

public sealed record ReportOptionsSnapshot(
    int ShopCount,
    int DeviceCount,
    int SkuCount,
    int CustomerCount,
    int SupplierCount,
    int SteadyStateBills,
    int OfflineDrainBills,
    int PurchaseProbes,
    int ReportProbes,
    int WarmupIterations,
    bool ExternalTarget,
    bool SkipApiBuild);

public sealed class LoadTestOptions
{
    public int ShopCount { get; init; } = 5;
    public int DeviceCount { get; init; } = 10;
    public int SkuCount { get; init; } = 5000;
    public int CustomerCount { get; init; } = 200;
    public int SupplierCount { get; init; } = 10;
    public int SteadyStateBills { get; init; } = 500;
    public int OfflineDrainBills { get; init; } = 550;
    public int PurchaseProbes { get; init; } = 20;
    public int ReportProbes { get; init; } = 10;
    public int WarmupIterations { get; init; } = 2;
    public string? BaseUrl { get; init; }
    public string? OwnerConnectionString { get; init; }
    public string? AppConnectionString { get; init; }
    public string? ReportMarkdownPath { get; init; }
    public string? ReportJsonPath { get; init; }
    public string JwtSigningKey { get; init; } = "loadtest-ephemeral-signing-key-min-32-bytes-long-0001!!";
    public string JwtIssuer { get; init; } = "muhaasib-cloud";
    public string JwtAudience { get; init; } = "muhaasib-cloud-clients";
    public bool SkipApiBuild { get; init; }

    public ReportOptionsSnapshot ToReportSnapshot() => new(
        ShopCount: ShopCount,
        DeviceCount: DeviceCount,
        SkuCount: SkuCount,
        CustomerCount: CustomerCount,
        SupplierCount: SupplierCount,
        SteadyStateBills: SteadyStateBills,
        OfflineDrainBills: OfflineDrainBills,
        PurchaseProbes: PurchaseProbes,
        ReportProbes: ReportProbes,
        WarmupIterations: WarmupIterations,
        ExternalTarget: !string.IsNullOrWhiteSpace(BaseUrl),
        SkipApiBuild: SkipApiBuild);

    public static LoadTestOptions Parse(string[] args)
    {
        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
                continue;

            var eq = arg.IndexOf('=');
            if (eq > 0)
            {
                map[arg[2..eq]] = arg[(eq + 1)..];
            }
            else if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                map[arg[2..]] = args[++i];
            }
            else
            {
                map[arg[2..]] = "true";
            }
        }

        int GetInt(string key, int fallback) =>
            map.TryGetValue(key, out var raw) && int.TryParse(raw, out var val) && val > 0 ? val : fallback;

        string? GetStr(string key) =>
            map.TryGetValue(key, out var raw) && !string.IsNullOrWhiteSpace(raw) ? raw.Trim() : null;

        bool GetBool(string key) =>
            map.TryGetValue(key, out var raw) && bool.TryParse(raw, out var val) && val;

        var jwtKey = GetStr("jwt-signing-key") ?? Environment.GetEnvironmentVariable("Jwt__SigningKey");

        return new LoadTestOptions
        {
            ShopCount = Math.Clamp(GetInt("shops", 5), 2, 10),
            DeviceCount = Math.Clamp(GetInt("devices", 10), 2, 30),
            SkuCount = Math.Clamp(GetInt("skus", 5000), 100, 50000),
            CustomerCount = Math.Clamp(GetInt("customers", 200), 10, 5000),
            SupplierCount = Math.Clamp(GetInt("suppliers", 10), 2, 200),
            SteadyStateBills = Math.Clamp(GetInt("steady-bills", 500), 10, 5000),
            OfflineDrainBills = Math.Clamp(GetInt("offline-bills", 550), 10, 5000),
            PurchaseProbes = Math.Clamp(GetInt("purchases", 20), 1, 200),
            ReportProbes = Math.Clamp(GetInt("reports", 10), 1, 100),
            WarmupIterations = Math.Clamp(GetInt("warmup", 2), 1, 20),
            BaseUrl = GetStr("base-url"),
            OwnerConnectionString = GetStr("owner-cs"),
            AppConnectionString = GetStr("app-cs"),
            ReportMarkdownPath = GetStr("report-md"),
            ReportJsonPath = GetStr("report-json"),
            JwtSigningKey = string.IsNullOrWhiteSpace(jwtKey)
                ? "loadtest-ephemeral-signing-key-min-32-bytes-long-0001!!"
                : jwtKey,
            JwtIssuer = GetStr("jwt-issuer") ?? "muhaasib-cloud",
            JwtAudience = GetStr("jwt-audience") ?? "muhaasib-cloud-clients",
            SkipApiBuild = GetBool("skip-api-build")
        };
    }
}
