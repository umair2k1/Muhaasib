using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.LoadTest;
using Npgsql;
using Testcontainers.PostgreSql;

var options = LoadTestOptions.Parse(args);
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

var startedAt = TimeProvider.System.GetUtcNow();
var repoRoot = FindRepoRoot();
var gitCommit = GetGitCommit(repoRoot);

PostgreSqlContainer? pgContainer = null;
Process? apiProcess = null;

try
{
    string ownerCs;
    string appCs;
    string baseUrl;
    long apiStartupMs = 0;
    string envSummary;

    if (!string.IsNullOrWhiteSpace(options.BaseUrl))
    {
        if (string.IsNullOrWhiteSpace(options.OwnerConnectionString))
            throw new ArgumentException("--owner-cs is required when using --base-url (to seed target-scale data).");

        ownerCs = options.OwnerConnectionString;
        appCs = options.AppConnectionString ?? ownerCs;
        baseUrl = options.BaseUrl;
        envSummary = $"External API ({baseUrl})";
    }
    else
    {
        Console.WriteLine("Starting ephemeral PostgreSQL 16 Testcontainer...");
        pgContainer = new PostgreSqlBuilder()
            .WithImage("postgres:16-alpine")
            .WithDatabase("storeos_loadtest")
            .WithUsername("storeos_owner")
            .WithPassword("storeos_owner_loadtest_pw")
            .Build();
        await pgContainer.StartAsync(cts.Token);

        ownerCs = pgContainer.GetConnectionString();
        const string appPassword = "storeos_app_loadtest_pw";

        await using (var conn = new NpgsqlConnection(ownerCs))
        {
            await conn.OpenAsync(cts.Token);
            await ExecAsync(conn, $"CREATE ROLE storeos_app LOGIN PASSWORD '{appPassword}' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE", cts.Token);
            await ExecAsync(conn, "GRANT CONNECT, CREATE ON DATABASE storeos_loadtest TO storeos_app", cts.Token);
            await ExecAsync(conn, "GRANT USAGE ON SCHEMA public TO storeos_app", cts.Token);
            await ExecAsync(conn, "CREATE SCHEMA IF NOT EXISTS hangfire; GRANT ALL ON SCHEMA hangfire TO storeos_app;", cts.Token);
            await ExecAsync(conn, "ALTER DEFAULT PRIVILEGES FOR ROLE storeos_owner IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO storeos_app", cts.Token);
            await ExecAsync(conn, "ALTER DEFAULT PRIVILEGES FOR ROLE storeos_owner IN SCHEMA public GRANT USAGE, SELECT ON SEQUENCES TO storeos_app", cts.Token);
        }

        Console.WriteLine("Applying EF Core migrations and deploy/db/post-migrate.sql...");
        var dbOpts = new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(ownerCs).Options;
        await using (var db = new MuhaasibDbContext(dbOpts, new NullAccessScope()))
            await db.Database.MigrateAsync(cts.Token);

        var postMigrateSql = await File.ReadAllTextAsync(Path.Combine(repoRoot, "deploy", "db", "post-migrate.sql"), cts.Token);
        await using (var conn = new NpgsqlConnection(ownerCs))
        {
            await conn.OpenAsync(cts.Token);
            await ExecAsync(conn, postMigrateSql, cts.Token);
        }

        appCs = new NpgsqlConnectionStringBuilder(ownerCs)
        {
            Username = "storeos_app",
            Password = appPassword,
            MaxPoolSize = 50
        }.ToString();

        var port = GetFreeLoopbackPort();
        baseUrl = $"http://127.0.0.1:{port}";

        Console.WriteLine($"Starting Muhaasib.Api Kestrel process on {baseUrl}...");
        var apiStartTicks = Stopwatch.GetTimestamp();
        apiProcess = StartApiProcess(repoRoot, baseUrl, appCs, options);
        await WaitForApiHealthyAsync(baseUrl, apiProcess, cts.Token);
        apiStartupMs = Stopwatch.GetElapsedTime(apiStartTicks).Ticks / TimeSpan.TicksPerMillisecond;
        envSummary = $"Local ephemeral postgres:16-alpine (storeos_app, RLS enforced) + Muhaasib.Api Kestrel ({Environment.ProcessorCount} CPU cores)";
    }

    Console.WriteLine($"Seeding §22.1 target scale: {options.ShopCount} shops + 1 godown, {options.DeviceCount} devices, {options.SkuCount:N0} SKUs, {options.CustomerCount} customers...");
    var seedStartTicks = Stopwatch.GetTimestamp();
    var env = await TargetScaleSeeder.SeedAsync(ownerCs, options, cts.Token);
    var seedDurationMs = Stopwatch.GetElapsedTime(seedStartTicks).Ticks / TimeSpan.TicksPerMillisecond;
    Console.WriteLine($"Seeded tenant {env.TenantId} ({env.Subdomain}) in {seedDurationMs:N0} ms.");

    var runner = new LoadTestRunner(baseUrl, env, options);
    var (ops, drain, findings) = await runner.RunAsync(cts.Token);
    bool overallPassed = findings.Count == 0 && ops.All(o => o.Passed) && drain.Passed;

    var report = new LoadTestReport(
        StartedAtUtc: startedAt,
        GitCommit: gitCommit,
        EnvironmentSummary: envSummary,
        Options: options,
        SeedDurationMs: seedDurationMs,
        ApiStartupMs: apiStartupMs,
        Operations: ops,
        Drain: drain,
        Findings: findings,
        OverallPassed: overallPassed);

    var markdown = ReportFormatter.ToMarkdown(report);
    Console.WriteLine();
    Console.WriteLine(markdown);

    if (!string.IsNullOrWhiteSpace(options.ReportMarkdownPath))
    {
        var fullPath = Path.GetFullPath(options.ReportMarkdownPath, repoRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllTextAsync(fullPath, markdown, cts.Token);
        Console.WriteLine($"Wrote Markdown report: {fullPath}");
    }

    if (!string.IsNullOrWhiteSpace(options.ReportJsonPath))
    {
        var fullPath = Path.GetFullPath(options.ReportJsonPath, repoRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllTextAsync(fullPath, ReportFormatter.ToJson(report), cts.Token);
        Console.WriteLine($"Wrote JSON report: {fullPath}");
    }

    return overallPassed ? 0 : 1;
}
finally
{
    if (apiProcess is not null)
    {
        try
        {
            if (!apiProcess.HasExited)
            {
                apiProcess.Kill(entireProcessTree: true);
                apiProcess.WaitForExit(5000);
            }
        }
        catch { /* best-effort teardown */ }
        apiProcess.Dispose();
    }

    if (pgContainer is not null)
    {
        await pgContainer.DisposeAsync();
    }
}

static Process StartApiProcess(string repoRoot, string baseUrl, string appConnectionString, LoadTestOptions options)
{
    var apiProject = Path.Combine(repoRoot, "backend", "src", "Muhaasib.Api", "Muhaasib.Api.csproj");
    var apiDll = Path.Combine(repoRoot, "backend", "src", "Muhaasib.Api", "bin", "Release", "net10.0", "Muhaasib.Api.dll");
    var apiWorkDir = Path.Combine(repoRoot, "backend", "src", "Muhaasib.Api");

    var psi = File.Exists(apiDll)
        ? new ProcessStartInfo("dotnet", $"\"{apiDll}\"")
        : new ProcessStartInfo("dotnet", $"run --project \"{apiProject}\" -c Release --no-launch-profile");

    psi.WorkingDirectory = apiWorkDir;
    psi.RedirectStandardOutput = true;
    psi.RedirectStandardError = true;
    psi.UseShellExecute = false;

    psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
    psi.Environment["ASPNETCORE_URLS"] = baseUrl;
    psi.Environment["ConnectionStrings__Default"] = appConnectionString;
    psi.Environment["ConnectionStrings__Reporting"] = appConnectionString;
    psi.Environment["Jwt__SigningKey"] = options.JwtSigningKey;
    psi.Environment["Jwt__Issuer"] = options.JwtIssuer;
    psi.Environment["Jwt__Audience"] = options.JwtAudience;
    psi.Environment["ObjectStorage__TimeoutSeconds"] = "1";
    psi.Environment["ObjectStorage__MaxErrorRetry"] = "0";
    psi.Environment["Logging__LogLevel__Default"] = "Warning";

    var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Muhaasib.Api process.");
    proc.OutputDataReceived += (_, e) =>
    {
        if (!string.IsNullOrEmpty(e.Data) &&
            (e.Data.Contains("\"severity\":\"Error\"", StringComparison.OrdinalIgnoreCase)
             || e.Data.Contains("\"severity\":\"Fatal\"", StringComparison.OrdinalIgnoreCase)))
            Console.WriteLine($"[API] {e.Data}");
    };
    proc.ErrorDataReceived += (_, e) =>
    {
        if (!string.IsNullOrEmpty(e.Data))
            Console.Error.WriteLine($"[API ERR] {e.Data}");
    };
    proc.BeginOutputReadLine();
    proc.BeginErrorReadLine();
    return proc;
}

static async Task WaitForApiHealthyAsync(string baseUrl, Process apiProcess, CancellationToken ct)
{
    using var client = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(2) };
    var deadline = Stopwatch.GetTimestamp() + (Stopwatch.Frequency * 45);
    while (Stopwatch.GetTimestamp() < deadline)
    {
        if (apiProcess.HasExited)
            throw new InvalidOperationException($"Muhaasib.Api exited prematurely with code {apiProcess.ExitCode}.");
        try
        {
            using var resp = await client.GetAsync("/health/ready", ct);
            if (resp.IsSuccessStatusCode)
                return;
        }
        catch { /* retry until healthy */ }

        await Task.Delay(250, ct);
    }

    throw new TimeoutException($"Muhaasib.Api did not become healthy at {baseUrl}/health/ready within 45s.");
}

static int GetFreeLoopbackPort()
{
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    return port;
}

static async Task ExecAsync(NpgsqlConnection conn, string sql, CancellationToken ct)
{
    await using var cmd = new NpgsqlCommand(sql, conn);
    await cmd.ExecuteNonQueryAsync(ct);
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Muhaasib.sln")))
        dir = dir.Parent;
    if (dir is null)
        throw new InvalidOperationException("Could not locate repository root containing Muhaasib.sln.");
    return dir.FullName;
}

static string GetGitCommit(string repoRoot)
{
    try
    {
        var psi = new ProcessStartInfo("git", "rev-parse --short HEAD")
        {
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        using var proc = Process.Start(psi);
        if (proc is null) return "unknown";
        var output = proc.StandardOutput.ReadToEnd().Trim();
        proc.WaitForExit(3000);
        return string.IsNullOrWhiteSpace(output) ? "unknown" : output;
    }
    catch
    {
        return "unknown";
    }
}
