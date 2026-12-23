using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace Muhaasib.LoadTest;

public sealed record OperationBudget(
    string Operation,
    long MaxP95Ms,
    string Source);

public sealed record OperationSummary(
    string Operation,
    int TotalCount,
    int SuccessCount,
    int ClientErrorCount,
    int ServerErrorCount,
    int RateLimitedCount,
    long MinMs,
    long P50Ms,
    long P95Ms,
    long P99Ms,
    long MaxMs,
    long AvgMs,
    long BudgetP95Ms,
    string BudgetSource,
    bool Passed,
    int IdempotentReplayCount,
    int DiscrepancyCount,
    int RetryCount,
    IReadOnlyDictionary<string, int> SampleErrors,
    bool Unmeasured = false);

public sealed record DrainScenarioSummary(
    int QueuedBills,
    int UniqueBillsSent,
    int DuplicateRetriesSent,
    int DiscrepancyBillsSent,
    int ContentionBillsSent,
    int Accepted2xxCount,
    int IdempotentReplayCount,
    int DiscrepancyReturnedCount,
    int ServerErrorCount,
    int RateLimitedCount,
    int ClientErrorCount,
    int AttemptServerErrorCount,
    int AttemptRateLimitedCount,
    int AttemptTransportErrorCount,
    int TotalRetries,
    int MaxRetriesOnSingleBill,
    long TotalDrainMs,
    long DrainBudgetMs,
    decimal BillsPerSecond,
    int SseStreamsExpected,
    int SseStreamsOpened,
    int SseConnectedEventsReceived,
    int SseRefreshEventsReceived,
    int SseDisconnectErrors,
    bool DrainCompleted,
    bool Passed);

public sealed record LoadTestReport(
    DateTimeOffset StartedAtUtc,
    string GitCommit,
    string EnvironmentSummary,
    ReportOptionsSnapshot Options,
    long SeedDurationMs,
    long ApiStartupMs,
    IReadOnlyList<OperationSummary> Operations,
    DrainScenarioSummary Drain,
    IReadOnlyList<string> Findings,
    bool OverallPassed);

public sealed class MetricsCollector
{
    private sealed class Bucket
    {
        public readonly ConcurrentQueue<long> LatenciesMs = new();
        public readonly ConcurrentDictionary<string, int> ErrorSamples = new(StringComparer.Ordinal);
        public int Success;
        public int ClientError;
        public int ServerError;
        public int RateLimited;
        public int IdempotentReplay;
        public int Discrepancy;
        public int Retries;
    }

    private readonly ConcurrentDictionary<string, Bucket> _buckets = new(StringComparer.Ordinal);

    public static readonly IReadOnlyList<OperationBudget> Budgets =
    [
        new("steady.pos_checkout", 1000, "StoreOS-Cloud-Implementation-Plan.md (checkout p95 <= 1s)"),
        new("steady.pos_search", 300, "Proposed §22.1 engineering budget"),
        new("steady.products_list", 300, "Proposed §22.1 engineering budget"),
        new("steady.barcode_lookup", 250, "Proposed §22.1 engineering budget"),
        new("steady.inventory_query", 300, "Proposed §22.1 engineering budget"),
        new("steady.sales_list", 400, "Proposed §22.1 engineering budget"),
        new("steady.sync_policy_eval", 300, "Proposed §22.1 engineering budget"),
        new("watchlist.purchase_wac", 1000, "Proposed §22.1 watch-list budget (#4)"),
        new("watchlist.day_end_closing", 1500, "Proposed §22.1 watch-list budget (#12)"),
        new("watchlist.dashboard_report", 1000, "Proposed §22.1 watch-list budget"),
        new("drain.sync_policy_eval", 300, "Proposed §22.1 engineering budget (#17)"),
        new("drain.pos_checkout", 1000, "StoreOS-Cloud-Implementation-Plan.md (checkout p95 <= 1s)")
    ];

    public void Record(
        string operation,
        long elapsedMs,
        int statusCode,
        bool isIdempotentReplay = false,
        bool hasDiscrepancy = false,
        int retryCount = 0,
        string? errorSample = null)
    {
        var bucket = _buckets.GetOrAdd(operation, _ => new Bucket());
        bucket.LatenciesMs.Enqueue(elapsedMs);

        if (retryCount > 0)
            Interlocked.Add(ref bucket.Retries, retryCount);

        if (statusCode >= 200 && statusCode < 300)
        {
            Interlocked.Increment(ref bucket.Success);
            if (isIdempotentReplay)
                Interlocked.Increment(ref bucket.IdempotentReplay);
            if (hasDiscrepancy)
                Interlocked.Increment(ref bucket.Discrepancy);
        }
        else if (statusCode == 429)
        {
            Interlocked.Increment(ref bucket.RateLimited);
            RecordErrorSample(bucket, $"HTTP 429: {errorSample ?? "rate_limited"}");
        }
        else if (statusCode >= 400 && statusCode < 500)
        {
            Interlocked.Increment(ref bucket.ClientError);
            RecordErrorSample(bucket, $"HTTP {statusCode}: {errorSample ?? "client_error"}");
        }
        else
        {
            Interlocked.Increment(ref bucket.ServerError);
            RecordErrorSample(bucket, $"HTTP {statusCode}: {errorSample ?? "server_error"}");
        }
    }

    private static void RecordErrorSample(Bucket bucket, string key)
    {
        var corrIdx = key.IndexOf(",\"correlationId\"", StringComparison.OrdinalIgnoreCase);
        var deduped = corrIdx > 0 ? key[..corrIdx] + "}" : key;
        var normalized = deduped.Length > 180 ? deduped[..180] : deduped;
        if (bucket.ErrorSamples.Count < 10 || bucket.ErrorSamples.ContainsKey(normalized))
        {
            bucket.ErrorSamples.AddOrUpdate(normalized, 1, (_, count) => count + 1);
        }
    }

    public IReadOnlyList<OperationSummary> BuildSummaries()
    {
        var summaries = new List<OperationSummary>();
        var budgetLookup = Budgets.ToDictionary(b => b.Operation, StringComparer.Ordinal);
        var orderedNames = Budgets.Select(b => b.Operation)
            .Concat(_buckets.Keys.Where(k => !budgetLookup.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal);

        foreach (var op in orderedNames)
        {
            budgetLookup.TryGetValue(op, out var budget);
            long maxP95 = budget?.MaxP95Ms ?? 1000;
            string source = budget?.Source ?? "Default";

            if (!_buckets.TryGetValue(op, out var bucket))
            {
                summaries.Add(new OperationSummary(
                    Operation: op,
                    TotalCount: 0,
                    SuccessCount: 0,
                    ClientErrorCount: 0,
                    ServerErrorCount: 0,
                    RateLimitedCount: 0,
                    MinMs: 0,
                    P50Ms: 0,
                    P95Ms: 0,
                    P99Ms: 0,
                    MaxMs: 0,
                    AvgMs: 0,
                    BudgetP95Ms: maxP95,
                    BudgetSource: source,
                    Passed: false,
                    IdempotentReplayCount: 0,
                    DiscrepancyCount: 0,
                    RetryCount: 0,
                    SampleErrors: new Dictionary<string, int>(StringComparer.Ordinal)
                    {
                        ["unmeasured: 0 samples recorded"] = 1
                    },
                    Unmeasured: true));
                continue;
            }

            var values = bucket.LatenciesMs.ToArray();
            if (values.Length == 0)
            {
                summaries.Add(new OperationSummary(
                    Operation: op,
                    TotalCount: 0,
                    SuccessCount: 0,
                    ClientErrorCount: 0,
                    ServerErrorCount: 0,
                    RateLimitedCount: 0,
                    MinMs: 0,
                    P50Ms: 0,
                    P95Ms: 0,
                    P99Ms: 0,
                    MaxMs: 0,
                    AvgMs: 0,
                    BudgetP95Ms: maxP95,
                    BudgetSource: source,
                    Passed: false,
                    IdempotentReplayCount: 0,
                    DiscrepancyCount: 0,
                    RetryCount: 0,
                    SampleErrors: new Dictionary<string, int>(StringComparer.Ordinal)
                    {
                        ["unmeasured: 0 samples recorded"] = 1
                    },
                    Unmeasured: true));
                continue;
            }

            Array.Sort(values);
            long min = values[0];
            long max = values[^1];
            long sum = 0;
            foreach (var v in values) sum += v;
            long avg = sum / values.Length;
            long p50 = Percentile(values, 50);
            long p95 = Percentile(values, 95);
            long p99 = Percentile(values, 99);

            bool passed = p95 <= maxP95 && bucket.ServerError == 0 && bucket.ClientError == 0 && bucket.RateLimited == 0;

            summaries.Add(new OperationSummary(
                Operation: op,
                TotalCount: values.Length,
                SuccessCount: bucket.Success,
                ClientErrorCount: bucket.ClientError,
                ServerErrorCount: bucket.ServerError,
                RateLimitedCount: bucket.RateLimited,
                MinMs: min,
                P50Ms: p50,
                P95Ms: p95,
                P99Ms: p99,
                MaxMs: max,
                AvgMs: avg,
                BudgetP95Ms: maxP95,
                BudgetSource: source,
                Passed: passed,
                IdempotentReplayCount: bucket.IdempotentReplay,
                DiscrepancyCount: bucket.Discrepancy,
                RetryCount: bucket.Retries,
                SampleErrors: new Dictionary<string, int>(bucket.ErrorSamples, StringComparer.Ordinal),
                Unmeasured: false));
        }

        return summaries;
    }

    private static long Percentile(long[] sorted, int pct)
    {
        if (sorted.Length == 0) return 0;
        var index = (int)Math.Ceiling((pct * sorted.Length) / 100m) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Length - 1)];
    }
}

public static class ReportFormatter
{
    public static string ToMarkdown(LoadTestReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Muhaasib Performance Baseline Report (#34)");
        sb.AppendLine();
        sb.AppendLine($"- **Date (UTC):** {report.StartedAtUtc:yyyy-MM-dd HH:mm:ss}Z");
        sb.AppendLine($"- **Git Revision (API & Harness):** `{report.GitCommit}`");
        sb.AppendLine($"- **Environment:** {report.EnvironmentSummary}");
        sb.AppendLine($"- **Scale:** {report.Options.ShopCount} shops (+ 1 central godown), {report.Options.DeviceCount} devices, {report.Options.SkuCount:N0} SKUs, {report.Options.CustomerCount:N0} customers, {report.Options.SupplierCount:N0} suppliers");
        sb.AppendLine($"- **Seed Duration:** {report.SeedDurationMs:N0} ms | **API Startup:** {report.ApiStartupMs:N0} ms");
        sb.AppendLine($"- **Overall Result:** {(report.OverallPassed ? "**PASS**" : "**FAIL (see findings)**")}");
        sb.AppendLine();
        sb.AppendLine("## Budget Notes");
        sb.AppendLine();
        sb.AppendLine("- `requirements.md` §22.1 defines target scale and responsiveness expectations without fixed millisecond thresholds.");
        sb.AppendLine("- `checkout p95 <= 1000 ms` is sourced from `docs/StoreOS-Cloud-Implementation-Plan.md` (business alert threshold).");
        sb.AppendLine("- All other P95 thresholds below are proposed engineering budgets documented for §22.1 validation and pre-go-live regression checks.");
        sb.AppendLine();
        sb.AppendLine("## Scenario A & Watch-List Hot Paths");
        sb.AppendLine();
        sb.AppendLine("| Operation | Count | 2xx | 4xx | 429 | 5xx | Min (ms) | P50 (ms) | P95 (ms) | P99 (ms) | Max (ms) | Budget P95 | Status |");
        sb.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :---: |");
        foreach (var op in report.Operations)
        {
            var statusLabel = op.Unmeasured ? "UNMEASURED (FAIL)" : (op.Passed ? "PASS" : "FAIL");
            sb.AppendLine(
                $"| `{op.Operation}` | {op.TotalCount} | {op.SuccessCount} | {op.ClientErrorCount} | {op.RateLimitedCount} | {op.ServerErrorCount} | {op.MinMs} | {op.P50Ms} | {op.P95Ms} | {op.P99Ms} | {op.MaxMs} | <= {op.BudgetP95Ms} ms | {statusLabel} |");
        }
        sb.AppendLine();

        var errorOps = report.Operations.Where(o => o.SampleErrors.Count > 0).ToList();
        if (errorOps.Count > 0)
        {
            sb.AppendLine("### Sample Errors");
            sb.AppendLine();
            foreach (var op in errorOps)
            {
                foreach (var (msg, count) in op.SampleErrors)
                {
                    sb.AppendLine($"- `{op.Operation}` ({count}x): `{msg}`");
                }
            }
            sb.AppendLine();
        }

        var d = report.Drain;
        sb.AppendLine("## Scenario B — Offline Backlog Drain (10 Devices Reconnecting)");
        sb.AppendLine();
        sb.AppendLine($"- **Result:** {(d.Passed ? "**PASS**" : "**FAIL**")}");
        sb.AppendLine($"- **Total Queued Bills Attempted:** {d.QueuedBills} ({d.UniqueBillsSent} unique + {d.DuplicateRetriesSent} intentional idempotent retries)");
        sb.AppendLine($"- **Contention Bills (same SKU across sibling devices):** {d.ContentionBillsSent}");
        sb.AppendLine($"- **Zero-Stock Discrepancy Bills:** {d.DiscrepancyBillsSent} sent, {d.DiscrepancyReturnedCount} returned `HasStockDiscrepancies=true`");
        sb.AppendLine($"- **Accepted (2xx):** {d.Accepted2xxCount} | **Idempotent Replays:** {d.IdempotentReplayCount}");
        sb.AppendLine($"- **Final Bill Errors:** 4xx={d.ClientErrorCount}, 429={d.RateLimitedCount}, 5xx/Transport={d.ServerErrorCount}");
        sb.AppendLine($"- **Attempt-Level Transient Failures (incl. recovered retries):** 429={d.AttemptRateLimitedCount}, 5xx={d.AttemptServerErrorCount}, transport={d.AttemptTransportErrorCount}");
        sb.AppendLine($"- **Retries:** total={d.TotalRetries}, max on single bill={d.MaxRetriesOnSingleBill}");
        if (d.DrainCompleted)
        {
            sb.AppendLine($"- **Wall-Clock Completed Drain Time:** {d.TotalDrainMs:N0} ms (budget <= {d.DrainBudgetMs:N0} ms) — **{d.BillsPerSecond:F2} bills/sec** (includes intentional duplicate retries)");
        }
        else
        {
            sb.AppendLine($"- **Wall-Clock Attempt Time (incomplete drain):** {d.TotalDrainMs:N0} ms (budget <= {d.DrainBudgetMs:N0} ms) — **{d.BillsPerSecond:F2} attempts/sec** (includes failed checkouts and intentional duplicate retries; completed drain time not measured)");
        }
        sb.AppendLine($"- **Realtime SSE Fan-Out:** {d.SseStreamsOpened}/{d.SseStreamsExpected} streams opened, {d.SseConnectedEventsReceived} connected events, {d.SseRefreshEventsReceived} workload refresh events received, {d.SseDisconnectErrors} stream errors");
        sb.AppendLine();

        sb.AppendLine("## Findings & Follow-Up Tickets");
        sb.AppendLine();
        if (report.Findings.Count == 0)
        {
            sb.AppendLine("All hot-path latency budgets and offline-drain reliability checks passed at §22.1 target scale.");
        }
        else
        {
            foreach (var f in report.Findings)
            {
                sb.AppendLine($"- {f}");
            }
        }
        sb.AppendLine();
        sb.AppendLine("## Reproduce");
        sb.AppendLine();
        sb.AppendLine("```bash");
        sb.AppendLine("DOCKER_HOST=\"unix:///run/user/$(id -u)/podman/podman.sock\" TESTCONTAINERS_RYUK_DISABLED=true \\");
        sb.AppendLine("  dotnet run --project tools/loadtest/Muhaasib.LoadTest -c Release -- \\");
        sb.AppendLine("  --report-md docs/PERF_BASELINE_REPORT.md");
        sb.AppendLine("```");
        return sb.ToString();
    }

    public static string ToJson(LoadTestReport report) =>
        JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true
        });
}
