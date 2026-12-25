using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform.Backups;
using Muhaasib.Domain.Platform;
using Muhaasib.Infrastructure.Jobs;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Provisioning;
using Muhaasib.Seed;
using Npgsql;

namespace Muhaasib.IntegrationTests.Platform;

[Collection("postgres")]
public class AutomatedEncryptedBackupTests : IAsyncLifetime
{
    private const string OwnerEmail = "owner@backup-test.example";
    private const string OwnerDeviceId = "android-backup-owner-1";
    private const string OwnerDevice2Id = "android-backup-owner-2";
    private const string RevokedDeviceId = "android-backup-revoked";
    private const string TestMasterKeyId = "mk-backup-test-v1";
    private const string TestMasterKeySecret = "BackupTestMasterKeySecretAtLeast32BytesLong!!";
    private const string RecoveryPassphrase = "Muhaasib-Backup-Recovery-2026-Strong!";

    private readonly PostgresTestFixture _fixture;
    private readonly InMemoryObjectStorage _storage = new();
    private readonly RecordingFailureNotifier _notifier = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    private Guid _tenantId;
    private string _ownerPassword = default!;

    public AutomatedEncryptedBackupTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.UseSetting("Encryption:MasterKeyId", TestMasterKeyId);
            builder.UseSetting("Encryption:MasterKey", TestMasterKeySecret);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IObjectStorageService>();
                services.AddSingleton<IObjectStorageService>(_storage);
                services.RemoveAll<IBackupFailureNotifier>();
                services.AddSingleton<IBackupFailureNotifier>(_notifier);
            });
        });
        _client = _factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        var prov = new ProvisioningService(_fixture.OwnerConnectionString);
        var res = await prov.ProvisionAsync(new ProvisionRequest(
            Name: "Backup Test Shop " + Guid.NewGuid().ToString("N")[..6],
            Subdomain: "bkp-" + Guid.NewGuid().ToString("N")[..8],
            OwnerEmail: OwnerEmail,
            OwnerName: "Backup Owner",
            BranchCode: "B01",
            BranchName: "Main Shop"));
        res.Success.Should().BeTrue(because: res.Error);

        _tenantId = res.TenantId;
        _ownerPassword = res.OwnerPassword;
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateOwnerDbContext();
        await db.ExecuteRawSqlAsync("DELETE FROM public.inventory_imeis WHERE tenant_id = {0}", new object[] { _tenantId });
        await db.ExecuteRawSqlAsync("DELETE FROM public.purchases WHERE tenant_id = {0}", new object[] { _tenantId });
        await db.ExecuteRawSqlAsync("DELETE FROM public.purchase_invoices WHERE tenant_id = {0}", new object[] { _tenantId });
        await db.ExecuteRawSqlAsync("DELETE FROM public.invoice_sequences WHERE tenant_id = {0}", new object[] { _tenantId });
        await db.ExecuteRawSqlAsync("SELECT public.delete_tenant_data_for_restore({0})", new object[] { _tenantId });
        await db.ExecuteRawSqlAsync("DELETE FROM public.backup_alerts WHERE tenant_id = {0}", new object[] { _tenantId });
        await db.ExecuteRawSqlAsync("DELETE FROM public.backup_delivery_receipts WHERE tenant_id = {0}", new object[] { _tenantId });
        await db.ExecuteRawSqlAsync("DELETE FROM public.backup_records WHERE tenant_id = {0}", new object[] { _tenantId });
        await db.ExecuteRawSqlAsync("DELETE FROM public.tenants WHERE id = {0}", new object[] { _tenantId });

        _client.Dispose();
        await _factory.DisposeAsync();
    }

    private MuhaasibDbContext CreateOwnerDbContext()
    {
        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        return new MuhaasibDbContext(opts, new NullAccessScope());
    }

    [Fact]
    public async Task ScheduledBackupJob_DailyAndWeekly_CreatesEncryptedEnvelopes_TracksOwnerDelivery_AndExcludesRevokedDevices()
    {
        _storage.Reset();
        _notifier.Reset();

        // Enroll owner device 1 and configure recovery passphrase
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);
        using (var cfgReq = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/recovery", ownerToken, OwnerDeviceId, new
        {
            recoveryPassphrase = RecoveryPassphrase
        }, idempotencyKey: Guid.NewGuid().ToString("D")))
        {
            var cfgResp = await _client.SendAsync(cfgReq);
            cfgResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Enroll & approve a second owner device, and enroll/approve then revoke a third device (#13)
        var dev2DbId = await EnrollDeviceAsync(OwnerEmail, _ownerPassword, OwnerDevice2Id, "Owner Tablet");
        await ApproveDeviceAsync(ownerToken, OwnerDeviceId, dev2DbId);
        var revokedDbId = await EnrollDeviceAsync(OwnerEmail, _ownerPassword, RevokedDeviceId, "Lost Phone");
        await ApproveDeviceAsync(ownerToken, OwnerDeviceId, revokedDbId);
        await RevokeDeviceAsync(ownerToken, OwnerDeviceId, revokedDbId, "Lost in transit");

        // Run daily and weekly Hangfire jobs directly against real PostgreSQL
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var job = scope.ServiceProvider.GetRequiredService<ScheduledBackupJob>();
            await job.RunDailyAsync(Guid.NewGuid().ToString("D"), CancellationToken.None);
            await job.RunWeeklyAsync(Guid.NewGuid().ToString("D"), CancellationToken.None);
        }

        // Verify ONLY encrypted envelopes (never plaintext JSON) were uploaded for our tenant
        var tenantObjects = _storage.Objects.Where(kv => kv.Key.Contains(_tenantId.ToString("D"))).ToList();
        tenantObjects.Count.Should().Be(2);
        foreach (var obj in tenantObjects)
        {
            var rawText = Encoding.UTF8.GetString(obj.Value.Content);
            rawText.Should().Contain("\"ciphertext\"");
            rawText.Should().NotContain(OwnerEmail, "plaintext user data must never appear in stored backup artifacts");
        }

        // Check owner status endpoint
        using var statusReq = NewAuthedRequest(HttpMethod.Get, "/api/platform/backups/status", ownerToken, OwnerDeviceId);
        var statusResp = await _client.SendAsync(statusReq);
        statusResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var status = await statusResp.Content.ReadFromJsonAsync<BackupStatusSummaryDto>();
        status.Should().NotBeNull();
        status!.LatestDailyBackup.Should().NotBeNull();
        status.LatestWeeklyBackup.Should().NotBeNull();
        status.LatestDailyBackup!.IsEncrypted.Should().BeTrue();
        status.LatestDailyBackup.HasRecoveryWrapping.Should().BeTrue();
        status.LatestDailyBackup.DbMigrationVersion.Should().NotBeNullOrWhiteSpace();
        status.RecoveryKeyConfigured.Should().BeTrue();
        status.RevokedDeviceCount.Should().Be(1);
        status.ActiveApprovedDevices.Select(d => d.DeviceId).Should().Contain(new[] { OwnerDeviceId, OwnerDevice2Id });
        status.ActiveApprovedDevices.Select(d => d.DeviceId).Should().NotContain(RevokedDeviceId);

        // Download latest succeeded backup (weekly, since weekly ran after daily) on owner device 1 and verify integrity headers + delivery receipt
        var latestId = status.LatestSucceededBackup!.Id;
        var dailyId = status.LatestDailyBackup.Id;
        using var dlLatestReq = NewAuthedRequest(HttpMethod.Get, $"/api/platform/backups/{latestId}/download", ownerToken, OwnerDeviceId);
        var dlLatestResp = await _client.SendAsync(dlLatestReq);
        dlLatestResp.StatusCode.Should().Be(HttpStatusCode.OK);
        dlLatestResp.Headers.GetValues("X-Backup-Plaintext-Sha256").Single().Should().Be(status.LatestSucceededBackup.PlaintextSha256);
        dlLatestResp.Headers.GetValues("X-Backup-Ciphertext-Sha256").Single().Should().Be(status.LatestSucceededBackup.CiphertextSha256);
        dlLatestResp.Headers.GetValues("X-Backup-Schema-Version").Single().Should().Be("2.0");
        dlLatestResp.Headers.GetValues("X-Backup-Has-Recovery-Key").Single().Should().Be("true");
        var downloadedBytes = await dlLatestResp.Content.ReadAsByteArrayAsync();
        BackupPackageHelper.ComputeSha256Hex(downloadedBytes).Should().Be(status.LatestSucceededBackup.CiphertextSha256);

        // Status now reflects owner device 1 downloaded latest backup
        using var status2Req = NewAuthedRequest(HttpMethod.Get, "/api/platform/backups/status", ownerToken, OwnerDeviceId);
        var status2 = await (await _client.SendAsync(status2Req)).Content.ReadFromJsonAsync<BackupStatusSummaryDto>();
        status2!.ActiveApprovedDevices.Single(d => d.DeviceId == OwnerDeviceId).HasDownloadedLatest.Should().BeTrue();

        // Run weekly restore drill job -> must pass
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var drillJob = scope.ServiceProvider.GetRequiredService<RestoreDrillJob>();
            await drillJob.RunAsync(Guid.NewGuid().ToString("D"), CancellationToken.None);
        }

        using var status3Req = NewAuthedRequest(HttpMethod.Get, "/api/platform/backups/status", ownerToken, OwnerDeviceId);
        var status3 = await (await _client.SendAsync(status3Req)).Content.ReadFromJsonAsync<BackupStatusSummaryDto>();
        status3!.LatestVerifiedBackup.Should().NotBeNull();
        status3.LatestVerifiedBackup!.LastVerificationStatus.Should().Be(BackupVerificationStatus.Passed);

        // Tamper stored ciphertext -> download AND restore drill must fail loudly and raise a Critical BackupAlert
        var dailyKey = tenantObjects.First(kv => kv.Key.Contains("/daily/")).Key;
        var tampered = _storage.Objects[dailyKey].Content.ToArray();
        tampered[^1] ^= 0xFF;
        _storage.Objects[dailyKey] = new StoredObject(tampered, "application/json");

        using var badDlReq = NewAuthedRequest(HttpMethod.Get, $"/api/platform/backups/{dailyId}/download", ownerToken, OwnerDeviceId);
        var badDlResp = await _client.SendAsync(badDlReq);
        badDlResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        using var drillReq = NewAuthedRequest(HttpMethod.Post, "/api/platform/backups/drill/run-now", ownerToken, OwnerDeviceId,
            new { backupRecordId = dailyId }, idempotencyKey: Guid.NewGuid().ToString("D"));
        var drillResp = await _client.SendAsync(drillReq);
        var drillBody = await drillResp.Content.ReadAsStringAsync();
        drillResp.StatusCode.Should().Be(HttpStatusCode.OK, because: drillBody);
        var drillResult = JsonSerializer.Deserialize<BackupDrillResultDto>(drillBody, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        drillResult!.Status.Should().Be(BackupVerificationStatus.Failed);

        // Alert surfaces in owner UI API and webhook notifier was called
        using var alertsReq = NewAuthedRequest(HttpMethod.Get, "/api/platform/backups/alerts?unacknowledgedOnly=true", ownerToken, OwnerDeviceId);
        var alerts = await (await _client.SendAsync(alertsReq)).Content.ReadFromJsonAsync<List<BackupAlertDto>>();
        alerts.Should().NotBeNullOrEmpty();
        alerts!.First().AlertType.Should().Be("backup_restore_drill_failed");
        _notifier.Alerts.Should().Contain(a => a.TenantId == _tenantId && a.AlertType == "backup_restore_drill_failed");

        // Owner acknowledges alert
        var alertId = alerts!.First().Id;
        using var ackReq = NewAuthedRequest(HttpMethod.Post, $"/api/platform/backups/alerts/{alertId}/acknowledge", ownerToken, OwnerDeviceId,
            idempotencyKey: Guid.NewGuid().ToString("D"));
        var ackResp = await _client.SendAsync(ackReq);
        ackResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var acked = await ackResp.Content.ReadFromJsonAsync<BackupAlertDto>();
        acked!.AcknowledgedAt.Should().NotBeNull();

        // Owner triggers manual encrypted backup over HTTP with Idempotency-Key (atomic commit + replay check)
        var manualKey = Guid.NewGuid().ToString("D");
        using var manualReq = NewAuthedRequest(HttpMethod.Post, "/api/platform/backups/run-now", ownerToken, OwnerDeviceId,
            new { cadence = "Manual" }, idempotencyKey: manualKey);
        var manualResp = await _client.SendAsync(manualReq);
        var manualBody = await manualResp.Content.ReadAsStringAsync();
        manualResp.StatusCode.Should().Be(HttpStatusCode.OK, because: manualBody);
        var manualDto = JsonSerializer.Deserialize<BackupRecordDto>(manualBody, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        manualDto!.Cadence.Should().Be(BackupCadence.Manual);
        manualDto.Status.Should().Be(BackupStatus.Succeeded);
        manualDto.IsEncrypted.Should().BeTrue();

        using var replayReq = NewAuthedRequest(HttpMethod.Post, "/api/platform/backups/run-now", ownerToken, OwnerDeviceId,
            new { cadence = "Manual" }, idempotencyKey: manualKey);
        var replayResp = await _client.SendAsync(replayReq);
        replayResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var replayDto = await replayResp.Content.ReadFromJsonAsync<BackupRecordDto>();
        replayDto!.Id.Should().Be(manualDto.Id, "retrying with the same Idempotency-Key must return the committed backup record");
    }

    [Fact]
    public async Task GetBackupStatus_TracksCaseSensitiveDeviceIdsDistinctly_WithoutCrashing()
    {
        _storage.Reset();
        _notifier.Reset();

        using var localFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.UseSetting("Encryption:MasterKeyId", TestMasterKeyId);
            builder.UseSetting("Encryption:MasterKey", TestMasterKeySecret);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IObjectStorageService>();
                services.AddSingleton<IObjectStorageService>(_storage);
                services.RemoveAll<IBackupFailureNotifier>();
                services.AddSingleton<IBackupFailureNotifier>(_notifier);
            });
        });
        using var localClient = localFactory.CreateClient();

        // Insert CaseDev-A and casedev-a directly so auth rate-limiting isn't triggered inside the test
        var now = DateTimeOffset.UtcNow;
        var userId = await usingDbUserId();
        var upperDev = Muhaasib.Domain.Devices.Device.Rehydrate(
            Guid.NewGuid(), _tenantId, "CaseDev-A", "Case Upper", "Android", Muhaasib.Domain.Devices.DeviceStatus.Approved,
            userId, now, userId, now, null, null, null);
        var lowerDev = Muhaasib.Domain.Devices.Device.Rehydrate(
            Guid.NewGuid(), _tenantId, "casedev-a", "Case Lower", "Android", Muhaasib.Domain.Devices.DeviceStatus.Approved,
            userId, now, userId, now, null, null, null);
        BackupRecordDto created;
        await using (var scope = localFactory.Services.CreateAsyncScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IBackupArtifactService>();
            created = await svc.CreateEncryptedBackupAsync(_tenantId, BackupCadence.Daily);
        }

        await using (var db = CreateOwnerDbContext())
        {
            await db.Devices.AddRangeAsync(upperDev, lowerDev);
            await db.BackupDeliveryReceipts.AddAsync(
                BackupDeliveryReceipt.Create(_tenantId, created.Id, "CaseDev-A", userId, now));
            await db.SaveChangesAsync();
        }

        async Task<Guid> usingDbUserId()
        {
            await using var udb = CreateOwnerDbContext();
            return await udb.Users.IgnoreQueryFilters().Where(u => u.TenantId == _tenantId).Select(u => u.Id).FirstAsync();
        }

        using var loginReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = OwnerEmail, password = _ownerPassword, tenantId = _tenantId })
        };
        loginReq.Headers.Add("X-Device-Id", "CaseDev-A");
        var loginResp = await localClient.SendAsync(loginReq);
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var token = (await loginResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;

        using var statusReq = NewAuthedRequest(HttpMethod.Get, "/api/platform/backups/status", token, "CaseDev-A");
        var status = await (await localClient.SendAsync(statusReq)).Content.ReadFromJsonAsync<BackupStatusSummaryDto>();
        status!.ActiveApprovedDevices.Single(d => d.DeviceId == "CaseDev-A").HasDownloadedLatest.Should().BeTrue();
        status.ActiveApprovedDevices.Single(d => d.DeviceId == "casedev-a").HasDownloadedLatest.Should().BeFalse();
    }

    [Fact]
    public async Task RestoreDrill_WhenNoBackupExists_PersistsAlertAndNotifiesWebhook()
    {
        _storage.Reset();
        _notifier.Reset();

        await using var scope = _factory.Services.CreateAsyncScope();
        var svc = scope.ServiceProvider.GetRequiredService<IBackupArtifactService>();
        var act = async () => await svc.VerifyLatestBackupAsync(_tenantId);
        await act.Should().ThrowAsync<Muhaasib.Domain.Exceptions.DomainException>()
            .Where(ex => ex.Code == "backup_not_found");

        await using var db = CreateOwnerDbContext();
        var alert = await db.BackupAlerts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.TenantId == _tenantId && a.BackupRecordId == null && a.AlertType == "backup_restore_drill_failed");
        alert.Should().NotBeNull();
        _notifier.Alerts.Should().Contain(a => a.TenantId == _tenantId && a.AlertType == "backup_restore_drill_failed");
    }

    [Fact]
    public async Task RestoreDrill_WithScratchDatabase_RestoresAndValidatesInvariants()
    {
        _storage.Reset();
        _notifier.Reset();

        using var scratchFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.UseSetting("Encryption:MasterKeyId", TestMasterKeyId);
            builder.UseSetting("Encryption:MasterKey", TestMasterKeySecret);
            builder.UseSetting("Backups:ScratchRestoreConnectionString", _fixture.OwnerConnectionString);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IObjectStorageService>();
                services.AddSingleton<IObjectStorageService>(_storage);
                services.RemoveAll<IBackupFailureNotifier>();
                services.AddSingleton<IBackupFailureNotifier>(_notifier);
            });
        });

        await using var scope = scratchFactory.Services.CreateAsyncScope();
        var svc = scope.ServiceProvider.GetRequiredService<IBackupArtifactService>();
        var created = await svc.CreateEncryptedBackupAsync(_tenantId, BackupCadence.Daily);
        var drill = await svc.VerifyLatestBackupAsync(_tenantId, created.Id);
        drill.Status.Should().Be(BackupVerificationStatus.Passed);
        drill.Summary.Should().Contain("mode=scratch_restore");
    }

    [Fact]
    public async Task BackupFailure_PersistsFailedRecordAndAlert_SurvivingRollback()
    {
        _storage.Reset();
        _notifier.Reset();
        _storage.ThrowOnUpload = true;

        try
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            var svc = scope.ServiceProvider.GetRequiredService<IBackupArtifactService>();
            var act = async () => await svc.CreateEncryptedBackupAsync(_tenantId, BackupCadence.Daily);
            await act.Should().ThrowAsync<InvalidOperationException>();
        }
        finally
        {
            _storage.ThrowOnUpload = false;
        }

        await using var db = CreateOwnerDbContext();
        var failedRecord = await db.BackupRecords.IgnoreQueryFilters()
            .Where(r => r.TenantId == _tenantId && r.Status == BackupStatus.Failed)
            .OrderByDescending(r => r.CompletedAt)
            .FirstOrDefaultAsync();
        failedRecord.Should().NotBeNull();
        failedRecord!.IsEncrypted.Should().BeFalse();

        var alert = await db.BackupAlerts.IgnoreQueryFilters()
            .Where(a => a.TenantId == _tenantId && a.BackupRecordId == failedRecord.Id)
            .FirstOrDefaultAsync();
        alert.Should().NotBeNull();
        alert!.Severity.Should().Be(BackupAlertSeverity.Critical);
        _notifier.Alerts.Should().Contain(a => a.TenantId == _tenantId && a.AlertType == "backup_failed");
    }

    [Fact]
    public async Task EncryptedBackup_RecoveryDecrypt_WipeAndRestore_PreservesAppendOnlyLedgerAndBackupHistory()
    {
        _storage.Reset();
        await using var db = CreateOwnerDbContext();

        // Replace fixture tenant so single-business guard permits seeding the full demo tenant
        await db.ExecuteRawSqlAsync("SELECT public.delete_tenant_data_for_restore({0})", new object[] { _tenantId });
        await db.ExecuteRawSqlAsync("DELETE FROM public.tenants WHERE id = {0}", new object[] { _tenantId });

        var seedName = "Restore Drill Enc " + Guid.NewGuid().ToString("N")[..6];
        var seedSub = "drlenc-" + Guid.NewGuid().ToString("N")[..8];
        var seed = await SeedDemoTenant.SeedAsync(db, seedName, seedSub, force: true);
        seed.Success.Should().BeTrue();
        var tenantId = seed.TenantId;
        _tenantId = tenantId;

        var envPath = Path.Combine(Path.GetTempPath(), $"bkp-enc-{tenantId:N}.envelope.json");
        var pkgPath = Path.Combine(Path.GetTempPath(), $"bkp-pkg-{tenantId:N}.json");
        var badMigPath = Path.Combine(Path.GetTempPath(), $"bkp-badmig-{tenantId:N}.json");

        try
        {
            // Configure recovery key for this seeded tenant
            await using (var scope = _factory.Services.CreateAsyncScope())
            {
                var crypto = scope.ServiceProvider.GetRequiredService<IHybridEncryptionService>();
                var ownerUserId = await db.Users.IgnoreQueryFilters()
                    .Where(u => u.TenantId == tenantId)
                    .OrderBy(u => u.CreatedAt)
                    .Select(u => u.Id)
                    .FirstAsync();
                var keyBytes = crypto.GenerateKeyBytes();
                try
                {
                    var wrapped = crypto.WrapWithServerMasterKey(tenantId, 1, keyBytes);
                    var rec = crypto.WrapWithRecoveryPassphrase(tenantId, 1, keyBytes, RecoveryPassphrase);
                    var encKey = Muhaasib.Domain.Security.TenantEncryptionKey.CreateActive(
                        tenantId, 1, wrapped.MasterKeyId, wrapped.KeyFingerprint, wrapped.WrappedKey,
                        ownerUserId, null, DateTimeOffset.UtcNow, rec.WrappedKey, rec.SaltBase64, rec.KdfParamsJson);
                    await db.TenantEncryptionKeys.AddAsync(encKey);
                    await db.SaveChangesAsync();
                }
                finally
                {
                    Array.Clear(keyBytes);
                }
            }

            // Capture pre-wipe ledger sums
            var preCustomerLedger = await db.CustomerLedgerEntries.IgnoreQueryFilters()
                .Where(e => e.TenantId == tenantId).SumAsync(e => e.Debit - e.Credit);
            var preSupplierLedger = await db.SupplierLedgerEntries.IgnoreQueryFilters()
                .Where(e => e.TenantId == tenantId).SumAsync(e => e.Credit - e.Debit);

            // Create a BackupRecord in DB to verify backup history survives restore
            BackupRecordDto createdRecord;
            await using (var scope = _factory.Services.CreateAsyncScope())
            {
                var svc = scope.ServiceProvider.GetRequiredService<IBackupArtifactService>();
                createdRecord = await svc.CreateEncryptedBackupAsync(tenantId, BackupCadence.Daily);
            }

            // Export encrypted envelope via CLI
            var exportExit = await Program.ExecuteCliModeAsync(
                ["--export-encrypted-backup-and-exit", "--cadence", "weekly", "--backup-path", envPath, "--tenant-id", tenantId.ToString(), "--connection", _fixture.OwnerConnectionString],
                _factory.Services);
            exportExit.Should().Be(0);

            // Decrypt completely offline with ONLY the Owner Recovery Passphrase (no DB or master key needed)
            Environment.SetEnvironmentVariable("MUHAASIB_RECOVERY_PASSPHRASE", RecoveryPassphrase);
            try
            {
                var decExit = await Program.ExecuteCliModeAsync(
                    ["--decrypt-envelope-and-exit", "--envelope-path", envPath, "--output-path", pkgPath],
                    _factory.Services);
                decExit.Should().Be(0);
            }
            finally
            {
                Environment.SetEnvironmentVariable("MUHAASIB_RECOVERY_PASSPHRASE", null);
            }

            // Verify CLI rejects tampered migration version BEFORE modifying DB
            var pkgJson = await File.ReadAllTextAsync(pkgPath);
            var badMigJson = pkgJson.Replace(createdRecord.DbMigrationVersion, "99999999999999_999_Incompatible");
            await File.WriteAllTextAsync(badMigPath, badMigJson);
            var badMigExit = await Program.ExecuteCliModeAsync(
                ["--import-backup-and-exit", "--backup-path", badMigPath, "--connection", _fixture.OwnerConnectionString],
                _factory.Services);
            badMigExit.Should().Be(1);

            // Verify original database rows were untouched by aborted mismatch restore
            (await db.Products.IgnoreQueryFilters().CountAsync(p => p.TenantId == tenantId)).Should().BeGreaterThan(0);

            // Wipe tenant business rows (NOT backup_records!) and restore from decrypted package
            await db.ExecuteRawSqlAsync("DELETE FROM public.inventory_imeis WHERE tenant_id = {0}", new object[] { tenantId });
            await db.ExecuteRawSqlAsync("DELETE FROM public.purchases WHERE tenant_id = {0}", new object[] { tenantId });
        await db.ExecuteRawSqlAsync("DELETE FROM public.purchase_invoices WHERE tenant_id = {0}", new object[] { tenantId });
            await db.ExecuteRawSqlAsync("DELETE FROM public.invoice_sequences WHERE tenant_id = {0}", new object[] { tenantId });
            await db.ExecuteRawSqlAsync("SELECT public.delete_tenant_data_for_restore({0})", new object[] { tenantId });

            var importExit = await Program.ExecuteCliModeAsync(
                ["--import-backup-and-exit", "--backup-path", pkgPath, "--connection", _fixture.OwnerConnectionString],
                _factory.Services);
            importExit.Should().Be(0);

            // Reconcile ledger sums and verify backup_records history survived restore
            (await db.CustomerLedgerEntries.IgnoreQueryFilters().Where(e => e.TenantId == tenantId).SumAsync(e => e.Debit - e.Credit))
                .Should().Be(preCustomerLedger);
            (await db.SupplierLedgerEntries.IgnoreQueryFilters().Where(e => e.TenantId == tenantId).SumAsync(e => e.Credit - e.Debit))
                .Should().Be(preSupplierLedger);
            (await db.BackupRecords.IgnoreQueryFilters().AnyAsync(b => b.Id == createdRecord.Id))
                .Should().BeTrue("backup history must survive restoring an older snapshot");

            // Verify append-only ledger guarantee under storeos_app after restore (UPDATE/DELETE rejected)
            await using var appConn = new NpgsqlConnection(_fixture.AppConnectionString);
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await using (var setCmd = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t, true);", appConn, tx))
            {
                setCmd.Parameters.AddWithValue("t", tenantId.ToString("D"));
                await setCmd.ExecuteScalarAsync();
            }
            var deleteLedgerAct = async () =>
            {
                await using var delCmd = new NpgsqlCommand("DELETE FROM public.customer_ledger_entries WHERE tenant_id = @t;", appConn, tx);
                delCmd.Parameters.AddWithValue("t", tenantId);
                await delCmd.ExecuteNonQueryAsync();
            };
            var pgEx = await deleteLedgerAct.Should().ThrowAsync<PostgresException>();
            pgEx.Which.SqlState.Should().Be("42501");
        }
        finally
        {
            foreach (var p in new[] { envPath, pkgPath, badMigPath })
            {
                if (File.Exists(p)) File.Delete(p);
            }
            await db.ExecuteRawSqlAsync("DELETE FROM public.inventory_imeis WHERE tenant_id = {0}", new object[] { tenantId });
            await db.ExecuteRawSqlAsync("DELETE FROM public.purchases WHERE tenant_id = {0}", new object[] { tenantId });
        await db.ExecuteRawSqlAsync("DELETE FROM public.purchase_invoices WHERE tenant_id = {0}", new object[] { tenantId });
            await db.ExecuteRawSqlAsync("DELETE FROM public.invoice_sequences WHERE tenant_id = {0}", new object[] { tenantId });
            await db.ExecuteRawSqlAsync("SELECT public.delete_tenant_data_for_restore({0})", new object[] { tenantId });
            await db.ExecuteRawSqlAsync("DELETE FROM public.backup_alerts WHERE tenant_id = {0}", new object[] { tenantId });
            await db.ExecuteRawSqlAsync("DELETE FROM public.backup_delivery_receipts WHERE tenant_id = {0}", new object[] { tenantId });
            await db.ExecuteRawSqlAsync("DELETE FROM public.backup_records WHERE tenant_id = {0}", new object[] { tenantId });
            await db.ExecuteRawSqlAsync("DELETE FROM public.tenants WHERE id = {0}", new object[] { tenantId });
        }
    }

    private async Task<string> LoginAsync(string email, string password, string deviceId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email, password, tenantId = _tenantId })
        };
        req.Headers.Add("X-Device-Id", deviceId);
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    private async Task<Guid> EnrollDeviceAsync(string email, string password, string deviceId, string friendlyName)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/devices/enroll")
        {
            Content = JsonContent.Create(new
            {
                email,
                password,
                friendlyName,
                platform = "Android",
                deviceId,
                tenantId = _tenantId
            })
        };
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetGuid();
    }

    private async Task ApproveDeviceAsync(string ownerToken, string ownerDeviceId, Guid deviceDbId)
    {
        using var req = NewAuthedRequest(HttpMethod.Post, $"/api/devices/{deviceDbId}/approve", ownerToken, ownerDeviceId);
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task RevokeDeviceAsync(string ownerToken, string ownerDeviceId, Guid deviceDbId, string reason)
    {
        using var req = NewAuthedRequest(HttpMethod.Post, $"/api/devices/{deviceDbId}/revoke", ownerToken, ownerDeviceId, new { reason });
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static HttpRequestMessage NewAuthedRequest(
        HttpMethod method,
        string path,
        string token,
        string deviceId,
        object? body = null,
        string? idempotencyKey = null)
    {
        var req = new HttpRequestMessage(method, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Device-Id", deviceId);
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
            req.Headers.Add("Idempotency-Key", idempotencyKey);
        if (body is not null)
            req.Content = JsonContent.Create(body);
        return req;
    }

    private sealed class InMemoryObjectStorage : IObjectStorageService
    {
        public ConcurrentDictionary<string, StoredObject> Objects { get; } = new(StringComparer.Ordinal);
        public bool ThrowOnUpload { get; set; }

        public void Reset()
        {
            Objects.Clear();
            ThrowOnUpload = false;
        }

        public Task<string> UploadAsync(string bucket, string key, byte[] content, string contentType, CancellationToken ct)
        {
            if (ThrowOnUpload)
                throw new InvalidOperationException("Simulated S3 outage during backup upload.");
            var fullKey = $"{bucket}/{key}";
            Objects[fullKey] = new StoredObject(content.ToArray(), contentType);
            return Task.FromResult(fullKey);
        }

        public Task<StoredObject?> GetAsync(string bucket, string key, CancellationToken ct)
            => Task.FromResult(Objects.TryGetValue($"{bucket}/{key}", out var obj) ? obj : null);

        public Task DeleteAsync(string bucket, string key, CancellationToken ct)
        {
            Objects.TryRemove($"{bucket}/{key}", out _);
            return Task.CompletedTask;
        }

        public Task EnsureBucketsAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class RecordingFailureNotifier : IBackupFailureNotifier
    {
        public ConcurrentQueue<(Guid TenantId, string AlertType, string Severity, string Message)> Alerts { get; } = new();

        public void Reset()
        {
            while (Alerts.TryDequeue(out _)) { }
        }

        public Task NotifyFailureAsync(
            Guid tenantId,
            string alertType,
            string severity,
            string message,
            string? correlationId,
            DateTimeOffset occurredAt,
            CancellationToken ct = default)
        {
            Alerts.Enqueue((tenantId, alertType, severity, message));
            return Task.CompletedTask;
        }
    }
}
