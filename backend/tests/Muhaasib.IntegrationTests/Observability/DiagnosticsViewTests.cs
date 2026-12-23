using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform.Diagnostics;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.IntegrationTests.Observability;

[Collection("postgres")]
public class DiagnosticsViewTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantAId = Guid.NewGuid();
    private readonly Guid _tenantBId = Guid.NewGuid();
    private readonly Guid _branchAId = Guid.NewGuid();
    private readonly Guid _ownerAId = Guid.NewGuid();
    private readonly Guid _workerAId = Guid.NewGuid();
    private readonly Guid _ownerRoleAId = Guid.NewGuid();
    private readonly Guid _workerRoleAId = Guid.NewGuid();
    private Guid _productAId;

    private const string DeviceOwner = "web-diag-owner";
    private const string DeviceWorker = "android-diag-worker";

    private static readonly string[] WorkerPermissions =
    [
        "pos:checkout",
        "sales:view",
        "inventory:manage",
        "settings:manage"
    ];

    public DiagnosticsViewTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
        });
        _client = _factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        var passwordHash = _hasher.Hash("DiagPass@123");
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenantA = Tenant.Create("Diag Tenant A", subdomain: "diag-a-" + _tenantAId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenantA, _tenantAId);
        var tenantB = Tenant.Create("Diag Tenant B", subdomain: "diag-b-" + _tenantBId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenantB, _tenantBId);
        tenantB.Deactivate();
        db.Tenants.AddRange(tenantA, tenantB);

        var branchA = Branch.Create(_tenantAId, "D1", "Diag Shop 1");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchA, _branchAId);
        db.Branches.Add(branchA);

        var ownerRole = Role.Create(_tenantAId, "Owner", isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRole, _ownerRoleAId);
        var workerRole = Role.Create(_tenantAId, "Worker", isOwner: false);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(workerRole, _workerRoleAId);
        db.Roles.AddRange(ownerRole, workerRole);

        foreach (var perm in WorkerPermissions)
        {
            db.RolePermissions.Add(RolePermission.Create(_workerRoleAId, perm));
        }

        var ownerUser = User.Create(_tenantAId, "diag-owner@muhaasib.test", passwordHash, "Diag Owner");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(ownerUser, _ownerAId);
        var workerUser = User.Create(_tenantAId, "diag-worker@muhaasib.test", passwordHash, "Diag Worker");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(workerUser, _workerAId);
        db.Users.AddRange(ownerUser, workerUser);

        db.UserBranches.Add(UserBranch.Create(_ownerAId, _branchAId, isDefault: true));
        db.UserBranches.Add(UserBranch.Create(_workerAId, _branchAId, isDefault: true));

        db.Devices.Add(Device.CreateApprovedBootstrap(
            _tenantAId, DeviceOwner, "Owner Browser", DevicePlatform.Web, _ownerAId, DateTimeOffset.UtcNow));
        db.Devices.Add(Device.CreateApprovedBootstrap(
            _tenantAId, DeviceWorker, "Worker Handset", DevicePlatform.Android, _workerAId, DateTimeOffset.UtcNow));

        var product = Product.Create(_tenantAId, "Diag Test Mixer", "Appliances", 2200m, 1500m, 18m, "85094010");
        _productAId = product.Id;
        db.Products.Add(product);
        var inv = BranchInventory.Create(_tenantAId, _branchAId, _productAId);
        inv.IncreaseStock(10, 1500m);
        db.BranchInventories.Add(inv);

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@ownerId, @ownerRole, NULL), (@workerId, @workerRole, @branchId);", conn))
        {
            cmd.Parameters.AddWithValue("ownerId", _ownerAId);
            cmd.Parameters.AddWithValue("ownerRole", _ownerRoleAId);
            cmd.Parameters.AddWithValue("workerId", _workerAId);
            cmd.Parameters.AddWithValue("workerRole", _workerRoleAId);
            cmd.Parameters.AddWithValue("branchId", _branchAId);
            await cmd.ExecuteNonQueryAsync();
        }

        await _fixture.ApplyPostMigrateAsync();
    }

    public async Task DisposeAsync()
    {
        try
        {
            await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                "SELECT public.delete_tenant_data_for_restore(@tA); " +
                "SELECT public.delete_tenant_data_for_restore(@tB); " +
                "DELETE FROM diagnostic_log_entries WHERE tenant_id IN (@tA, @tB); " +
                "DELETE FROM audit_log WHERE tenant_id IN (@tA, @tB); " +
                "DELETE FROM idempotency_keys WHERE tenant_id IN (@tA, @tB); " +
                "DELETE FROM tenants WHERE id IN (@tA, @tB);", conn);
            cmd.Parameters.AddWithValue("tA", _tenantAId);
            cmd.Parameters.AddWithValue("tB", _tenantBId);
            await cmd.ExecuteNonQueryAsync();
        }
        finally
        {
            _client.Dispose();
            _factory.Dispose();
        }
    }

    private string IssueToken(Guid userId, bool isOwner, IEnumerable<string> permissions, string deviceId, int tokenVersion = 1)
    {
        var jwt = _factory.Services.GetRequiredService<IJwtTokenService>();
        return jwt.IssueAccessToken(
            userId: userId,
            tenantId: _tenantAId,
            branchIds: [_branchAId],
            allBranches: isOwner,
            permissions: permissions,
            tokenVersion: tokenVersion,
            isOwner: isOwner,
            deviceId: deviceId).token;
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string uri, string token, string deviceId, object? body = null, string? correlationId = null)
    {
        var req = new HttpRequestMessage(method, uri);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Device-Id", deviceId);
        req.Headers.Add("X-Branch-Id", _branchAId.ToString());
        if (!string.IsNullOrWhiteSpace(correlationId))
            req.Headers.Add("X-Correlation-ID", correlationId);
        if (body is not null)
            req.Content = JsonContent.Create(body);
        return req;
    }

    [Fact]
    public async Task Owner_CanSearchServerAndClientLogs_ByAllFilters_AndPiiAndSecretsAreRedacted()
    {
        var ownerToken = IssueToken(_ownerAId, isOwner: true, WorkerPermissions, DeviceOwner);
        var workerToken = IssueToken(_workerAId, isOwner: false, WorkerPermissions, DeviceWorker);

        var serverCorrId = Guid.NewGuid().ToString("D");
        var serverOpId = $"op-srv-{Guid.NewGuid():N}";
        var clientCorrId = $"corr-cli-{Guid.NewGuid():N}";
        var clientOpId = $"op-cli-{Guid.NewGuid():N}";
        var clientOccurredAt = DateTimeOffset.UtcNow.AddMinutes(-5);

        // 1. Trigger a real server 404 error with explicit correlation/operation/device attribution
        using (var errReq = CreateRequest(
            HttpMethod.Post,
            $"/api/inventory/transfers/{Guid.NewGuid()}/receive",
            workerToken,
            DeviceWorker,
            correlationId: serverCorrId))
        {
            errReq.Headers.Add("X-Operation-Id", serverOpId);
            errReq.Headers.Add("X-App-Version", "3.0.1-android");
            errReq.Headers.Add("X-Sync-State", "PENDING_SYNC");
            errReq.Headers.Add("X-Retry-Count", "3");

            var errResp = await _client.SendAsync(errReq);
            errResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        // 2. Upload a client diagnostic report containing secrets and customer PII
        var uploadCmd = new UploadClientDiagnosticsCommand(new[]
        {
            new ClientDiagnosticReportItem(
                Severity: "Error",
                Category: "sync_conflict",
                Module: "Sync",
                Message: "Bill sync failed for customer rajesh@example.com phone 9876543210 password=HiddenClientPassword!9",
                OccurredAt: clientOccurredAt,
                Action: "UploadOutbox",
                AppVersion: "3.0.1-android",
                ErrorCode: "offline_sync_failed",
                StackTrace: "at SyncWorker.push() Aadhaar 1234 5678 9012 PAN ABCDE1234F GSTIN 27ABCDE1234F1Z5 UPI rajesh@okaxis",
                OperationId: clientOpId,
                CorrelationId: clientCorrId,
                SyncState: "NEEDS_ATTENTION",
                RetryCount: 2,
                MetadataJson: """{"customerName":"Rajesh Kumar","phone":"9876543210","api_key":"top-secret-key","shopLabel":"Main Shop"}""")
        });

        using (var uploadReq = CreateRequest(
            HttpMethod.Post,
            "/api/diagnostics/client-errors",
            workerToken,
            DeviceWorker,
            body: uploadCmd))
        {
            var uploadResp = await _client.SendAsync(uploadReq);
            uploadResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // 3. Insert a legacy raw client_diagnostic_reports row bypassing redaction to prove read/export redaction protects historical rows too
        var legacyCorrId = $"corr-leg-{Guid.NewGuid():N}";
        await using (var ownerConn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await ownerConn.OpenAsync();
            await using var insertCmd = new NpgsqlCommand(
                """
                INSERT INTO public.client_diagnostic_reports
                    (id, tenant_id, branch_id, user_id, device_id, correlation_id, operation_id,
                     severity, category, module, message, stack_trace, metadata, occurred_at, uploaded_at)
                VALUES
                    (@id, @tenant_id, @branch_id, @user_id, @device_id, @corr_id, @op_id,
                     'Warning', 'legacy', 'Sales', 'Legacy phone 9988776655 email legacy@example.com secret=LegacySecret!1',
                     'token=LegacyTokVal', '{"customerName":"Suresh Patel","email":"legacy@example.com","pan":"ABCDE9999K"}'::jsonb,
                     @occ, @occ);
                """, ownerConn);
            insertCmd.Parameters.AddWithValue("id", Guid.NewGuid());
            insertCmd.Parameters.AddWithValue("tenant_id", _tenantAId);
            insertCmd.Parameters.AddWithValue("branch_id", _branchAId);
            insertCmd.Parameters.AddWithValue("user_id", _workerAId);
            insertCmd.Parameters.AddWithValue("device_id", DeviceWorker);
            insertCmd.Parameters.AddWithValue("corr_id", legacyCorrId);
            insertCmd.Parameters.AddWithValue("op_id", $"op-leg-{Guid.NewGuid():N}");
            insertCmd.Parameters.AddWithValue("occ", DateTimeOffset.UtcNow.AddMinutes(-2));
            await insertCmd.ExecuteNonQueryAsync();
        }

        // Search by server correlation ID
        var srvPage = await GetLogsAsync(ownerToken, $"?correlationId={Uri.EscapeDataString(serverCorrId)}");
        srvPage.Items.Should().NotBeEmpty();
        srvPage.Items.Should().OnlyContain(i => i.Source == "server" && i.CorrelationId == serverCorrId);
        srvPage.Items.Should().Contain(i =>
            i.Module == "Transfers"
            && i.OperationId == serverOpId
            && i.DeviceId == DeviceWorker
            && i.UserId == _workerAId
            && i.UserDisplayName == "Diag Worker"
            && i.StatusCode == 404
            && i.ErrorCode == "transfer_not_found");

        // Search by client correlation ID + verify full secret/PII redaction
        var cliPage = await GetLogsAsync(ownerToken, $"?correlationId={Uri.EscapeDataString(clientCorrId)}");
        cliPage.Items.Should().ContainSingle();
        var cliEntry = cliPage.Items[0];
        cliEntry.Source.Should().Be("client");
        cliEntry.OperationId.Should().Be(clientOpId);
        cliEntry.Module.Should().Be("Sync");
        cliEntry.Severity.Should().Be("Error");
        cliEntry.UserDisplayName.Should().Be("Diag Worker");
        var cliJson = JsonSerializer.Serialize(cliEntry);
        cliJson.Should().NotContain("rajesh@example.com");
        cliJson.Should().NotContain("9876543210");
        cliJson.Should().NotContain("HiddenClientPassword!9");
        cliJson.Should().NotContain("1234 5678 9012");
        cliJson.Should().NotContain("ABCDE1234F");
        cliJson.Should().NotContain("27ABCDE1234F1Z5");
        cliJson.Should().NotContain("rajesh@okaxis");
        cliJson.Should().NotContain("Rajesh Kumar");
        cliJson.Should().NotContain("top-secret-key");
        cliJson.Should().Contain("Main Shop");

        // Search by legacy row correlation ID -> read-time redaction masks historical PII & secrets
        var legPage = await GetLogsAsync(ownerToken, $"?correlationId={Uri.EscapeDataString(legacyCorrId)}");
        legPage.Items.Should().ContainSingle();
        var legJson = JsonSerializer.Serialize(legPage.Items[0]);
        legJson.Should().NotContain("9988776655");
        legJson.Should().NotContain("legacy@example.com");
        legJson.Should().NotContain("LegacySecret!1");
        legJson.Should().NotContain("LegacyTokVal");
        legJson.Should().NotContain("Suresh Patel");
        legJson.Should().NotContain("ABCDE9999K");

        // Search by operationId, deviceId, userId, module, severity, source, search text, time range
        var byOp = await GetLogsAsync(ownerToken, $"?operationId={Uri.EscapeDataString(clientOpId)}");
        byOp.Items.Should().ContainSingle(i => i.CorrelationId == clientCorrId);

        var byDevice = await GetLogsAsync(ownerToken, $"?deviceId={Uri.EscapeDataString(DeviceWorker)}&source=client");
        byDevice.Items.Should().HaveCountGreaterThanOrEqualTo(2);
        byDevice.Items.Should().OnlyContain(i => i.Source == "client" && i.DeviceId == DeviceWorker);

        var byModule = await GetLogsAsync(ownerToken, "?module=Sync&severity=Error");
        byModule.Items.Should().Contain(i => i.CorrelationId == clientCorrId);

        var byUser = await GetLogsAsync(ownerToken, $"?userId={_workerAId}&source=server");
        byUser.Items.Should().Contain(i => i.CorrelationId == serverCorrId);

        var byText = await GetLogsAsync(ownerToken, "?search=offline_sync_failed");
        byText.Items.Should().ContainSingle(i => i.CorrelationId == clientCorrId);

        var from = Uri.EscapeDataString(clientOccurredAt.AddMinutes(-1).ToString("O"));
        var to = Uri.EscapeDataString(clientOccurredAt.AddMinutes(1).ToString("O"));
        var byRange = await GetLogsAsync(ownerToken, $"?from={from}&to={to}&source=client");
        byRange.Items.Should().ContainSingle(i => i.CorrelationId == clientCorrId);
    }

    [Fact]
    public async Task ExportBundle_ReturnsDownloadableRedactedJsonWithMetadata()
    {
        var ownerToken = IssueToken(_ownerAId, isOwner: true, WorkerPermissions, DeviceOwner);
        var workerToken = IssueToken(_workerAId, isOwner: false, WorkerPermissions, DeviceWorker);
        var corrId = $"corr-exp-{Guid.NewGuid():N}";

        var uploadCmd = new UploadClientDiagnosticsCommand(new[]
        {
            new ClientDiagnosticReportItem(
                Severity: "Critical",
                Category: "crash",
                Module: "Billing",
                Message: "Crash contact customer@example.com +91 98765 43210 secret=BundleSecret!",
                OccurredAt: DateTimeOffset.UtcNow,
                CorrelationId: corrId,
                MetadataJson: """{"mobile":"9876543210","jwt":"secret-jwt-value"}""")
        });

        using var uploadReq = CreateRequest(HttpMethod.Post, "/api/diagnostics/client-errors", workerToken, DeviceWorker, uploadCmd);
        (await _client.SendAsync(uploadReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var exportReq = CreateRequest(
            HttpMethod.Get,
            $"/api/diagnostics/export?correlationId={Uri.EscapeDataString(corrId)}&limit=100",
            ownerToken,
            DeviceOwner);
        var resp = await _client.SendAsync(exportReq);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        resp.Content.Headers.ContentType?.MediaType.Should().Be("application/json");
        resp.Content.Headers.ContentDisposition?.DispositionType.Should().Be("attachment");
        resp.Content.Headers.ContentDisposition?.FileName.Should().StartWith("muhaasib-diagnostics-");
        resp.Headers.GetValues("X-Content-Type-Options").Should().Contain("nosniff");

        var rawJson = await resp.Content.ReadAsStringAsync();
        rawJson.Should().NotContain("customer@example.com");
        rawJson.Should().NotContain("98765 43210");
        rawJson.Should().NotContain("9876543210");
        rawJson.Should().NotContain("BundleSecret!");
        rawJson.Should().NotContain("secret-jwt-value");

        using var doc = JsonDocument.Parse(rawJson);
        doc.RootElement.GetProperty("redacted").GetBoolean().Should().BeTrue();
        doc.RootElement.GetProperty("truncated").GetBoolean().Should().BeFalse();
        doc.RootElement.GetProperty("entryCount").GetInt32().Should().Be(1);
        doc.RootElement.GetProperty("totalMatchingCount").GetInt32().Should().Be(1);
        doc.RootElement.GetProperty("tenantId").GetGuid().Should().Be(_tenantAId);
        doc.RootElement.GetProperty("exportedByUserId").GetGuid().Should().Be(_ownerAId);
        doc.RootElement.GetProperty("entries")[0].GetProperty("correlationId").GetString().Should().Be(corrId);
    }

    [Fact]
    public async Task Worker_AndDemotedOwner_AndAnonymous_AreDeniedAccess()
    {
        // Unauthenticated
        (await _client.GetAsync("/api/diagnostics/logs")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _client.GetAsync("/api/diagnostics/export")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Worker role (even with broad permissions)
        var workerToken = IssueToken(_workerAId, isOwner: false, WorkerPermissions, DeviceWorker);
        using (var logsReq = CreateRequest(HttpMethod.Get, "/api/diagnostics/logs", workerToken, DeviceWorker))
        {
            var resp = await _client.SendAsync(logsReq);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        using (var expReq = CreateRequest(HttpMethod.Get, "/api/diagnostics/export", workerToken, DeviceWorker))
        {
            var resp = await _client.SendAsync(expReq);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // Stale owner JWT after live DB demotion (LiveDbPermissionBehavior uncached check)
        var staleOwnerToken = IssueToken(_workerAId, isOwner: true, WorkerPermissions, DeviceWorker);
        using (var logsReq = CreateRequest(HttpMethod.Get, "/api/diagnostics/logs", staleOwnerToken, DeviceWorker))
        {
            var resp = await _client.SendAsync(logsReq);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Validation_RejectsInvalidQueryFilters()
    {
        var ownerToken = IssueToken(_ownerAId, isOwner: true, WorkerPermissions, DeviceOwner);

        using (var req = CreateRequest(HttpMethod.Get, "/api/diagnostics/logs?severity=NotALevel", ownerToken, DeviceOwner))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using (var req = CreateRequest(HttpMethod.Get, "/api/diagnostics/logs?source=invalid", ownerToken, DeviceOwner))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using (var req = CreateRequest(HttpMethod.Get, "/api/diagnostics/logs?pageSize=500", ownerToken, DeviceOwner))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using (var req = CreateRequest(
            HttpMethod.Get,
            "/api/diagnostics/logs?from=2026-12-25T00:00:00Z&to=2026-12-24T00:00:00Z",
            ownerToken,
            DeviceOwner))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using (var req = CreateRequest(HttpMethod.Get, "/api/diagnostics/export?limit=99999", ownerToken, DeviceOwner))
            (await _client.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DiagnosticLogEntries_EnforcesRlsAndAppendOnlyImmutability()
    {
        var entryId = Guid.NewGuid();
        await using (var ownerConn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await ownerConn.OpenAsync();
            await using var insertCmd = new NpgsqlCommand(
                """
                INSERT INTO public.diagnostic_log_entries (id, tenant_id, occurred_at, severity, correlation_id, module, message)
                VALUES (@id, @tenant_id, now(), 'Warning', 'corr-rls-test', 'Sales', 'RLS immutability test');
                """, ownerConn);
            insertCmd.Parameters.AddWithValue("id", entryId);
            insertCmd.Parameters.AddWithValue("tenant_id", _tenantAId);
            await insertCmd.ExecuteNonQueryAsync();
        }

        await using var appConn = new NpgsqlConnection(_fixture.AppConnectionString);
        await appConn.OpenAsync();

        // Tenant B cannot see Tenant A's logs
        await using (var txB = await appConn.BeginTransactionAsync())
        {
            await using (var setB = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true);", appConn, txB))
            {
                setB.Parameters.AddWithValue("t", _tenantBId.ToString());
                await setB.ExecuteScalarAsync();
            }
            await using var countB = new NpgsqlCommand("SELECT COUNT(*) FROM public.diagnostic_log_entries WHERE id = @id;", appConn, txB);
            countB.Parameters.AddWithValue("id", entryId);
            ((long)(await countB.ExecuteScalarAsync())!).Should().Be(0);
            await txB.CommitAsync();
        }

        // No tenant context sees 0 rows
        await using (var txNone = await appConn.BeginTransactionAsync())
        {
            await using var countNone = new NpgsqlCommand("SELECT COUNT(*) FROM public.diagnostic_log_entries WHERE id = @id;", appConn, txNone);
            countNone.Parameters.AddWithValue("id", entryId);
            ((long)(await countNone.ExecuteScalarAsync())!).Should().Be(0);
            await txNone.CommitAsync();
        }

        // UPDATE and DELETE must be denied for storeos_app
        await using (var txUpd = await appConn.BeginTransactionAsync())
        {
            await using (var setA = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true);", appConn, txUpd))
            {
                setA.Parameters.AddWithValue("t", _tenantAId.ToString());
                await setA.ExecuteScalarAsync();
            }
            var upd = async () =>
            {
                await using var cmd = new NpgsqlCommand("UPDATE public.diagnostic_log_entries SET message = 'tampered' WHERE id = @id;", appConn, txUpd);
                cmd.Parameters.AddWithValue("id", entryId);
                await cmd.ExecuteNonQueryAsync();
            };
            (await upd.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("42501");
            await txUpd.RollbackAsync();
        }

        await using (var txDel = await appConn.BeginTransactionAsync())
        {
            await using (var setA = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true);", appConn, txDel))
            {
                setA.Parameters.AddWithValue("t", _tenantAId.ToString());
                await setA.ExecuteScalarAsync();
            }
            var del = async () =>
            {
                await using var cmd = new NpgsqlCommand("DELETE FROM public.diagnostic_log_entries WHERE id = @id;", appConn, txDel);
                cmd.Parameters.AddWithValue("id", entryId);
                await cmd.ExecuteNonQueryAsync();
            };
            (await del.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("42501");
            await txDel.RollbackAsync();
        }
    }

    [Fact]
    public async Task SimulatedLogWriteFailure_DuringCheckoutWithPayment_DoesNotAbortTransaction()
    {
        var throwingQueue = new ThrowingDiagnosticLogQueue();
        using var faultyFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IDiagnosticLogQueue>(throwingQueue);
            });
        });

        using var client = faultyFactory.CreateClient();
        var ownerToken = IssueToken(_ownerAId, isOwner: true, WorkerPermissions, DeviceOwner);
        var checkoutCmd = new CheckoutCommand(
            new[] { new CheckoutCartLine(_productAId, 1, null, false, null) },
            null,
            "DiagFaultIsolation",
            0m,
            InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Cash, 2200m) },
            null);

        using var req = CreateRequest(HttpMethod.Post, "/api/pos/checkout", ownerToken, DeviceOwner, checkoutCmd);
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var resp = await client.SendAsync(req);

        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        throwingQueue.EnqueueCalls.Should().BeGreaterThan(0, "the throwing diagnostic log queue must have been invoked");

        var result = await resp.Content.ReadFromJsonAsync<CheckoutResult>();
        result.Should().NotBeNull();

        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(options, new NullAccessScope());
        var sale = await db.Sales.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Id == result!.SaleId);
        sale.Should().NotBeNull("simulated diagnostic log write failure must never abort or roll back a sale");
        var payment = await db.CustomerPayments.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.SaleId == result!.SaleId);
        payment.Should().NotBeNull("simulated diagnostic log write failure must never abort or roll back a payment");
    }

    private async Task<DiagnosticLogsPageDto> GetLogsAsync(string token, string queryString)
    {
        using var req = CreateRequest(HttpMethod.Get, "/api/diagnostics/logs" + queryString, token, DeviceOwner);
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await resp.Content.ReadFromJsonAsync<DiagnosticLogsPageDto>())!;
    }

    private sealed class ThrowingDiagnosticLogQueue : IDiagnosticLogQueue
    {
        private int _enqueueCalls;
        public int EnqueueCalls => Volatile.Read(ref _enqueueCalls);

        public void Enqueue(DiagnosticLogEntry entry)
        {
            Interlocked.Increment(ref _enqueueCalls);
            throw new InvalidOperationException("Simulated diagnostic log queue write failure.");
        }

        public Task FlushAsync(CancellationToken ct = default)
            => Task.FromException(new InvalidOperationException("Simulated diagnostic log flush failure."));
    }
}
