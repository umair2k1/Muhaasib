using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Devices;
using Muhaasib.Application.Identity;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Provisioning;
using Npgsql;

namespace Muhaasib.IntegrationTests.Devices;

[Collection("postgres")]
public class DeviceEnrollmentAndRevocationTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    private Guid _tenantId;
    private Guid _branchId;
    private Guid _ownerUserId;
    private Guid _workerUserId;
    private string _ownerPassword = default!;

    private const string OwnerEmail = "owner@devices-test.example";
    private const string WorkerEmail = "worker@devices-test.example";
    private const string WorkerPassword = "WorkerPassword123!";
    private const string OwnerDeviceId = "web-owner-primary";

    public DeviceEnrollmentAndRevocationTests(PostgresTestFixture fixture)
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
        var prov = new ProvisioningService(_fixture.OwnerConnectionString);
        var res = await prov.ProvisionAsync(new ProvisionRequest(
            Name: "Device Test Tenant " + Guid.NewGuid().ToString("N")[..6],
            Subdomain: "dev-" + Guid.NewGuid().ToString("N")[..8],
            OwnerEmail: OwnerEmail,
            OwnerName: "Primary Owner",
            BranchCode: "B01",
            BranchName: "Main Shop"));
        res.Success.Should().BeTrue();

        _tenantId = res.TenantId;
        _branchId = res.BranchId;
        _ownerUserId = res.OwnerUserId;
        _ownerPassword = res.OwnerPassword;

        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(opts, new NullAccessScope());
        var workerRoleId = await db.Roles.IgnoreQueryFilters()
            .Where(r => r.TenantId == _tenantId && r.Name == StandardRoles.Worker)
            .Select(r => r.Id)
            .FirstAsync();

        // Owner bootstraps first device on login.
        var (ownerToken, _, _) = await LoginSuccessAsync(OwnerEmail, _ownerPassword, OwnerDeviceId, "Owner Laptop", "Web");
        var createWorkerReq = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        createWorkerReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        createWorkerReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        createWorkerReq.Content = JsonContent.Create(new
        {
            email = WorkerEmail,
            displayName = "POS Worker",
            password = WorkerPassword,
            initialRoleId = workerRoleId,
            initialBranchId = _branchId
        });
        var createResp = await _client.SendAsync(createWorkerReq);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        _workerUserId = (await createResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    public async Task DisposeAsync()
    {
        if (_tenantId != Guid.Empty)
        {
            await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(@"
                DELETE FROM audit_log WHERE tenant_id = @t;
                DELETE FROM idempotency_keys WHERE tenant_id = @t;
                SELECT public.delete_tenant_data_for_restore(@t);
                DELETE FROM tenants WHERE id = @t;", conn);
            cmd.Parameters.AddWithValue("t", _tenantId);
            await cmd.ExecuteNonQueryAsync();
        }
        _client.Dispose();
        _factory.Dispose();
    }

    private async Task<HttpResponseMessage> PostLoginRawAsync(
        string email,
        string password,
        string? deviceId,
        string? deviceName = null,
        string? platform = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new
            {
                email,
                password,
                tenantId = _tenantId,
                deviceName,
                platform
            })
        };
        if (!string.IsNullOrEmpty(deviceId))
            req.Headers.Add("X-Device-Id", deviceId);
        return await _client.SendAsync(req);
    }

    private async Task<(string AccessToken, string RefreshCookie, JsonElement Body)> LoginSuccessAsync(
        string email,
        string password,
        string deviceId,
        string? deviceName = null,
        string? platform = null)
    {
        var resp = await PostLoginRawAsync(email, password, deviceId, deviceName, platform);
        var raw = await resp.Content.ReadAsStringAsync();
        resp.StatusCode.Should().Be(HttpStatusCode.OK, because: raw);

        var body = JsonDocument.Parse(raw).RootElement;
        var accessToken = body.GetProperty("accessToken").GetString()!;

        resp.Headers.TryGetValues("Set-Cookie", out var cookies).Should().BeTrue();
        var cookieHeader = cookies!.First(c => c.StartsWith("muhaasib_refresh_token="));
        var refreshCookie = cookieHeader.Split(';')[0]["muhaasib_refresh_token=".Length..];
        return (accessToken, refreshCookie, body);
    }

    [Fact]
    public async Task BootstrapAndPendingEnrollment_UnapprovedDeviceReceivesNoTokens_AndCannotCallApis()
    {
        // 1. Missing X-Device-Id is rejected cleanly
        var noDevResp = await PostLoginRawAsync(OwnerEmail, _ownerPassword, deviceId: null);
        noDevResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await noDevResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("device_id_required");

        // 2. Owner bootstrap device created in InitializeAsync is Approved & audited
        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(opts, new NullAccessScope()))
        {
            var bootstrap = await db.Devices.IgnoreQueryFilters()
                .FirstOrDefaultAsync(d => d.TenantId == _tenantId && d.DeviceId == OwnerDeviceId);
            bootstrap.Should().NotBeNull();
            bootstrap!.Status.Should().Be(DeviceStatus.Approved);
            bootstrap.ApprovedByUserId.Should().Be(_ownerUserId);

            var bootstrapAudit = await db.AuditLogEntries.IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.TenantId == _tenantId && a.Action == "device.enrolled.bootstrap" && a.EntityId == bootstrap.Id.ToString());
            bootstrapAudit.Should().NotBeNull();
        }

        // 3. New worker POS tablet gets 403 device_pending_approval and ZERO tokens or cookies
        const string posDeviceId = "android-pos-counter-2";
        var pendingResp = await PostLoginRawAsync(WorkerEmail, WorkerPassword, posDeviceId, "Counter 2 Tablet", "Android");
        pendingResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        pendingResp.Headers.TryGetValues("Set-Cookie", out var pendingCookies).Should().BeFalse();

        var pendingJson = await pendingResp.Content.ReadFromJsonAsync<JsonElement>();
        pendingJson.GetProperty("code").GetString().Should().Be("device_pending_approval");
        pendingJson.GetProperty("enrollmentStatus").GetString().Should().Be(DeviceStatus.Pending);
        pendingJson.TryGetProperty("accessToken", out _).Should().BeFalse();

        // 4. Even an Owner logging in from a SECOND new device must await approval from an approved device
        const string ownerSecondDevice = "web-owner-tablet";
        var secondOwnerResp = await PostLoginRawAsync(OwnerEmail, _ownerPassword, ownerSecondDevice, "Owner iPad", "Web");
        secondOwnerResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await secondOwnerResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("device_pending_approval");

        // 5. Explicit POST /api/devices/enroll updates friendly name while still Pending
        var enrollReq = new HttpRequestMessage(HttpMethod.Post, "/api/devices/enroll")
        {
            Content = JsonContent.Create(new
            {
                email = WorkerEmail,
                password = WorkerPassword,
                friendlyName = "Counter 2 Updated",
                platform = "Android",
                tenantId = _tenantId
            })
        };
        enrollReq.Headers.Add("X-Device-Id", posDeviceId);
        var enrollResp = await _client.SendAsync(enrollReq);
        enrollResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var enrolledDto = await enrollResp.Content.ReadFromJsonAsync<DeviceEnrollmentResult>();
        enrolledDto!.Status.Should().Be(DeviceStatus.Pending);
        enrolledDto.FriendlyName.Should().Be("Counter 2 Updated");
    }

    [Fact]
    public async Task OwnerApproval_AndImmediateRevocation_EnforcedAcrossJwtAndRefreshTokens()
    {
        // 1. Worker requests enrollment on a new POS device
        const string posDeviceId = "android-pos-revoke-test";
        var pendingResp = await PostLoginRawAsync(WorkerEmail, WorkerPassword, posDeviceId, "POS Terminal 9", "Android");
        pendingResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. Owner logs in on primary approved device
        var (ownerToken, _, _) = await LoginSuccessAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);

        // 3. Owner lists devices and finds the pending terminal
        var listReq = new HttpRequestMessage(HttpMethod.Get, "/api/devices?status=Pending");
        listReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        listReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        var listResp = await _client.SendAsync(listReq);
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var pendingDevices = await listResp.Content.ReadFromJsonAsync<List<DeviceDto>>();
        var posDevice = pendingDevices!.Single(d => d.DeviceId == posDeviceId);

        // 4. Offline approval attempt is rejected (req §4.4)
        var offlineApproveReq = new HttpRequestMessage(HttpMethod.Post, $"/api/devices/{posDevice.Id}/approve");
        offlineApproveReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        offlineApproveReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        offlineApproveReq.Headers.Add("X-Offline-Sync", "true");
        offlineApproveReq.Content = JsonContent.Create(new { friendlyName = "Offline Hack" });
        var offlineApproveResp = await _client.SendAsync(offlineApproveReq);
        offlineApproveResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await offlineApproveResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("offline_approval_not_allowed");

        // 5. Owner approves online from OwnerDeviceId
        var approveReq = new HttpRequestMessage(HttpMethod.Post, $"/api/devices/{posDevice.Id}/approve");
        approveReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        approveReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        approveReq.Content = JsonContent.Create(new { friendlyName = "Counter 9 Approved", expectedRowVersion = posDevice.RowVersion });
        var approveResp = await _client.SendAsync(approveReq);
        approveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var approvedDto = await approveResp.Content.ReadFromJsonAsync<DeviceDto>();
        approvedDto!.Status.Should().Be(DeviceStatus.Approved);
        approvedDto.ApprovedByUserId.Should().Be(_ownerUserId);
        approvedDto.FriendlyName.Should().Be("Counter 9 Approved");

        // 6. Worker logs in on approved device -> gets JWT with device_id claim and accesses business APIs
        var (workerToken, workerRefreshToken, _) = await LoginSuccessAsync(WorkerEmail, WorkerPassword, posDeviceId);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(workerToken);
        jwt.Claims.First(c => c.Type == "device_id").Value.Should().Be(posDeviceId);

        // Immediate refresh within the same second produces a distinct access token (jti) and rotated cookie
        var immediateRefreshReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        immediateRefreshReq.Headers.Add("Cookie", $"muhaasib_refresh_token={workerRefreshToken}");
        immediateRefreshReq.Headers.Add("X-Device-Id", posDeviceId);
        var immediateRefreshResp = await _client.SendAsync(immediateRefreshReq);
        immediateRefreshResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var immediateRefreshJson = await immediateRefreshResp.Content.ReadFromJsonAsync<JsonElement>();
        var refreshedWorkerToken = immediateRefreshJson.GetProperty("accessToken").GetString()!;
        refreshedWorkerToken.Should().NotBe(workerToken);
        workerToken = refreshedWorkerToken;
        immediateRefreshResp.Headers.TryGetValues("Set-Cookie", out var rotatedCookies).Should().BeTrue();
        workerRefreshToken = rotatedCookies!.First(c => c.StartsWith("muhaasib_refresh_token="))
            .Split(';')[0]["muhaasib_refresh_token=".Length..];

        // CORS preflight from 127.0.0.1:4200 is allowed for /api/devices
        var corsReq = new HttpRequestMessage(HttpMethod.Options, "/api/devices");
        corsReq.Headers.Add("Origin", "http://127.0.0.1:4200");
        corsReq.Headers.Add("Access-Control-Request-Method", "GET");
        corsReq.Headers.Add("Access-Control-Request-Headers", "authorization,x-device-id");
        var corsResp = await _client.SendAsync(corsReq);
        corsResp.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowedOrigins).Should().BeTrue();
        allowedOrigins.Should().Contain("http://127.0.0.1:4200");

        // Non-owner cannot list or manage devices
        var workerDevicesReq = new HttpRequestMessage(HttpMethod.Get, "/api/devices");
        workerDevicesReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        workerDevicesReq.Headers.Add("X-Device-Id", posDeviceId);
        (await _client.SendAsync(workerDevicesReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Worker calls business API (populates 30s DeviceStatusCacheCoordinator cache with Approved!)
        var branchesReq1 = new HttpRequestMessage(HttpMethod.Get, "/api/branches");
        branchesReq1.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        branchesReq1.Headers.Add("X-Device-Id", posDeviceId);
        (await _client.SendAsync(branchesReq1)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Presenting worker's JWT from a different X-Device-Id is rejected with 401 device_mismatch
        var mismatchReq = new HttpRequestMessage(HttpMethod.Get, "/api/branches");
        mismatchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        mismatchReq.Headers.Add("X-Device-Id", "spoofed-device-id");
        var mismatchResp = await _client.SendAsync(mismatchReq);
        mismatchResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await mismatchResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("device_mismatch");

        // 7. Owner cannot self-revoke current device
        var allReq = new HttpRequestMessage(HttpMethod.Get, "/api/devices");
        allReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        allReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        var allDevices = await (await _client.SendAsync(allReq)).Content.ReadFromJsonAsync<List<DeviceDto>>();
        var ownerDevice = allDevices!.Single(d => d.DeviceId == OwnerDeviceId);

        var selfRevokeReq = new HttpRequestMessage(HttpMethod.Post, $"/api/devices/{ownerDevice.Id}/revoke");
        selfRevokeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        selfRevokeReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        selfRevokeReq.Content = JsonContent.Create(new { reason = "Self revoke" });
        var selfRevokeResp = await _client.SendAsync(selfRevokeReq);
        selfRevokeResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await selfRevokeResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("cannot_revoke_current_device");

        // 8. Owner revokes posDevice from OwnerDeviceId
        var revokeReq = new HttpRequestMessage(HttpMethod.Post, $"/api/devices/{approvedDto.Id}/revoke");
        revokeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        revokeReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        revokeReq.Content = JsonContent.Create(new { reason = "Device lost at market", expectedRowVersion = approvedDto.RowVersion });
        var revokeResp = await _client.SendAsync(revokeReq);
        revokeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var revokedDto = await revokeResp.Content.ReadFromJsonAsync<DeviceDto>();
        revokedDto!.Status.Should().Be(DeviceStatus.Revoked);
        revokedDto.RevokedByUserId.Should().Be(_ownerUserId);
        revokedDto.RevocationReason.Should().Be("Device lost at market");

        // 9. IMMEDIATELY (within 30s cache window!), posDevice's existing JWT is rejected with 401 device_revoked
        // on both business APIs and GET /api/auth/me
        var branchesReqAfterRevoke = new HttpRequestMessage(HttpMethod.Get, "/api/branches");
        branchesReqAfterRevoke.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        branchesReqAfterRevoke.Headers.Add("X-Device-Id", posDeviceId);
        var afterRevokeResp = await _client.SendAsync(branchesReqAfterRevoke);
        afterRevokeResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await afterRevokeResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("device_revoked");

        var meAfterRevokeReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        meAfterRevokeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        meAfterRevokeReq.Headers.Add("X-Device-Id", posDeviceId);
        var meAfterRevokeResp = await _client.SendAsync(meAfterRevokeReq);
        meAfterRevokeResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await meAfterRevokeResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("device_revoked");

        // 10. posDevice's refresh token is also revoked and rejected with device_revoked
        // WITHOUT tripping token-reuse detection or bumping the worker's TokenVersion.
        var refreshReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        refreshReq.Headers.Add("Cookie", $"muhaasib_refresh_token={workerRefreshToken}");
        refreshReq.Headers.Add("X-Device-Id", posDeviceId);
        var refreshAfterRevokeResp = await _client.SendAsync(refreshReq);
        refreshAfterRevokeResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await refreshAfterRevokeResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("device_revoked");

        await using (var tvDb = new MuhaasibDbContext(
            new DbContextOptionsBuilder<MuhaasibDbContext>().UseNpgsql(_fixture.OwnerConnectionString).Options,
            new NullAccessScope()))
        {
            var workerTv = await tvDb.Users.IgnoreQueryFilters()
                .Where(u => u.Id == _workerUserId)
                .Select(u => u.TokenVersion)
                .FirstAsync();
            workerTv.Should().Be(1, "device revocation refresh must not trigger token-reuse TokenVersion bump");
        }

        // 11. posDevice cannot log back in
        var reloginResp = await PostLoginRawAsync(WorkerEmail, WorkerPassword, posDeviceId);
        reloginResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reloginResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("device_revoked");

        // 12. Owner's own approved device continues working uninterrupted
        var ownerCheckReq = new HttpRequestMessage(HttpMethod.Get, "/api/branches");
        ownerCheckReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        ownerCheckReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        (await _client.SendAsync(ownerCheckReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        // 13. Audit trail records request, approval, and revocation with actors & timestamps
        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(opts, new NullAccessScope());
        var audits = await db.AuditLogEntries.IgnoreQueryFilters()
            .Where(a => a.TenantId == _tenantId && a.EntityType == "Device" && a.EntityId == approvedDto.Id.ToString())
            .Select(a => a.Action)
            .ToListAsync();
        audits.Should().Contain(new[] { "device.enrollment.requested", "device.approved", "device.revoked" });
    }

    [Fact]
    public async Task RejectThenReEnroll_AndBackupExportImportRoundtrip_AndRlsIsolation()
    {
        const string tabletId = "android-pos-reject-retry";
        (await PostLoginRawAsync(WorkerEmail, WorkerPassword, tabletId, "Mystery Tablet", "Android"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var (ownerToken, _, _) = await LoginSuccessAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);

        var listReq = new HttpRequestMessage(HttpMethod.Get, "/api/devices?status=Pending");
        listReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        listReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        var pending = (await (await _client.SendAsync(listReq)).Content.ReadFromJsonAsync<List<DeviceDto>>())!
            .Single(d => d.DeviceId == tabletId);

        // Reject
        var rejectReq = new HttpRequestMessage(HttpMethod.Post, $"/api/devices/{pending.Id}/reject");
        rejectReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        rejectReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        rejectReq.Content = JsonContent.Create(new { reason = "Unverified staff device", expectedRowVersion = pending.RowVersion });
        var rejectResp = await _client.SendAsync(rejectReq);
        rejectResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rejected = await rejectResp.Content.ReadFromJsonAsync<DeviceDto>();
        rejected!.Status.Should().Be(DeviceStatus.Rejected);

        // Login returns 403 device_rejected
        var deniedResp = await PostLoginRawAsync(WorkerEmail, WorkerPassword, tabletId);
        deniedResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await deniedResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("device_rejected");

        // Re-enroll via POST /api/devices/enroll re-opens as Pending
        var reEnrollReq = new HttpRequestMessage(HttpMethod.Post, "/api/devices/enroll")
        {
            Content = JsonContent.Create(new
            {
                email = WorkerEmail,
                password = WorkerPassword,
                friendlyName = "Verified Counter Tablet",
                platform = "Android",
                tenantId = _tenantId
            })
        };
        reEnrollReq.Headers.Add("X-Device-Id", tabletId);
        var reEnrollResp = await _client.SendAsync(reEnrollReq);
        reEnrollResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var reEnrolled = await reEnrollResp.Content.ReadFromJsonAsync<DeviceEnrollmentResult>();
        reEnrolled!.Status.Should().Be(DeviceStatus.Pending);

        // RLS isolation: storeos_app scoped to a different tenant sees 0 devices for _tenantId
        await using (var appConn = new NpgsqlConnection(_fixture.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await using (var setCmd = new NpgsqlCommand("SELECT set_config('app.tenant_id', @otherTenant, true);", appConn, tx))
            {
                setCmd.Parameters.AddWithValue("otherTenant", Guid.NewGuid().ToString());
                await setCmd.ExecuteScalarAsync();
            }
            await using (var countCmd = new NpgsqlCommand("SELECT COUNT(*) FROM devices;", appConn, tx))
            {
                var visible = (long)(await countCmd.ExecuteScalarAsync())!;
                visible.Should().Be(0);
            }
            await tx.CommitAsync();
        }

        // Backup export -> import roundtrip preserves Devices cleanly
        var exportReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/export");
        exportReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        exportReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        var exportResp = await _client.SendAsync(exportReq);
        exportResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var backup = await exportResp.Content.ReadFromJsonAsync<TenantBackupDto>();
        backup.Should().NotBeNull();
        backup!.Devices.Should().NotBeNull();
        backup.Devices!.Length.Should().BeGreaterThanOrEqualTo(2);

        var importReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(backup)
        };
        importReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        importReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        importReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        var importResp = await _client.SendAsync(importReq);
        var importRaw = await importResp.Content.ReadAsStringAsync();
        importResp.StatusCode.Should().Be(HttpStatusCode.OK, because: importRaw);
        var importResult = JsonSerializer.Deserialize<ImportResultDto>(importRaw, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        importResult!.Success.Should().BeTrue(because: importResult.ErrorMessage);
        importResult.RecordCounts["devices"].Should().Be(backup.Devices.Length);
    }

    [Fact]
    public async Task UnboundLegacyTokens_AreRejected_AndRestoreInvalidatesCachedApprovedDevice()
    {
        var (ownerToken, _, _) = await LoginSuccessAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);

        // 1. Unbound JWT (missing device_id claim) is rejected at business APIs with 401 device_not_approved
        string unboundJwt;
        string unboundRawRefresh;
        using (var scope = _factory.Services.CreateScope())
        {
            var jwt = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
            (unboundJwt, _) = jwt.IssueAccessToken(
                _ownerUserId, _tenantId, allBranches: true, Array.Empty<Guid>(), PermissionCatalog.All, tokenVersion: 1, isOwner: true, deviceId: null);
        }

        var unboundApiReq = new HttpRequestMessage(HttpMethod.Get, "/api/branches");
        unboundApiReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", unboundJwt);
        var unboundApiResp = await _client.SendAsync(unboundApiReq);
        unboundApiResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await unboundApiResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("device_not_approved");

        // 2. Unbound legacy RefreshToken (device_id IS NULL) is rejected on /api/auth/refresh with 401 device_not_approved
        var rawSecret = RefreshTokenFormat.Compose(_tenantId, new byte[32]);
        unboundRawRefresh = rawSecret;
        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(opts, new NullAccessScope()))
        {
            var now = TimeProvider.System.GetUtcNow();
            db.RefreshTokens.Add(RefreshToken.IssueNew(
                _ownerUserId,
                RefreshTokenFormat.Hash(unboundRawRefresh),
                Guid.NewGuid(),
                now.AddDays(7),
                now,
                deviceId: null));
            await db.SaveChangesAsync();
        }

        var unboundRefreshReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        unboundRefreshReq.Headers.Add("Cookie", $"muhaasib_refresh_token={unboundRawRefresh}");
        var unboundRefreshResp = await _client.SendAsync(unboundRefreshReq);
        unboundRefreshResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await unboundRefreshResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("device_not_approved");

        // 3. Export snapshot while secondDevice is Pending -> approve -> warm cache -> restore Pending snapshot -> immediately rejected
        const string secondDeviceId = "android-restore-cache-test";
        (await PostLoginRawAsync(WorkerEmail, WorkerPassword, secondDeviceId, "Restore Test Tablet", "Android"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var exportReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/export");
        exportReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        exportReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        var pendingBackup = await (await _client.SendAsync(exportReq)).Content.ReadFromJsonAsync<TenantBackupDto>();

        var listReq = new HttpRequestMessage(HttpMethod.Get, "/api/devices?status=Pending");
        listReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        listReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        var pendingDevice = (await (await _client.SendAsync(listReq)).Content.ReadFromJsonAsync<List<DeviceDto>>())!
            .Single(d => d.DeviceId == secondDeviceId);

        var approveReq = new HttpRequestMessage(HttpMethod.Post, $"/api/devices/{pendingDevice.Id}/approve");
        approveReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        approveReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        approveReq.Content = JsonContent.Create(new { expectedRowVersion = pendingDevice.RowVersion });
        (await _client.SendAsync(approveReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        var (workerToken, _, _) = await LoginSuccessAsync(WorkerEmail, WorkerPassword, secondDeviceId);
        var warmReq = new HttpRequestMessage(HttpMethod.Get, "/api/branches");
        warmReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        warmReq.Headers.Add("X-Device-Id", secondDeviceId);
        (await _client.SendAsync(warmReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Restore backup where secondDeviceId is Pending
        var restoreReq = new HttpRequestMessage(HttpMethod.Post, "/api/tenant/import")
        {
            Content = JsonContent.Create(pendingBackup)
        };
        restoreReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        restoreReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        restoreReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        (await _client.SendAsync(restoreReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Immediately (within 30s cache TTL) workerToken must be rejected with 401 device_revoked
        var postRestoreReq = new HttpRequestMessage(HttpMethod.Get, "/api/branches");
        postRestoreReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        postRestoreReq.Headers.Add("X-Device-Id", secondDeviceId);
        var postRestoreResp = await _client.SendAsync(postRestoreReq);
        postRestoreResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await postRestoreResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("device_revoked");
    }

    [Fact]
    public async Task PendingDevice_BeforeFirstOwner_UpgradesToApprovedOnFirstOwnerBootstrap()
    {
        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using (var db = new MuhaasibDbContext(opts, new NullAccessScope()))
        {
            await db.Database.ExecuteSqlRawAsync(
                "DELETE FROM devices WHERE tenant_id = {0};", _tenantId);
        }

        const string sharedBrowserId = "web-shared-first-login";
        (await PostLoginRawAsync(WorkerEmail, WorkerPassword, sharedBrowserId, "Shared Counter PC", "Web"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var (bootstrappedOwnerToken, _, _) = await LoginSuccessAsync(OwnerEmail, _ownerPassword, sharedBrowserId, "Shared Counter PC", "Web");
        bootstrappedOwnerToken.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task DeleteDevice_EnforcesLifecycleAndOwnerRules_AuditsDeletion_AndReEnrollmentRequiresApproval()
    {
        var (ownerToken, _, _) = await LoginSuccessAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);

        const string pendingId = "android-stale-pending";
        const string rejectedId = "android-stale-rejected";
        const string revokedId = "android-stale-revoked";
        const string activeWorkerId = "android-active-worker";

        // Seed Pending, Rejected, Revoked, and Approved worker devices directly to stay under the login rate limit.
        var seedOpts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        Guid strayRefreshTokenId;
        await using (var seedDb = new MuhaasibDbContext(seedOpts, new NullAccessScope()))
        {
            var now = TimeProvider.System.GetUtcNow();
            var pendingEntity = Device.RequestEnrollment(_tenantId, pendingId, "Old Pending", DevicePlatform.Android, _workerUserId, now.AddHours(-4));
            var rejectedEntity = Device.RequestEnrollment(_tenantId, rejectedId, "Old Rejected", DevicePlatform.Android, _workerUserId, now.AddHours(-3));
            rejectedEntity.Reject(_ownerUserId, OwnerDeviceId, now.AddHours(-2), "Duplicate");
            var revokedEntity = Device.CreateApprovedBootstrap(_tenantId, revokedId, "Old Revoked", DevicePlatform.Android, _ownerUserId, now.AddHours(-2));
            revokedEntity.Revoke(_ownerUserId, OwnerDeviceId, now.AddHours(-1), "Reinstalled app");
            var activeWorkerEntity = Device.CreateApprovedBootstrap(_tenantId, activeWorkerId, "Active Worker", DevicePlatform.Android, _ownerUserId, now.AddMinutes(-30));

            seedDb.Devices.AddRange(pendingEntity, rejectedEntity, revokedEntity, activeWorkerEntity);

            var strayRaw = RefreshTokenFormat.Compose(_tenantId, new byte[32]);
            var strayToken = RefreshToken.IssueNew(
                _workerUserId, RefreshTokenFormat.Hash(strayRaw), Guid.NewGuid(), now.AddDays(7), now, deviceId: revokedId);
            strayRefreshTokenId = strayToken.Id;
            seedDb.RefreshTokens.Add(strayToken);

            await seedDb.SaveChangesAsync();
        }

        async Task<List<DeviceDto>> ListAllAsync()
        {
            var req = new HttpRequestMessage(HttpMethod.Get, "/api/devices");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            req.Headers.Add("X-Device-Id", OwnerDeviceId);
            return (await (await _client.SendAsync(req)).Content.ReadFromJsonAsync<List<DeviceDto>>())!;
        }

        var devices = await ListAllAsync();
        var ownerDevice = devices.Single(d => d.DeviceId == OwnerDeviceId);
        var pendingDevice = devices.Single(d => d.DeviceId == pendingId);
        var rejectedDevice = devices.Single(d => d.DeviceId == rejectedId);
        var revokedDevice = devices.Single(d => d.DeviceId == revokedId);
        var activeWorkerDevice = devices.Single(d => d.DeviceId == activeWorkerId);

        var (workerToken, _, _) = await LoginSuccessAsync(WorkerEmail, WorkerPassword, activeWorkerId);

        // Non-owner cannot delete devices (403)
        var workerDeleteReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/devices/{pendingDevice.Id}");
        workerDeleteReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);
        workerDeleteReq.Headers.Add("X-Device-Id", activeWorkerId);
        (await _client.SendAsync(workerDeleteReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Offline delete is blocked (422)
        var offlineDeleteReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/devices/{pendingDevice.Id}");
        offlineDeleteReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        offlineDeleteReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        offlineDeleteReq.Headers.Add("X-Offline-Sync", "true");
        var offlineDeleteResp = await _client.SendAsync(offlineDeleteReq);
        offlineDeleteResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await offlineDeleteResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("offline_approval_not_allowed");

        // Cannot delete current device (422)
        var deleteSelfReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/devices/{ownerDevice.Id}");
        deleteSelfReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        deleteSelfReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        var deleteSelfResp = await _client.SendAsync(deleteSelfReq);
        deleteSelfResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await deleteSelfResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("cannot_delete_current_device");

        // Cannot delete Approved device directly (422)
        var deleteApprovedReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/devices/{activeWorkerDevice.Id}");
        deleteApprovedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        deleteApprovedReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        var deleteApprovedResp = await _client.SendAsync(deleteApprovedReq);
        deleteApprovedResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await deleteApprovedResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("cannot_delete_approved_device");

        // Stale row version returns 409
        var staleDeleteReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/devices/{pendingDevice.Id}?expectedRowVersion={pendingDevice.RowVersion + 999}");
        staleDeleteReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        staleDeleteReq.Headers.Add("X-Device-Id", OwnerDeviceId);
        var staleDeleteResp = await _client.SendAsync(staleDeleteReq);
        staleDeleteResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await staleDeleteResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("device_stale_state");

        // Delete Pending, Rejected, and Revoked succeeds (204)
        foreach (var target in new[] { pendingDevice, rejectedDevice, revokedDevice })
        {
            var deleteReq = new HttpRequestMessage(
                HttpMethod.Delete,
                $"/api/devices/{target.Id}?expectedRowVersion={target.RowVersion}&reason=Cleanup%20duplicate");
            deleteReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            deleteReq.Headers.Add("X-Device-Id", OwnerDeviceId);
            var resp = await _client.SendAsync(deleteReq);
            resp.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        // Verify removed from list, stray refresh token revoked, and audited in immutable audit_log
        var remaining = await ListAllAsync();
        remaining.Select(d => d.DeviceId).Should().BeEquivalentTo(new[] { OwnerDeviceId, activeWorkerId });

        await using (var verifyDb = new MuhaasibDbContext(seedOpts, new NullAccessScope()))
        {
            var strayRevoked = await verifyDb.RefreshTokens.IgnoreQueryFilters()
                .Where(rt => rt.Id == strayRefreshTokenId)
                .Select(rt => rt.IsRevoked)
                .FirstAsync();
            strayRevoked.Should().BeTrue();

            var deletedAudits = await verifyDb.AuditLogEntries.IgnoreQueryFilters()
                .Where(a => a.TenantId == _tenantId && a.Action == "device.deleted")
                .Select(a => a.EntityId)
                .ToListAsync();
            deletedAudits.Should().Contain(new[]
            {
                pendingDevice.Id.ToString(),
                rejectedDevice.Id.ToString(),
                revokedDevice.Id.ToString()
            });
        }

        // Re-login from deleted revokedId lands in Pending (still requires owner approval, never auto-approved)
        var reEnrollResp = await PostLoginRawAsync(WorkerEmail, WorkerPassword, revokedId, "Reinstalled", "Android");
        reEnrollResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reEnrollResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
            .Should().Be("device_pending_approval");
    }
}
