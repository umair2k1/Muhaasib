using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Muhaasib.Api.Controllers;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Security;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Security;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Infrastructure.Observability;
using Muhaasib.Infrastructure.Security;
using Muhaasib.Provisioning;
using Npgsql;
using Serilog.Core;
using Serilog.Events;

namespace Muhaasib.IntegrationTests.Security;

[Collection("postgres")]
public class KeyManagementAndRecoveryTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly ConcurrentQueue<string> _capturedLogLines = new();

    private Guid _tenantId;
    private Guid _branchId;
    private Guid _ownerUserId;
    private Guid _workerUserId;
    private string _ownerPassword = default!;

    private const string OwnerEmail = "owner@keymgmt-test.example";
    private const string WorkerEmail = "worker@keymgmt-test.example";
    private const string WorkerPassword = "WorkerPassword123!";
    private const string OwnerDeviceId = "web-keymgmt-owner";
    private const string WorkerDeviceId = "android-keymgmt-worker";
    private const string TestMasterKeyId = "mk-test-v1";
    private const string TestMasterKeySecret = "TestOnlyMasterKeySecretValueAtLeast32Bytes!!";
    private const string OwnerRecoveryPassphrase = "Muhaasib-Owner-Recovery-2026-Strong!";

    public KeyManagementAndRecoveryTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        var formatter = new StructuredJsonLogFormatter("1.0.0-test");
        var sink = new CapturingJsonSink(formatter, _capturedLogLines);

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.UseSetting("Encryption:MasterKeyId", TestMasterKeyId);
            builder.UseSetting("Encryption:MasterKey", TestMasterKeySecret);
            builder.ConfigureServices(services => services.AddSingleton<ILogEventSink>(sink));
        });
        _client = _factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        var prov = new ProvisioningService(_fixture.OwnerConnectionString);
        var res = await prov.ProvisionAsync(new ProvisionRequest(
            Name: "KeyMgmt Test Tenant " + Guid.NewGuid().ToString("N")[..6],
            Subdomain: "km-" + Guid.NewGuid().ToString("N")[..8],
            OwnerEmail: OwnerEmail,
            OwnerName: "Key Owner",
            BranchCode: "K01",
            BranchName: "Main Shop"));
        res.Success.Should().BeTrue(because: res.Error);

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

        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);

        using var createWorkerReq = NewAuthedRequest(HttpMethod.Post, "/api/users", ownerToken, OwnerDeviceId, new
        {
            email = WorkerEmail,
            displayName = "Worker User",
            password = WorkerPassword,
            initialRoleId = workerRoleId,
            branchIds = new[] { _branchId },
            defaultBranchId = _branchId
        });
        var workerResp = await _client.SendAsync(createWorkerReq);
        workerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdWorker = await workerResp.Content.ReadFromJsonAsync<JsonElement>();
        _workerUserId = createdWorker.GetProperty("id").GetGuid();

        using var enrollReq = new HttpRequestMessage(HttpMethod.Post, "/api/devices/enroll")
        {
            Content = JsonContent.Create(new
            {
                email = WorkerEmail,
                password = WorkerPassword,
                friendlyName = "Worker POS",
                platform = "Android",
                deviceId = WorkerDeviceId,
                tenantId = _tenantId
            })
        };
        var enrollResp = await _client.SendAsync(enrollReq);
        enrollResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var enrolled = await enrollResp.Content.ReadFromJsonAsync<JsonElement>();
        var deviceDbId = enrolled.GetProperty("id").GetGuid();

        using var approveReq = NewAuthedRequest(HttpMethod.Post, $"/api/devices/{deviceDbId}/approve", ownerToken, OwnerDeviceId, new { });
        var approveResp = await _client.SendAsync(approveReq);
        approveResp.StatusCode.Should().Be(HttpStatusCode.OK);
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
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task KeyLifecycle_EnforcesOwnerOnlineRules_RotatesRevokes_AndNeverLogsSecrets()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);
        var workerToken = await LoginAsync(WorkerEmail, WorkerPassword, WorkerDeviceId);

        // 1. Non-owner worker is blocked from key management reads and writes
        using (var workerList = NewAuthedRequest(HttpMethod.Get, "/api/security/keys", workerToken, WorkerDeviceId))
        {
            var resp = await _client.SendAsync(workerList);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 2. Offline mode is blocked from key mutations
        using (var offlineRotate = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/rotate", ownerToken, OwnerDeviceId, new { }))
        {
            offlineRotate.Headers.Add("X-Sync-Mode", "offline");
            var resp = await _client.SendAsync(offlineRotate);
            resp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            var body = await resp.Content.ReadAsStringAsync();
            body.Should().Contain("offline_approval_not_allowed");
        }

        // 3. Configure recovery passphrase (idempotently initializes v1)
        var idempKey = Guid.NewGuid().ToString("D");
        TenantEncryptionKeyDto v1;
        using (var recReq = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/recovery", ownerToken, OwnerDeviceId,
            new ConfigureRecoveryKeyBody(OwnerRecoveryPassphrase), idempKey))
        {
            var resp = await _client.SendAsync(recReq);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            v1 = (await resp.Content.ReadFromJsonAsync<TenantEncryptionKeyDto>())!;
            v1.KeyVersion.Should().Be(1);
            v1.Status.Should().Be(EncryptionKeyStatus.Active);
            v1.HasRecoveryKey.Should().BeTrue();
            v1.MasterKeyId.Should().Be(TestMasterKeyId);
        }

        // Idempotent replay with identical passphrase succeeds; different passphrase with same key is rejected
        using (var replayReq = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/recovery", ownerToken, OwnerDeviceId,
            new ConfigureRecoveryKeyBody(OwnerRecoveryPassphrase), idempKey))
        {
            var resp = await _client.SendAsync(replayReq);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            resp.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
        }

        using (var mismatchReq = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/recovery", ownerToken, OwnerDeviceId,
            new ConfigureRecoveryKeyBody("Different-Recovery-Passphrase-2026!"), idempKey))
        {
            var resp = await _client.SendAsync(mismatchReq);
            resp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await resp.Content.ReadAsStringAsync()).Should().Contain("idempotency_key_reuse");
        }

        // 4. Verify recovery passphrase (valid and invalid)
        using (var verifyGood = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/recovery/verify", ownerToken, OwnerDeviceId,
            new VerifyRecoveryPassphraseBody(OwnerRecoveryPassphrase)))
        {
            var resp = await _client.SendAsync(verifyGood);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            var vr = await resp.Content.ReadFromJsonAsync<RecoveryVerificationResult>();
            vr!.Verified.Should().BeTrue();
            vr.KeyVersion.Should().Be(1);
            vr.KeyFingerprint.Should().Be(v1.KeyFingerprint);
        }

        using (var verifyBad = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/recovery/verify", ownerToken, OwnerDeviceId,
            new VerifyRecoveryPassphraseBody("WrongRecoveryPassphrase!!")))
        {
            var resp = await _client.SendAsync(verifyBad);
            resp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            (await resp.Content.ReadAsStringAsync()).Should().Contain("recovery_passphrase_invalid");
        }

        // 5. Rotate v1 -> v2
        using (var rotateReq = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/rotate", ownerToken, OwnerDeviceId,
            new RotateTenantKeyBody(OwnerRecoveryPassphrase, "Scheduled 180-day rotation"), Guid.NewGuid().ToString("D")))
        {
            var resp = await _client.SendAsync(rotateReq);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            var v2 = await resp.Content.ReadFromJsonAsync<TenantEncryptionKeyDto>();
            v2!.KeyVersion.Should().Be(2);
            v2.Status.Should().Be(EncryptionKeyStatus.Active);
            v2.KeyFingerprint.Should().NotBe(v1.KeyFingerprint);
        }

        // 6. Revoke active v2 -> auto-issues v3 Active
        using (var revokeReq = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/2/revoke", ownerToken, OwnerDeviceId,
            new RevokeTenantKeyBody("Suspected exposure on retired laptop", OwnerRecoveryPassphrase), Guid.NewGuid().ToString("D")))
        {
            var resp = await _client.SendAsync(revokeReq);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            var revokeResult = await resp.Content.ReadFromJsonAsync<RevokeTenantKeyResult>();
            revokeResult!.RevokedKey.KeyVersion.Should().Be(2);
            revokeResult.RevokedKey.Status.Should().Be(EncryptionKeyStatus.Revoked);
            revokeResult.ReplacementActiveKey.Should().NotBeNull();
            revokeResult.ReplacementActiveKey!.KeyVersion.Should().Be(3);
            revokeResult.ReplacementActiveKey.Status.Should().Be(EncryptionKeyStatus.Active);
        }

        // 7. Assert zero secrets in structured JSON logs and audit_log
        var allLogLines = _capturedLogLines.ToArray();
        allLogLines.Should().NotBeEmpty();
        foreach (var line in allLogLines)
        {
            line.Should().NotContain(OwnerRecoveryPassphrase);
            line.Should().NotContain("WrongRecoveryPassphrase!!");
            line.Should().NotContain(TestMasterKeySecret);
            line.Should().NotContain(_ownerPassword);
            line.Should().NotContain("eyJhbGci");
        }

        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(opts, new NullAccessScope());
        var audits = await db.AuditLogEntries.IgnoreQueryFilters()
            .Where(a => a.TenantId == _tenantId && a.EntityType == nameof(TenantEncryptionKey))
            .ToListAsync();
        audits.Should().HaveCountGreaterThanOrEqualTo(4);
        foreach (var audit in audits)
        {
            var payload = audit.ChangesJson ?? string.Empty;
            payload.Should().NotContain(OwnerRecoveryPassphrase);
            payload.Should().NotContain(TestMasterKeySecret);
        }

        // Verify idempotency_keys stores a keyed HMAC commitment, not an unkeyed SHA-256 of the passphrase
        var idemRow = await db.IdempotencyRecords.IgnoreQueryFilters()
            .SingleAsync(ik => ik.TenantId == _tenantId && ik.Key == idempKey);
        var unkeyedBodySha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    Request = new Muhaasib.Application.Security.ConfigureRecoveryKey.ConfigureRecoveryKeyCommand(OwnerRecoveryPassphrase)
                    {
                        IdempotencyKey = idempKey
                    },
                    BranchId = _branchId
                },
                new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        idemRow.RequestHash.Should().NotBe(unkeyedBodySha256);
    }

    [Fact]
    public async Task OwnerKeyRecoveryRehearsal_DecryptsEnvelopeWithoutServerMasterKey_AndRestoresTenantBackup()
    {
        var ownerToken = await LoginAsync(OwnerEmail, _ownerPassword, OwnerDeviceId);

        // 1. Seed a real product and sale so financial/inventory records exist in the backup
        using (var prodReq = NewAuthedRequest(HttpMethod.Post, "/api/products", ownerToken, OwnerDeviceId, new
        {
            sku = "KM-ITEM-01",
            name = "Encrypted Backup Test Product",
            category = "General",
            hsnCode = "8517",
            taxRate = 18m,
            sellingPrice = 1200m,
            costPrice = 900m,
            isSerialized = false
        }))
        {
            var resp = await _client.SendAsync(prodReq);
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // 2. Initialize key v1 with Owner Recovery Passphrase
        using (var recReq = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/recovery", ownerToken, OwnerDeviceId,
            new ConfigureRecoveryKeyBody(OwnerRecoveryPassphrase), Guid.NewGuid().ToString("D")))
        {
            (await _client.SendAsync(recReq)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // 3. Export real tenant backup (including tenant_encryption_keys)
        TenantBackupDto exportedBackup;
        using (var exportReq = NewAuthedRequest(HttpMethod.Post, "/api/tenant/export", ownerToken, OwnerDeviceId, new { }))
        {
            var resp = await _client.SendAsync(exportReq);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            exportedBackup = (await resp.Content.ReadFromJsonAsync<TenantBackupDto>())!;
            exportedBackup.TenantEncryptionKeys.Should().NotBeNull();
            exportedBackup.TenantEncryptionKeys!.Length.Should().Be(1);
        }

        // 4. Encrypt the full business backup using active key v1
        EncryptedEnvelope encryptedBackupEnvelope;
        using (var scope = _factory.Services.CreateScope())
        {
            var crypto = scope.ServiceProvider.GetRequiredService<IHybridEncryptionService>();
            var clock = scope.ServiceProvider.GetRequiredService<IBusinessClock>();

            var ownerOpts = new DbContextOptionsBuilder<MuhaasibDbContext>()
                .UseNpgsql(_fixture.OwnerConnectionString)
                .Options;
            await using var ownerDb = new MuhaasibDbContext(ownerOpts, new NullAccessScope());
            var keyRow = await ownerDb.TenantEncryptionKeys.IgnoreQueryFilters()
                .SingleAsync(k => k.TenantId == _tenantId && k.KeyVersion == 1);

            var tenantKey = crypto.UnwrapWithServerMasterKey(_tenantId, keyRow.KeyVersion, keyRow.MasterKeyId, keyRow.ServerWrappedKey);
            try
            {
                var backupBytes = JsonSerializer.SerializeToUtf8Bytes(exportedBackup, new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                });
                var recoveryBundle = new RecoveryWrappingBundle(
                    keyRow.RecoveryWrappedKey!,
                    keyRow.RecoveryKdfSalt!,
                    keyRow.RecoveryKdfParams!);

                encryptedBackupEnvelope = crypto.EncryptPayload(
                    backupBytes,
                    _tenantId,
                    keyRow.KeyVersion,
                    tenantKey,
                    keyRow.KeyFingerprint,
                    payloadKind: "tenant-backup",
                    createdAt: clock.UtcNow,
                    recoveryBundle: recoveryBundle);
            }
            finally
            {
                Array.Clear(tenantKey);
            }
        }

        // 5. Rotate v1 -> v2, verify v1 (Rotated) still decrypts via server; then revoke v1 and verify server refuses it
        using (var rotateReq = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/rotate", ownerToken, OwnerDeviceId,
            new RotateTenantKeyBody(OwnerRecoveryPassphrase, "Routine rotation"), Guid.NewGuid().ToString("D")))
        {
            (await _client.SendAsync(rotateReq)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var crypto = scope.ServiceProvider.GetRequiredService<IHybridEncryptionService>();
            var ownerOpts = new DbContextOptionsBuilder<MuhaasibDbContext>()
                .UseNpgsql(_fixture.OwnerConnectionString)
                .Options;
            await using var ownerDb = new MuhaasibDbContext(ownerOpts, new NullAccessScope());
            var rotatedV1 = await ownerDb.TenantEncryptionKeys.IgnoreQueryFilters()
                .SingleAsync(k => k.TenantId == _tenantId && k.KeyVersion == 1);
            rotatedV1.EnsureUsableForServerDecryption();
            var k1 = crypto.UnwrapWithServerMasterKey(_tenantId, rotatedV1.KeyVersion, rotatedV1.MasterKeyId, rotatedV1.ServerWrappedKey);
            var decryptedWhileRotated = crypto.DecryptPayloadWithTenantKey(encryptedBackupEnvelope, k1);
            Array.Clear(k1);
            decryptedWhileRotated.Should().NotBeEmpty();
        }

        using (var revokeReq = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/1/revoke", ownerToken, OwnerDeviceId,
            new RevokeTenantKeyBody("Retire v1 after rotation"), Guid.NewGuid().ToString("D")))
        {
            (await _client.SendAsync(revokeReq)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        {
            var ownerOpts = new DbContextOptionsBuilder<MuhaasibDbContext>()
                .UseNpgsql(_fixture.OwnerConnectionString)
                .Options;
            await using var ownerDb = new MuhaasibDbContext(ownerOpts, new NullAccessScope());
            var revokedV1 = await ownerDb.TenantEncryptionKeys.IgnoreQueryFilters()
                .SingleAsync(k => k.TenantId == _tenantId && k.KeyVersion == 1);
            var checkRevoked = () => revokedV1.EnsureUsableForServerDecryption();
            checkRevoked.Should().Throw<DomainException>().Where(e => e.Code == "encryption_key_revoked");
        }

        // 6. Live restore protections:
        //    (a) Pre-feature backup omitting TenantEncryptionKeys cannot wipe live keys
        //    (b) Pre-revocation snapshot cannot un-revoke v1 on a live DB where v1 is already Revoked
        //    (c) Snapshot omitting live revoked v1 (e.g. empty array []) is rejected
        //    (d) Post-revocation backup (v1 Revoked with recovery wrapping + v2 Active) restores cleanly and preserves key idempotency receipts
        var omittedKeysBackup = exportedBackup with { TenantEncryptionKeys = null };
        using (var omittedImportReq = NewAuthedRequest(HttpMethod.Post, "/api/tenant/import", ownerToken, OwnerDeviceId,
            omittedKeysBackup, Guid.NewGuid().ToString("D")))
        {
            var resp = await _client.SendAsync(omittedImportReq);
            resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await resp.Content.ReadAsStringAsync()).Should().Contain("encryption_keys_missing_from_backup");
        }

        using (var rollbackImportReq = NewAuthedRequest(HttpMethod.Post, "/api/tenant/import", ownerToken, OwnerDeviceId,
            exportedBackup, Guid.NewGuid().ToString("D")))
        {
            var resp = await _client.SendAsync(rollbackImportReq);
            resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await resp.Content.ReadAsStringAsync()).Should().Contain("encryption_key_revocation_rollback_not_allowed");
        }

        var emptyKeysBackup = exportedBackup with { TenantEncryptionKeys = Array.Empty<object>() };
        using (var emptyKeysImportReq = NewAuthedRequest(HttpMethod.Post, "/api/tenant/import", ownerToken, OwnerDeviceId,
            emptyKeysBackup, Guid.NewGuid().ToString("D")))
        {
            var resp = await _client.SendAsync(emptyKeysImportReq);
            resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await resp.Content.ReadAsStringAsync()).Should().Contain("encryption_keys_missing_from_backup");
        }

        // Verify omitted-IdempotencyKeys restore discards live security.keys.recovery.configure receipts
        // while explicit partial IdempotencyKeys: [] still preserves live security.keys.rotate receipts for restored keys
        var postRevokeKeyIdemp = Guid.NewGuid().ToString("D");
        TenantEncryptionKeyDto rotatedAfterRevoke;
        using (var rotateBeforeExport = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/rotate", ownerToken, OwnerDeviceId,
            new RotateTenantKeyBody(OwnerRecoveryPassphrase, "Pre-export rotation"), postRevokeKeyIdemp))
        {
            var resp = await _client.SendAsync(rotateBeforeExport);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            rotatedAfterRevoke = (await resp.Content.ReadFromJsonAsync<TenantEncryptionKeyDto>())!;
            rotatedAfterRevoke.KeyVersion.Should().Be(3);
        }

        var recoveryConfigKeyIdemp = Guid.NewGuid().ToString("D");
        using (var recConfigBeforeExport = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/recovery", ownerToken, OwnerDeviceId,
            new ConfigureRecoveryKeyBody(OwnerRecoveryPassphrase), recoveryConfigKeyIdemp))
        {
            (await _client.SendAsync(recConfigBeforeExport)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        TenantBackupDto postRevocationBackup;
        using (var exportAfterRevoke = NewAuthedRequest(HttpMethod.Post, "/api/tenant/export", ownerToken, OwnerDeviceId, new { }))
        {
            var resp = await _client.SendAsync(exportAfterRevoke);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            postRevocationBackup = (await resp.Content.ReadFromJsonAsync<TenantBackupDto>())!;
            postRevocationBackup.TenantEncryptionKeys!.Length.Should().Be(3);
        }

        // First test omitted IdempotencyKeys: recovery.configure receipt is dropped while rotate receipt stays
        var omittedIdempBackup = postRevocationBackup with { IdempotencyKeys = null };
        using (var omittedIdempImport = NewAuthedRequest(HttpMethod.Post, "/api/tenant/import", ownerToken, OwnerDeviceId,
            omittedIdempBackup, Guid.NewGuid().ToString("D")))
        {
            (await _client.SendAsync(omittedIdempImport)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var retryRecoveryAfterOmitted = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/recovery", ownerToken, OwnerDeviceId,
            new ConfigureRecoveryKeyBody(OwnerRecoveryPassphrase), recoveryConfigKeyIdemp))
        {
            var resp = await _client.SendAsync(retryRecoveryAfterOmitted);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            resp.Headers.Contains("Idempotent-Replayed").Should().BeFalse();
        }

        // Now test explicit empty IdempotencyKeys: [] still preserves live rotate receipt for restored key v3
        var explicitEmptyIdempBackup = postRevocationBackup with { IdempotencyKeys = Array.Empty<object>() };
        using (var explicitEmptyImport = NewAuthedRequest(HttpMethod.Post, "/api/tenant/import", ownerToken, OwnerDeviceId,
            explicitEmptyIdempBackup, Guid.NewGuid().ToString("D")))
        {
            var resp = await _client.SendAsync(explicitEmptyImport);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            var res = await resp.Content.ReadFromJsonAsync<ImportResultDto>();
            res!.Success.Should().BeTrue();
            res.RecordCounts["tenant_encryption_keys"].Should().Be(3);
        }

        using (var retryRotateAfterRestore = NewAuthedRequest(HttpMethod.Post, "/api/security/keys/rotate", ownerToken, OwnerDeviceId,
            new RotateTenantKeyBody(OwnerRecoveryPassphrase, "Pre-export rotation"), postRevokeKeyIdemp))
        {
            var resp = await _client.SendAsync(retryRotateAfterRestore);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            resp.Headers.Contains("Idempotent-Replayed").Should().BeTrue();
            var replayed = await resp.Content.ReadFromJsonAsync<TenantEncryptionKeyDto>();
            replayed!.Id.Should().Be(rotatedAfterRevoke.Id);
            replayed.KeyVersion.Should().Be(3);
        }

        // 7. Simulate total server/MasterKey loss via the executable CLI (--decrypt-envelope-and-exit)
        //    on a clean target tenant (no live revoked keys blocking snapshot recovery)
        var tempEnvelopePath = Path.Combine(Path.GetTempPath(), $"muhaasib-env-{Guid.NewGuid():N}.json");
        var tempRecoveredPath = Path.Combine(Path.GetTempPath(), $"muhaasib-rec-{Guid.NewGuid():N}.json");
        TenantBackupDto recoveredBackup;
        var priorPassphraseEnv = Environment.GetEnvironmentVariable("MUHAASIB_RECOVERY_PASSPHRASE");
        try
        {
            await File.WriteAllTextAsync(tempEnvelopePath, JsonSerializer.Serialize(encryptedBackupEnvelope));
            Environment.SetEnvironmentVariable("MUHAASIB_RECOVERY_PASSPHRASE", OwnerRecoveryPassphrase);

            var cliExit = await Program.ExecuteCliModeAsync(
                new[] { "--decrypt-envelope-and-exit", "--envelope-path", tempEnvelopePath, "--output-path", tempRecoveredPath },
                _factory.Services);
            cliExit.Should().Be(0);

            var recoveredJson = await File.ReadAllTextAsync(tempRecoveredPath);
            recoveredBackup = JsonSerializer.Deserialize<TenantBackupDto>(
                recoveredJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            recoveredBackup.Should().NotBeNull();
            recoveredBackup.TenantId.Should().Be(_tenantId);
        }
        finally
        {
            Environment.SetEnvironmentVariable("MUHAASIB_RECOVERY_PASSPHRASE", priorPassphraseEnv);
            if (File.Exists(tempEnvelopePath)) File.Delete(tempEnvelopePath);
            if (File.Exists(tempRecoveredPath)) File.Delete(tempRecoveredPath);
        }

        // 8. Wipe live tenant (simulating fresh recovery host) and restore via --import-backup-and-exit CLI
        //    (validates camelCase JSON envelope -> CLI restore handoff end-to-end)
        await using (var cleanConn = new NpgsqlConnection(_fixture.OwnerConnectionString))
        {
            await cleanConn.OpenAsync();
            await using var cleanCmd = new NpgsqlCommand("SELECT public.delete_tenant_data_for_restore(@t);", cleanConn);
            cleanCmd.Parameters.AddWithValue("t", _tenantId);
            await cleanCmd.ExecuteNonQueryAsync();
        }

        var tempCamelImportPath = Path.Combine(Path.GetTempPath(), $"muhaasib-cli-import-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(tempCamelImportPath, JsonSerializer.Serialize(recoveredBackup, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            }));
            var cliImportExit = await Program.ExecuteCliModeAsync(
                new[] { "--import-backup-and-exit", "--backup-path", tempCamelImportPath, "--connection", _fixture.OwnerConnectionString },
                _factory.Services);
            cliImportExit.Should().Be(0);
        }
        finally
        {
            if (File.Exists(tempCamelImportPath)) File.Delete(tempCamelImportPath);
        }

        // Verify restored state matches backup snapshot (v1 key restored cleanly)
        using (var listProds = NewAuthedRequest(HttpMethod.Get, "/api/products", ownerToken, OwnerDeviceId))
        {
            var prodJson = await (await _client.SendAsync(listProds)).Content.ReadAsStringAsync();
            prodJson.Should().Contain("Encrypted Backup Test Product");
        }

        using (var listKeys = NewAuthedRequest(HttpMethod.Get, "/api/security/keys", ownerToken, OwnerDeviceId))
        {
            var restoredKeys = await (await _client.SendAsync(listKeys)).Content.ReadFromJsonAsync<List<TenantEncryptionKeyDto>>();
            restoredKeys.Should().ContainSingle(k => k.KeyVersion == 1 && k.Status == EncryptionKeyStatus.Active);
        }

        // 9. Verify operator master-key rewrap CLI (--rewrap-master-key-and-exit) upgrades existing keys
        using var rewrapFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
            builder.UseSetting("Encryption:MasterKeyId", "mk-test-v2");
            builder.UseSetting("Encryption:MasterKey", "TestOnlyMasterKeyVersionTwoAtLeast32BytesLong!!");
            builder.UseSetting($"Encryption:PreviousMasterKeys:{TestMasterKeyId}", TestMasterKeySecret);
        });
        var missingConnExit = await Program.ExecuteCliModeAsync(
            new[] { "--rewrap-master-key-and-exit", "--tenant-id", _tenantId.ToString() },
            rewrapFactory.Services);
        missingConnExit.Should().Be(1);

        var badTenantExit = await Program.ExecuteCliModeAsync(
            new[] { "--rewrap-master-key-and-exit", "--tenant-id", "not-a-guid", "--connection", _fixture.OwnerConnectionString },
            rewrapFactory.Services);
        badTenantExit.Should().Be(1);

        var rewrapExit = await Program.ExecuteCliModeAsync(
            new[] { "--rewrap-master-key-and-exit", "--tenant-id", _tenantId.ToString(), "--connection", _fixture.OwnerConnectionString },
            rewrapFactory.Services);
        rewrapExit.Should().Be(0);

        using (var listRewrapped = NewAuthedRequest(HttpMethod.Get, "/api/security/keys", ownerToken, OwnerDeviceId))
        {
            var rewrappedKeys = await (await _client.SendAsync(listRewrapped)).Content.ReadFromJsonAsync<List<TenantEncryptionKeyDto>>();
            rewrappedKeys.Should().ContainSingle(k => k.KeyVersion == 1 && k.MasterKeyId == "mk-test-v2");
        }

        // Verify PostgreSQL RLS isolates tenant_encryption_keys under storeos_app
        await using (var appConn = new NpgsqlConnection(_fixture.AppConnectionString))
        {
            await appConn.OpenAsync();
            await using var tx = await appConn.BeginTransactionAsync();
            await using (var setCmd = new NpgsqlCommand("SELECT set_config('app.tenant_id', @other, true);", appConn, tx))
            {
                setCmd.Parameters.AddWithValue("other", Guid.NewGuid().ToString());
                await setCmd.ExecuteScalarAsync();
            }
            await using var countCmd = new NpgsqlCommand("SELECT COUNT(*) FROM public.tenant_encryption_keys;", appConn, tx);
            var foreignCount = (long)(await countCmd.ExecuteScalarAsync())!;
            foreignCount.Should().Be(0);
            await tx.CommitAsync();
        }
    }

    [Fact]
    public void HybridEncryptionService_SupportsMasterKeyRotation_AndRejectsMissingKeyInProduction()
    {
        var prodEnv = new SimpleHostEnvironment(Environments.Production);
        var missingConfig = new ConfigurationBuilder().Build();
        var prodCrypto = new HybridEncryptionService(missingConfig, prodEnv);

        var act = () => prodCrypto.WrapWithServerMasterKey(_tenantId, 1, prodCrypto.GenerateKeyBytes());
        act.Should().Throw<DomainException>().Where(e => e.Code == "encryption_master_key_not_configured");

        // Wrap under mk-v1, then rotate server master key to mk-v2 while keeping mk-v1 in PreviousMasterKeys
        var v1Config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Encryption:MasterKeyId"] = "mk-v1",
                ["Encryption:MasterKey"] = "MasterKeyVersionOneSecretValueMinimum32Bytes!"
            })
            .Build();
        var v1Service = new HybridEncryptionService(v1Config, prodEnv);
        var originalKey = v1Service.GenerateKeyBytes();
        var wrappedUnderV1 = v1Service.WrapWithServerMasterKey(_tenantId, 1, originalKey);

        var rotatedConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Encryption:MasterKeyId"] = "mk-v2",
                ["Encryption:MasterKey"] = "MasterKeyVersionTwoSecretValueMinimum32Bytes!",
                ["Encryption:PreviousMasterKeys:mk-v1"] = "MasterKeyVersionOneSecretValueMinimum32Bytes!"
            })
            .Build();
        var v2Service = new HybridEncryptionService(rotatedConfig, prodEnv);
        var unwrapped = v2Service.UnwrapWithServerMasterKey(_tenantId, 1, wrappedUnderV1.MasterKeyId, wrappedUnderV1.WrappedKey);
        unwrapped.Should().Equal(originalKey);

        // Empty payload round-trip alignment (EncryptPayload -> DecryptPayloadWithTenantKey & DecryptPayloadWithRecoveryPassphrase)
        var recoveryBundle = v2Service.WrapWithRecoveryPassphrase(_tenantId, 1, originalKey, OwnerRecoveryPassphrase);
        var emptyEnv = v2Service.EncryptPayload(
            Array.Empty<byte>(),
            _tenantId,
            1,
            originalKey,
            v2Service.ComputeKeyFingerprint(originalKey),
            "empty-payload",
            DateTimeOffset.UnixEpoch,
            recoveryBundle);
        v2Service.DecryptPayloadWithTenantKey(emptyEnv, originalKey).Should().BeEmpty();
        v2Service.DecryptPayloadWithRecoveryPassphrase(emptyEnv, OwnerRecoveryPassphrase).Should().BeEmpty();

        // Bounded KDF profile rejects excessive memory/iteration costs before derivation
        var unboundedKdf = () => v2Service.UnwrapWithRecoveryPassphrase(
            _tenantId,
            1,
            recoveryBundle.WrappedKey,
            recoveryBundle.SaltBase64,
            "{\"Alg\":\"argon2id\",\"MemoryKb\":99999999,\"Iterations\":99,\"Parallelism\":4}",
            OwnerRecoveryPassphrase);
        unboundedKdf.Should().Throw<DomainException>().Where(e => e.Code == "encrypted_envelope_invalid");

        // Idempotency commitments remain verifiable across MasterKey rotation while old secret is in PreviousMasterKeys
        var payloadBytes = "{\"recoveryPassphrase\":\"demo\"}"u8.ToArray();
        var preRotationCommitments = v1Service.ComputeIdempotencyCommitments(payloadBytes);
        var postRotationCommitments = v2Service.ComputeIdempotencyCommitments(payloadBytes);
        postRotationCommitments.Count.Should().BeGreaterThan(1);
        postRotationCommitments.Should().Contain(preRotationCommitments[0]);
    }

    private async Task<string> LoginAsync(string email, string password, string deviceId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new
            {
                email,
                password,
                tenantId = _tenantId,
                deviceId
            })
        };
        req.Headers.Add("X-Device-Id", deviceId);
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = await resp.Content.ReadFromJsonAsync<JsonElement>();
        return payload.GetProperty("accessToken").GetString()!;
    }

    private HttpRequestMessage NewAuthedRequest(
        HttpMethod method,
        string url,
        string token,
        string deviceId,
        object? body = null,
        string? idempotencyKey = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Device-Id", deviceId);
        req.Headers.Add("X-Branch-Id", _branchId.ToString());
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            req.Headers.Add("Idempotency-Key", idempotencyKey);
        }
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }
        return req;
    }

    private sealed class CapturingJsonSink : ILogEventSink
    {
        private readonly StructuredJsonLogFormatter _formatter;
        private readonly ConcurrentQueue<string> _lines;

        public CapturingJsonSink(StructuredJsonLogFormatter formatter, ConcurrentQueue<string> lines)
        {
            _formatter = formatter;
            _lines = lines;
        }

        public void Emit(LogEvent logEvent)
        {
            using var sw = new StringWriter();
            _formatter.Format(logEvent, sw);
            var text = sw.ToString().Trim();
            if (!string.IsNullOrEmpty(text))
            {
                _lines.Enqueue(text);
            }
        }
    }

    private sealed class SimpleHostEnvironment : IHostEnvironment
    {
        public SimpleHostEnvironment(string environmentName) => EnvironmentName = environmentName;
        public string EnvironmentName { get; set; }
        public string ApplicationName { get; set; } = "Muhaasib.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
