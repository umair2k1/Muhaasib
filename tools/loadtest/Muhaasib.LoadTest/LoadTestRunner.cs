using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Muhaasib.Application.Purchasing.StockIn;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Domain.Sales;

namespace Muhaasib.LoadTest;

public sealed class LoadTestRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _baseUrl;
    private readonly SeededEnvironment _env;
    private readonly LoadTestOptions _options;
    private readonly MetricsCollector _metrics = new();
    private readonly HttpClient _sharedClient;

    public LoadTestRunner(string baseUrl, SeededEnvironment env, LoadTestOptions options)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _env = env;
        _options = options;
        _sharedClient = new HttpClient
        {
            BaseAddress = new Uri(_baseUrl),
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    public async Task<(IReadOnlyList<OperationSummary> Ops, DrainScenarioSummary Drain, IReadOnlyList<string> Findings)> RunAsync(
        CancellationToken ct)
    {
        var stockedSkus = _env.Skus.Where(s => !s.IsZeroStock).ToList();
        var zeroStockSkus = _env.Skus.Where(s => s.IsZeroStock).ToList();
        var owner = _env.Devices[0];

        // 0. Ensure default financial accounts exist via real API (Owner)
        Console.WriteLine("Ensuring default financial accounts...");
        using (var req = CreateRequest(HttpMethod.Post, "/api/cash/accounts/ensure-defaults", owner))
        using (var resp = await _sharedClient.SendAsync(req, ct))
        {
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                throw new InvalidOperationException($"ensure-defaults failed: HTTP {(int)resp.StatusCode} {body}");
            }
        }

        // Verify real password login path once (outside measured steady-state hot path)
        using (var loginReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new
            {
                tenantId = _env.TenantId,
                email = owner.Email,
                password = _env.OwnerPassword,
                deviceId = owner.DeviceId,
                deviceName = "LoadTest Owner Smoke",
                platform = "android"
            })
        })
        using (var loginResp = await _sharedClient.SendAsync(loginReq, ct))
        {
            if (!loginResp.IsSuccessStatusCode)
            {
                var body = await loginResp.Content.ReadAsStringAsync(ct);
                throw new InvalidOperationException($"Owner login smoke check failed: HTTP {(int)loginResp.StatusCode} {body}");
            }
        }

        // 1. Warmup (excluded from metrics)
        Console.WriteLine($"Running warmup ({_options.WarmupIterations} iterations per hot endpoint)...");
        for (int i = 0; i < _options.WarmupIterations; i++)
        {
            var sku = stockedSkus[i % stockedSkus.Count];
            await SendMeasuredAsync("warmup", HttpMethod.Get, $"/api/pos/search?q={Uri.EscapeDataString(sku.SearchTerm)}", owner, null, null, record: false, ct);
            await SendMeasuredAsync("warmup", HttpMethod.Get, "/api/products?page=1&pageSize=25", owner, null, null, record: false, ct);
            await SendMeasuredAsync("warmup", HttpMethod.Get, $"/api/pos/barcode/{Uri.EscapeDataString(sku.Barcode)}", owner, null, null, record: false, ct);
            await SendMeasuredAsync("warmup", HttpMethod.Get, "/api/inventory?page=1&pageSize=25", owner, null, null, record: false, ct);
            await SendMeasuredAsync("warmup", HttpMethod.Get, "/api/sales?page=1&pageSize=25", owner, null, null, record: false, ct);
        }

        // 2. Scenario A — Steady-state peak mix (10 concurrent devices across 5 shops)
        Console.WriteLine($"Scenario A: Driving {_options.SteadyStateBills} bills + concurrent hot-path reads across {_env.Devices.Count} devices...");
        var scenarioAStartTicks = Stopwatch.GetTimestamp();
        int billsPerDevice = _options.SteadyStateBills / _env.Devices.Count;
        int extraBills = _options.SteadyStateBills % _env.Devices.Count;

        var steadyTasks = _env.Devices.Select(device => Task.Run(async () =>
        {
            int count = billsPerDevice + (device.Index < extraBills ? 1 : 0);
            var localRng = new Random(1000 + device.Index);
            for (int i = 0; i < count; i++)
            {
                var sku = stockedSkus[localRng.Next(stockedSkus.Count)];
                var customerId = _env.CustomerIds[localRng.Next(_env.CustomerIds.Count)];

                // Interleave realistic POS reads while keeping per-user req/min below 200.
                switch (i % 6)
                {
                    case 0:
                        await SendMeasuredAsync("steady.pos_search", HttpMethod.Get,
                            $"/api/pos/search?q={Uri.EscapeDataString(sku.SearchTerm)}", device, null, null, record: true, ct);
                        break;
                    case 1:
                        await SendMeasuredAsync("steady.products_list", HttpMethod.Get,
                            $"/api/products?search={Uri.EscapeDataString(sku.SearchTerm)}&page=1&pageSize=25", device, null, null, record: true, ct);
                        break;
                    case 2:
                        await SendMeasuredAsync("steady.barcode_lookup", HttpMethod.Get,
                            $"/api/pos/barcode/{Uri.EscapeDataString(sku.Barcode)}", device, null, null, record: true, ct);
                        break;
                    case 3:
                        await SendMeasuredAsync("steady.inventory_query", HttpMethod.Get,
                            "/api/inventory?page=1&pageSize=25", device, null, null, record: true, ct);
                        break;
                    case 4:
                        await SendMeasuredAsync("steady.sales_list", HttpMethod.Get,
                            "/api/sales?page=1&pageSize=25", device, null, null, record: true, ct);
                        break;
                    default:
                        await SendMeasuredAsync("steady.sync_policy_eval", HttpMethod.Post,
                            "/api/sync/policy/evaluate", device,
                            new
                            {
                                operationId = Guid.NewGuid().ToString("D"),
                                branchId = device.BranchId,
                                pendingValue = sku.SellPrice,
                                pendingCount = 1,
                                offlineSince = (DateTimeOffset?)null
                            },
                            null, record: true, ct);
                        break;
                }

                // Bill creation (mixed Cash / UPI / Credit across devices)
                string paymentMode = (i % 5) switch
                {
                    0 => PaymentMode.UPI,
                    1 => PaymentMode.Credit,
                    _ => PaymentMode.Cash
                };
                var lineTotal = sku.SellPrice;
                var checkout = new CheckoutCommand(
                    Lines:
                    [
                        new CheckoutCartLine(sku.ProductId, 1, null, false, null, sku.VariantId)
                    ],
                    CustomerId: paymentMode == PaymentMode.Credit ? customerId : (i % 2 == 0 ? customerId : null),
                    WalkInCustomerName: paymentMode == PaymentMode.Credit ? null : (i % 2 == 0 ? null : "Walk-in"),
                    InvoiceDiscount: 0m,
                    InvoiceType: InvoiceType.TaxInvoice,
                    Payments: paymentMode == PaymentMode.Credit
                        ? []
                        : [new CheckoutPayment(paymentMode, lineTotal)],
                    Description: "LoadTest steady-state sale");

                var idemKey = Guid.NewGuid().ToString("D");
                await SendMeasuredAsync("steady.pos_checkout", HttpMethod.Post, "/api/pos/checkout", device, checkout, idemKey, record: true, ct);
            }
        }, ct)).ToList();

        await Task.WhenAll(steadyTasks);

        // 3. Watch-list probes (#4 pooled WAC recalculation, #12 daily close aggregation, owner dashboard)
        Console.WriteLine($"Running watch-list probes ({_options.PurchaseProbes} WAC purchases, {_options.ReportProbes} report calls)...");
        var todayIst = TimeZoneInfo.ConvertTime(TimeProvider.System.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"));
        var businessDate = DateOnly.FromDateTime(todayIst.DateTime).ToString("yyyy-MM-dd");

        for (int i = 0; i < _options.PurchaseProbes; i++)
        {
            var sku = stockedSkus[i % stockedSkus.Count];
            var supplierId = _env.SupplierIds[i % _env.SupplierIds.Count];
            var purchase = new StockInCommand(
                ProductId: sku.ProductId,
                Qty: 10,
                PurchaseRate: decimal.Round(sku.PurchasePrice * (1m + ((i % 3) * 0.02m)), 2),
                SupplierId: supplierId,
                SupplierName: null,
                SupplierPhone: null,
                SupplierAddress: null,
                PurchaseDate: DateOnly.FromDateTime(todayIst.DateTime),
                SupplierInvoiceNo: $"LT-PO-{i + 1:D4}",
                Imeis: null,
                ProductVariantId: sku.VariantId,
                Freight: 50m);
            await SendMeasuredAsync("watchlist.purchase_wac", HttpMethod.Post, "/api/purchases", owner, purchase,
                Guid.NewGuid().ToString("D"), record: true, ct);
        }

        for (int i = 0; i < _options.ReportProbes; i++)
        {
            var shopBranch = _env.ShopBranchIds[i % _env.ShopBranchIds.Count];
            await SendMeasuredAsync("watchlist.day_end_closing", HttpMethod.Get,
                $"/api/reports/day-end-closing?branchId={shopBranch}&date={businessDate}", owner, null, null, record: true, ct);
            await SendMeasuredAsync("watchlist.dashboard_report", HttpMethod.Get,
                $"/api/reports/dashboard?branchId={shopBranch}", owner, null, null, record: true, ct);
        }

        // Wait for the 60s fixed GlobalLimiter window from Scenario A to roll over before the offline-reconnect burst
        // so Scenario B measures an isolated reconnect day rather than back-to-back compressed bursts hitting 200 req/min/user.
        var elapsedSinceA = ElapsedMs(scenarioAStartTicks);
        if (elapsedSinceA < 62_000)
        {
            var waitMs = 62_000 - elapsedSinceA;
            Console.WriteLine($"Waiting {waitMs / 1000}s for fixed 60s per-user rate-limit window rollover before Scenario B (isolated reconnect burst)...");
            await Task.Delay(TimeSpan.FromMilliseconds(waitMs), ct);
        }

        // 4. Scenario B — Offline backlog drain (10 devices reconnecting with 550 queued bills + 10 live SSE streams)
        Console.WriteLine($"Scenario B: Opening {_env.Devices.Count} live SSE streams and draining {_options.OfflineDrainBills} queued bills...");
        var sseCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        int sseOpened = 0;
        int sseConnectedEvents = 0;
        int sseRefreshEvents = 0;
        int sseErrors = 0;

        var sseReady = new List<Task>(_env.Devices.Count);
        var sseTasks = new List<Task>(_env.Devices.Count);
        foreach (var device in _env.Devices)
        {
            var connectedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            sseReady.Add(connectedTcs.Task);
            sseTasks.Add(Task.Run(async () =>
            {
                try
                {
                    using var sseClient = new HttpClient
                    {
                        BaseAddress = new Uri(_baseUrl),
                        Timeout = Timeout.InfiniteTimeSpan
                    };
                    using var req = CreateRequest(HttpMethod.Get, $"/api/realtime/events?branchId={device.BranchId}", device);
                    using var resp = await sseClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, sseCts.Token);
                    if (!resp.IsSuccessStatusCode)
                    {
                        Interlocked.Increment(ref sseErrors);
                        connectedTcs.TrySetResult();
                        return;
                    }

                    Interlocked.Increment(ref sseOpened);
                    connectedTcs.TrySetResult();

                    await using var stream = await resp.Content.ReadAsStreamAsync(sseCts.Token);
                    using var reader = new StreamReader(stream);
                    string currentEvent = string.Empty;
                    while (!sseCts.Token.IsCancellationRequested)
                    {
                        var line = await reader.ReadLineAsync(sseCts.Token);
                        if (line is null)
                        {
                            if (!sseCts.Token.IsCancellationRequested)
                            {
                                Interlocked.Increment(ref sseErrors);
                            }
                            break;
                        }
                        if (line.StartsWith("event:", StringComparison.Ordinal))
                        {
                            currentEvent = line["event:".Length..].Trim();
                        }
                        else if (line.StartsWith("data:", StringComparison.Ordinal))
                        {
                            if (string.Equals(currentEvent, "connected", StringComparison.OrdinalIgnoreCase))
                            {
                                Interlocked.Increment(ref sseConnectedEvents);
                            }
                            else if (string.Equals(currentEvent, "refresh", StringComparison.OrdinalIgnoreCase))
                            {
                                Interlocked.Increment(ref sseRefreshEvents);
                            }
                        }
                        else if (line.Length == 0)
                        {
                            currentEvent = string.Empty;
                        }
                    }
                }
                catch (OperationCanceledException) when (sseCts.IsCancellationRequested)
                {
                    // Normal shutdown after drain completes
                }
                catch
                {
                    Interlocked.Increment(ref sseErrors);
                    connectedTcs.TrySetResult();
                }
            }, sseCts.Token));
        }

        await Task.WhenAny(Task.WhenAll(sseReady), Task.Delay(TimeSpan.FromSeconds(5), ct));

        // Pre-build queued bills per device:
        // - ~5% intentional idempotent duplicate retries (exact same Idempotency-Key & payload)
        // - ~5% zero-stock discrepancy bills (using zeroStockSkus)
        // - ~4% same-SKU contention bills (shared contentionSku across sibling devices in same shop)
        var contentionSku = stockedSkus[0];
        var deviceQueues = _env.Devices.Select(d => new List<(CheckoutCommand Cmd, string IdemKey, bool IsDup, bool IsDiscrepancy, bool IsContention)>()).ToList();

        int drainPerDevice = _options.OfflineDrainBills / _env.Devices.Count;
        int drainExtra = _options.OfflineDrainBills % _env.Devices.Count;
        int uniqueBillsSent = 0;
        int dupRetriesSent = 0;
        int discrepancyBillsSent = 0;
        int contentionBillsSent = 0;

        for (int d = 0; d < _env.Devices.Count; d++)
        {
            int targetCount = drainPerDevice + (d < drainExtra ? 1 : 0);
            var rng = new Random(5000 + d);
            for (int i = 0; i < targetCount; i++)
            {
                bool isDup = i > 0 && i % 20 == 0;
                if (isDup && deviceQueues[d].Count > 0)
                {
                    var prev = deviceQueues[d][^1];
                    deviceQueues[d].Add((prev.Cmd, prev.IdemKey, true, prev.IsDiscrepancy, prev.IsContention));
                    dupRetriesSent++;
                    continue;
                }

                bool isDiscrepancy = zeroStockSkus.Count > 0 && i % 20 == 10;
                bool isContention = !isDiscrepancy && i % 25 == 5;
                var sku = isDiscrepancy
                    ? zeroStockSkus[rng.Next(zeroStockSkus.Count)]
                    : isContention
                        ? contentionSku
                        : stockedSkus[rng.Next(stockedSkus.Count)];

                var customerId = _env.CustomerIds[rng.Next(_env.CustomerIds.Count)];
                var total = sku.SellPrice;
                var cmd = new CheckoutCommand(
                    Lines: [new CheckoutCartLine(sku.ProductId, 1, null, false, null, sku.VariantId)],
                    CustomerId: customerId,
                    WalkInCustomerName: null,
                    InvoiceDiscount: 0m,
                    InvoiceType: InvoiceType.TaxInvoice,
                    Payments: [new CheckoutPayment(PaymentMode.Cash, total)],
                    Description: isDiscrepancy ? "Offline zero-stock bill" : "Offline queued bill");
                var key = Guid.NewGuid().ToString("D");

                deviceQueues[d].Add((cmd, key, false, isDiscrepancy, isContention));
                uniqueBillsSent++;
                if (isDiscrepancy) discrepancyBillsSent++;
                if (isContention) contentionBillsSent++;
            }
        }

        int accepted2xx = 0;
        int replayCount = 0;
        int discrepancyReturned = 0;
        int drain4xx = 0;
        int drain429 = 0;
        int drain5xx = 0;
        int attempt429 = 0;
        int attempt5xx = 0;
        int attemptTransportErrors = 0;
        int totalRetries = 0;
        int maxRetriesSingle = 0;

        var drainStartTicks = Stopwatch.GetTimestamp();
        var drainTasks = _env.Devices.Select(device => Task.Run(async () =>
        {
            var queue = deviceQueues[device.Index];
            for (int i = 0; i < queue.Count; i++)
            {
                var item = queue[i];
                // Mirror OfflineSyncEngine: policy check before submitting queued op
                await SendMeasuredAsync("drain.sync_policy_eval", HttpMethod.Post, "/api/sync/policy/evaluate", device,
                    new
                    {
                        operationId = item.IdemKey,
                        branchId = device.BranchId,
                        pendingValue = 500m,
                        pendingCount = queue.Count - i,
                        offlineSince = TimeProvider.System.GetUtcNow().AddHours(-6)
                    },
                    null, record: true, ct);

                // Bounded exponential backoff (max 3 retries on transient 5xx/429/transport only; never retry permanent 4xx)
                int attempt = 0;
                int retries = 0;
                int statusCode = 0;
                bool isReplay = false;
                bool hasDisc = false;
                string? errSample = null;
                var opStart = Stopwatch.GetTimestamp();

                while (true)
                {
                    attempt++;
                    using var req = CreateRequest(
                        HttpMethod.Post,
                        "/api/pos/checkout",
                        device,
                        item.Cmd,
                        item.IdemKey,
                        offlineSync: true,
                        retryCount: attempt - 1);
                    try
                    {
                        using var resp = await _sharedClient.SendAsync(req, ct);
                        statusCode = (int)resp.StatusCode;
                        isReplay = resp.Headers.TryGetValues("Idempotent-Replayed", out var vals)
                            && vals.Any(v => string.Equals(v, "true", StringComparison.OrdinalIgnoreCase));

                        if (resp.IsSuccessStatusCode)
                        {
                            var body = await resp.Content.ReadAsStringAsync(ct);
                            if (body.Contains("\"hasStockDiscrepancies\":true", StringComparison.OrdinalIgnoreCase))
                                hasDisc = true;
                            break;
                        }

                        var errBody = await resp.Content.ReadAsStringAsync(ct);
                        errSample = TrimError(errBody);

                        if (statusCode == 429) Interlocked.Increment(ref attempt429);
                        else if (statusCode >= 500) Interlocked.Increment(ref attempt5xx);

                        bool isTransient = statusCode >= 500 || statusCode == 429;
                        if (!isTransient || attempt >= 4)
                            break;

                        retries++;
                        await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt), ct);
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        statusCode = 0;
                        errSample = ex.GetType().Name;
                        Interlocked.Increment(ref attemptTransportErrors);
                        if (attempt >= 4)
                            break;

                        retries++;
                        await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt), ct);
                    }
                }

                var elapsed = ElapsedMs(opStart);
                _metrics.Record("drain.pos_checkout", elapsed, statusCode, isReplay, hasDisc, retries, errSample);

                if (retries > 0)
                {
                    Interlocked.Add(ref totalRetries, retries);
                    UpdateMax(ref maxRetriesSingle, retries);
                }

                if (statusCode >= 200 && statusCode < 300)
                {
                    Interlocked.Increment(ref accepted2xx);
                    if (isReplay) Interlocked.Increment(ref replayCount);
                    if (hasDisc) Interlocked.Increment(ref discrepancyReturned);
                }
                else if (statusCode == 429) Interlocked.Increment(ref drain429);
                else if (statusCode >= 400 && statusCode < 500) Interlocked.Increment(ref drain4xx);
                else Interlocked.Increment(ref drain5xx);
            }
        }, ct)).ToList();

        await Task.WhenAll(drainTasks);
        var totalDrainMs = ElapsedMs(drainStartTicks);

        // Give SSE streams a brief beat to flush trailing events, then close cleanly.
        await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
        await sseCts.CancelAsync();
        await Task.WhenAll(sseTasks);

        decimal billsPerSecond = totalDrainMs > 0
            ? decimal.Round((_options.OfflineDrainBills * 1000m) / totalDrainMs, 2)
            : 0m;

        const long drainBudgetMs = 60_000;
        bool drainCompleted = drain5xx == 0 && drain429 == 0 && drain4xx == 0;
        bool sseHealthy = sseOpened == _env.Devices.Count && sseErrors == 0 && sseRefreshEvents > 0;
        bool drainPassed = totalDrainMs <= drainBudgetMs
            && drainCompleted
            && attempt5xx == 0
            && attempt429 == 0
            && attemptTransportErrors == 0
            && maxRetriesSingle <= 3
            && replayCount == dupRetriesSent
            && discrepancyReturned == discrepancyBillsSent
            && sseHealthy;

        var drainSummary = new DrainScenarioSummary(
            QueuedBills: _options.OfflineDrainBills,
            UniqueBillsSent: uniqueBillsSent,
            DuplicateRetriesSent: dupRetriesSent,
            DiscrepancyBillsSent: discrepancyBillsSent,
            ContentionBillsSent: contentionBillsSent,
            Accepted2xxCount: accepted2xx,
            IdempotentReplayCount: replayCount,
            DiscrepancyReturnedCount: discrepancyReturned,
            ServerErrorCount: drain5xx,
            RateLimitedCount: drain429,
            ClientErrorCount: drain4xx,
            AttemptServerErrorCount: attempt5xx,
            AttemptRateLimitedCount: attempt429,
            AttemptTransportErrorCount: attemptTransportErrors,
            TotalRetries: totalRetries,
            MaxRetriesOnSingleBill: maxRetriesSingle,
            TotalDrainMs: totalDrainMs,
            DrainBudgetMs: drainBudgetMs,
            BillsPerSecond: billsPerSecond,
            SseStreamsExpected: _env.Devices.Count,
            SseStreamsOpened: sseOpened,
            SseConnectedEventsReceived: sseConnectedEvents,
            SseRefreshEventsReceived: sseRefreshEvents,
            SseDisconnectErrors: sseErrors,
            DrainCompleted: drainCompleted,
            Passed: drainPassed);

        var ops = _metrics.BuildSummaries();
        var findings = new List<string>();
        foreach (var op in ops.Where(o => !o.Passed))
        {
            if (op.Unmeasured)
            {
                findings.Add($"`{op.Operation}` was unmeasured (0 samples recorded).");
                continue;
            }
            if (op.P95Ms > op.BudgetP95Ms)
                findings.Add($"`{op.Operation}` P95 {op.P95Ms} ms exceeded budget <= {op.BudgetP95Ms} ms ({op.BudgetSource}).");
            if (op.ServerErrorCount > 0)
                findings.Add($"`{op.Operation}` had {op.ServerErrorCount} 5xx/server errors.");
            if (op.RateLimitedCount > 0)
                findings.Add($"`{op.Operation}` had {op.RateLimitedCount} HTTP 429 rate-limited responses (GlobalLimiter 200 req/min/sub).");
            if (op.ClientErrorCount > 0)
                findings.Add($"`{op.Operation}` had {op.ClientErrorCount} unexpected 4xx responses.");
        }

        if (totalDrainMs > drainBudgetMs)
            findings.Add($"Offline backlog drain took {totalDrainMs} ms (exceeded <= {drainBudgetMs} ms budget).");
        if (attempt5xx > 0 || attempt429 > 0 || attemptTransportErrors > 0)
            findings.Add($"Scenario B attempt-level transient failures: 5xx={attempt5xx}, 429={attempt429}, transport={attemptTransportErrors}.");
        if (replayCount != dupRetriesSent)
            findings.Add($"Idempotent replay mismatch: expected {dupRetriesSent}, observed {replayCount}.");
        if (discrepancyReturned != discrepancyBillsSent)
            findings.Add($"Zero-stock discrepancy mismatch: expected {discrepancyBillsSent}, observed {discrepancyReturned}.");
        if (sseOpened != _env.Devices.Count)
            findings.Add($"Realtime SSE fan-out opened only {sseOpened}/{_env.Devices.Count} expected streams.");
        if (sseErrors > 0)
            findings.Add($"Realtime SSE fan-out recorded {sseErrors} stream error(s) out of {_env.Devices.Count} devices.");
        if (sseRefreshEvents == 0)
            findings.Add("Realtime SSE fan-out received 0 workload refresh events during backlog drain.");

        return (ops, drainSummary, findings);
    }

    private async Task SendMeasuredAsync(
        string operation,
        HttpMethod method,
        string path,
        SeededDevice device,
        object? payload,
        string? idempotencyKey,
        bool record,
        CancellationToken ct)
    {
        var start = Stopwatch.GetTimestamp();
        int statusCode = 0;
        bool isReplay = false;
        string? errorSample = null;
        try
        {
            using var req = CreateRequest(method, path, device, payload, idempotencyKey);
            using var resp = await _sharedClient.SendAsync(req, ct);
            statusCode = (int)resp.StatusCode;
            isReplay = resp.Headers.TryGetValues("Idempotent-Replayed", out var vals)
                && vals.Any(v => string.Equals(v, "true", StringComparison.OrdinalIgnoreCase));

            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                errorSample = TrimError(body);
        }
        catch (Exception ex)
        {
            statusCode = 0;
            errorSample = ex.GetType().Name;
        }

        if (record)
        {
            _metrics.Record(operation, ElapsedMs(start), statusCode, isReplay, errorSample: errorSample);
        }
    }

    private static HttpRequestMessage CreateRequest(
        HttpMethod method,
        string path,
        SeededDevice device,
        object? payload = null,
        string? idempotencyKey = null,
        bool offlineSync = false,
        int retryCount = 0)
    {
        var req = new HttpRequestMessage(method, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", device.AccessToken);
        req.Headers.Add("X-Branch-Id", device.BranchId.ToString());
        req.Headers.Add("X-Device-Id", device.DeviceId);
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
            req.Headers.Add("Idempotency-Key", idempotencyKey);
        if (offlineSync)
        {
            req.Headers.Add("X-Offline-Sync", "true");
            req.Headers.Add("X-Sync-Mode", "offline");
            if (!string.IsNullOrWhiteSpace(idempotencyKey))
                req.Headers.Add("X-Operation-Id", idempotencyKey);
            req.Headers.Add("X-Retry-Count", retryCount.ToString());
        }
        if (payload is not null)
            req.Content = JsonContent.Create(payload, options: JsonOptions);
        return req;
    }

    private static long ElapsedMs(long startTicks) =>
        Stopwatch.GetElapsedTime(startTicks).Ticks / TimeSpan.TicksPerMillisecond;

    private static string TrimError(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "(empty)";
        var oneLine = body.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return oneLine.Length > 140 ? oneLine[..140] : oneLine;
    }

    private static void UpdateMax(ref int target, int candidate)
    {
        int current;
        do
        {
            current = Volatile.Read(ref target);
            if (candidate <= current) return;
        } while (Interlocked.CompareExchange(ref target, candidate, current) != current);
    }
}
