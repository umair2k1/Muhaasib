using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.Backups;
using Muhaasib.Application.Security;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Security;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.Infrastructure.Platform;

/// <summary>
/// Orchestrates encrypted full-business backup creation and restore-drill verification (§19).
/// Automated backups NEVER upload plaintext JSON to object storage; only AES-256-GCM
/// <see cref="EncryptedEnvelope"/> payloads are persisted.
/// </summary>
public sealed class BackupArtifactService : IBackupArtifactService
{
    private static readonly JsonSerializerOptions EnvelopeJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private static readonly JsonSerializerOptions ReadJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IObjectStorageService _objectStorage;
    private readonly IHybridEncryptionService _crypto;
    private readonly IBusinessClock _clock;
    private readonly ObjectStorageOptions _storageOptions;
    private readonly BackupOptions _backupOptions;
    private readonly IBackupFailureNotifier _failureNotifier;
    private readonly ILogger<BackupArtifactService> _logger;

    public BackupArtifactService(
        IServiceScopeFactory scopeFactory,
        IObjectStorageService objectStorage,
        IHybridEncryptionService crypto,
        IBusinessClock clock,
        IOptions<ObjectStorageOptions>? storageOptions,
        IOptions<BackupOptions>? backupOptions,
        IBackupFailureNotifier failureNotifier,
        ILogger<BackupArtifactService> logger)
    {
        _scopeFactory = scopeFactory;
        _objectStorage = objectStorage;
        _crypto = crypto;
        _clock = clock;
        _storageOptions = storageOptions?.Value ?? new ObjectStorageOptions();
        _backupOptions = backupOptions?.Value ?? new BackupOptions();
        _failureNotifier = failureNotifier;
        _logger = logger;
    }

    public async Task<BackupRecordDto> CreateEncryptedBackupAsync(
        Guid tenantId,
        string cadence,
        Guid? triggeredByUserId = null,
        string? triggeredByDeviceId = null,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var normalizedCadence = BackupCadence.Normalize(cadence);
        var corrId = string.IsNullOrWhiteSpace(correlationId) ? Guid.NewGuid().ToString("D") : correlationId.Trim();
        var startedAt = _clock.UtcNow;
        var businessName = tenantId.ToString("D");
        var branchCount = 0;
        var dbMigrationVersion = "unknown";

        try
        {
            await using var workScope = _scopeFactory.CreateAsyncScope();
            var accessScope = ResolveSystemScope(workScope.ServiceProvider, tenantId);

            var db = workScope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();
            var corrAccessor = workScope.ServiceProvider.GetRequiredService<ICorrelationContextAccessor>();
            corrAccessor.CorrelationId = corrId;

            var audit = workScope.ServiceProvider.GetRequiredService<IAuditWriter>();

            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            await db.ExecuteRawSqlAsync("SET LOCAL app.all_branches = 'true'", Array.Empty<object>(), ct);

            var tenant = await db.Tenants.IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId, ct);
            if (tenant is null)
                throw new DomainException("backup_tenant_not_found", $"Tenant {tenantId} was not found.");

            businessName = tenant.Name;
            branchCount = await db.Branches.IgnoreQueryFilters()
                .AsNoTracking()
                .CountAsync(b => b.TenantId == tenantId, ct);
            dbMigrationVersion = ResolveCurrentMigrationVersion(db);

            var (envelopeBytes, metadata, keyVersion, hasRecoveryWrapping) =
                await ExportAndEncryptInternalAsync(db, accessScope, audit, tenant, branchCount, dbMigrationVersion, normalizedCadence, triggeredByUserId, triggeredByDeviceId, ct);

            var ciphertextSha256 = BackupPackageHelper.ComputeSha256Hex(envelopeBytes);
            var backupsBucket = string.IsNullOrWhiteSpace(_storageOptions.BackupsBucket)
                ? BackupConstants.DefaultBackupsBucket
                : _storageOptions.BackupsBucket;
            var storageKey = $"{tenantId:D}/{normalizedCadence.ToLowerInvariant()}/backup-{metadata.ExportedAt:yyyyMMddHHmmss}-{Guid.NewGuid():N}.envelope.json";

            await _objectStorage.UploadAsync(backupsBucket, storageKey, envelopeBytes, "application/json", ct);

            var completedAt = _clock.UtcNow;
            var record = BackupRecord.CreateSucceeded(
                tenantId,
                normalizedCadence,
                metadata.SchemaVersion,
                metadata.DbMigrationVersion,
                metadata.BusinessName,
                metadata.BranchCount,
                backupsBucket,
                storageKey,
                metadata.PlaintextSha256,
                ciphertextSha256,
                envelopeBytes.LongLength,
                keyVersion,
                encryptionEnvelopeVersion: "1.0",
                hasRecoveryWrapping,
                startedAt,
                completedAt,
                triggeredByUserId,
                triggeredByDeviceId,
                corrId);

            await db.BackupRecords.AddAsync(record, ct);
            await audit.WriteAsync(
                branchId: null,
                action: "backup.created",
                entityType: nameof(BackupRecord),
                entityId: record.Id.ToString("D"),
                changes: new
                {
                    record.Cadence,
                    record.SchemaVersion,
                    record.DbMigrationVersion,
                    record.BranchCount,
                    record.PlaintextSha256,
                    record.CiphertextSha256,
                    record.SizeBytes,
                    record.EncryptionKeyVersion,
                    record.HasRecoveryWrapping
                },
                ct: ct);

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return BackupPackageHelper.ToDto(record, downloadedByCurrentDevice: false, deliveredDeviceCount: 0);
        }
        catch (Exception ex)
        {
            var failureCode = ex is DomainException de ? de.Code : "backup_failed";
            var failureMessage = LogRedactor.RedactText(ex.Message);
            var completedAt = _clock.UtcNow;

            await PersistBackupFailureAsync(
                tenantId,
                normalizedCadence,
                BackupConstants.CurrentSchemaVersion,
                dbMigrationVersion,
                businessName,
                branchCount,
                failureCode,
                failureMessage,
                startedAt,
                completedAt,
                triggeredByUserId,
                triggeredByDeviceId,
                corrId);

            await _failureNotifier.NotifyFailureAsync(
                tenantId,
                "backup_failed",
                BackupAlertSeverity.Critical,
                $"{normalizedCadence} encrypted backup failed ({failureCode}): {failureMessage}",
                corrId,
                completedAt,
                CancellationToken.None);

            throw;
        }
    }

    public async Task<(byte[] EnvelopeBytes, BackupIntegrityMetadata Metadata, int KeyVersion, bool HasRecoveryWrapping)> BuildEncryptedEnvelopeAsync(
        Guid tenantId,
        string cadence,
        CancellationToken ct = default)
    {
        var normalizedCadence = BackupCadence.Normalize(cadence);

        await using var workScope = _scopeFactory.CreateAsyncScope();
        var accessScope = workScope.ServiceProvider.GetRequiredService<IAccessScope>();
        accessScope.UseSystemContext(tenantId);

        var db = workScope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();
        var audit = workScope.ServiceProvider.GetRequiredService<IAuditWriter>();

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await db.ExecuteRawSqlAsync("SET LOCAL app.all_branches = 'true'", Array.Empty<object>(), ct);

        var tenant = await db.Tenants.IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null)
            throw new DomainException("backup_tenant_not_found", $"Tenant {tenantId} was not found.");

        var branchCount = await db.Branches.IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(b => b.TenantId == tenantId, ct);
        var dbMigrationVersion = ResolveCurrentMigrationVersion(db);

        var result = await ExportAndEncryptInternalAsync(
            db, accessScope, audit, tenant, branchCount, dbMigrationVersion, normalizedCadence, null, null, ct);

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<BackupDrillResultDto> VerifyLatestBackupAsync(
        Guid tenantId,
        Guid? backupRecordId = null,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var corrId = string.IsNullOrWhiteSpace(correlationId) ? Guid.NewGuid().ToString("D") : correlationId.Trim();
        var verifiedAt = _clock.UtcNow;

        BackupRecord? record = null;
        try
        {
            await using var workScope = _scopeFactory.CreateAsyncScope();
            var accessScope = ResolveSystemScope(workScope.ServiceProvider, tenantId);

            var db = workScope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();
            var corrAccessor = workScope.ServiceProvider.GetRequiredService<ICorrelationContextAccessor>();
            corrAccessor.CorrelationId = corrId;
            var audit = workScope.ServiceProvider.GetRequiredService<IAuditWriter>();

            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

            record = backupRecordId.HasValue
                ? await db.BackupRecords.FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == backupRecordId.Value, ct)
                : await db.BackupRecords
                    .Where(b => b.TenantId == tenantId && b.Status == BackupStatus.Succeeded)
                    .OrderByDescending(b => b.CompletedAt)
                    .FirstOrDefaultAsync(ct);

            if (record is null)
                throw new DomainException("backup_not_found", "No succeeded backup record found to verify.");

            if (record.Status != BackupStatus.Succeeded
                || string.IsNullOrWhiteSpace(record.StorageBucket)
                || string.IsNullOrWhiteSpace(record.StorageKey)
                || string.IsNullOrWhiteSpace(record.CiphertextSha256)
                || string.IsNullOrWhiteSpace(record.PlaintextSha256))
            {
                throw new DomainException("backup_not_downloadable", "Selected backup record has no verifiable encrypted artifact.");
            }

            var stored = await _objectStorage.GetAsync(record.StorageBucket, record.StorageKey, ct);
            if (stored is null || stored.Content.Length == 0)
                throw new DomainException("backup_integrity_check_failed", "Encrypted backup artifact is missing from object storage.");

            var actualCipherHash = BackupPackageHelper.ComputeSha256Hex(stored.Content);
            if (!string.Equals(actualCipherHash, record.CiphertextSha256, StringComparison.OrdinalIgnoreCase))
                throw new DomainException("backup_integrity_check_failed", "Encrypted backup ciphertext SHA-256 mismatch.");

            var envelope = JsonSerializer.Deserialize<EncryptedEnvelope>(stored.Content, ReadJsonOptions);
            if (envelope is null || envelope.TenantId != tenantId)
                throw new DomainException("backup_integrity_check_failed", "Encrypted envelope is invalid or belongs to a different tenant.");

            var key = await db.TenantEncryptionKeys.IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(k => k.TenantId == tenantId && k.KeyVersion == envelope.KeyVersion, ct);
            if (key is null)
                throw new DomainException("backup_encryption_key_unavailable", $"Encryption key version {envelope.KeyVersion} was not found.");

            key.EnsureUsableForServerDecryption();

            byte[] tenantKeyBytes = _crypto.UnwrapWithServerMasterKey(tenantId, key.KeyVersion, key.MasterKeyId, key.ServerWrappedKey);
            byte[] plaintextBytes;
            try
            {
                plaintextBytes = _crypto.DecryptPayloadWithTenantKey(envelope, tenantKeyBytes);
            }
            finally
            {
                Array.Clear(tenantKeyBytes);
            }

            var (backup, metadata, rawBackupBytes, parseErrorCode, parseErrorMessage) = BackupPackageHelper.TryParseBackupJson(plaintextBytes);
            if (backup is null)
                throw new DomainException(parseErrorCode ?? "backup_integrity_check_failed", parseErrorMessage ?? "Failed to parse decrypted backup payload.");

            var knownMigrations = db.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
            var validation = BackupPackageHelper.ValidatePackage(
                backup,
                metadata,
                knownMigrations,
                expectedTenantId: tenantId,
                encryptionKeyVersion: envelope.KeyVersion,
                hasRecoveryWrapping: !string.IsNullOrWhiteSpace(envelope.RecoveryWrappedTenantKey),
                rawBackupBytes: rawBackupBytes);

            if (!validation.IsValid)
                throw new DomainException(validation.ErrorCode ?? "backup_integrity_check_failed", validation.ErrorMessage ?? "Backup validation failed.");

            if (metadata is not null && !string.Equals(metadata.PlaintextSha256, record.PlaintextSha256, StringComparison.OrdinalIgnoreCase))
                throw new DomainException("backup_integrity_check_failed", "Decrypted payload SHA-256 does not match catalog record.");

            ValidateSnapshotInvariants(backup);

            var summary = $"Verified encrypted backup (schema={backup.SchemaVersion}, migration={metadata?.DbMigrationVersion ?? record.DbMigrationVersion}, key=v{envelope.KeyVersion}, branches={backup.Branches.Length}, products={backup.Products.Length}, sales={backup.Sales.Length}).";
            record.RecordVerificationResult(BackupVerificationStatus.Passed, summary, verifiedAt);

            await audit.WriteAsync(
                branchId: null,
                action: "backup.drill_passed",
                entityType: nameof(BackupRecord),
                entityId: record.Id.ToString("D"),
                changes: new
                {
                    record.Cadence,
                    record.SchemaVersion,
                    record.DbMigrationVersion,
                    KeyVersion = envelope.KeyVersion,
                    HasRecoveryWrapping = !string.IsNullOrWhiteSpace(envelope.RecoveryWrappedTenantKey),
                    Summary = summary
                },
                ct: ct);

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return new BackupDrillResultDto(
                record.Id,
                BackupVerificationStatus.Passed,
                summary,
                verifiedAt,
                record.SchemaVersion,
                record.DbMigrationVersion,
                record.EncryptionKeyVersion,
                record.HasRecoveryWrapping);
        }
        catch (Exception ex)
        {
            var code = ex is DomainException de ? de.Code : "backup_drill_failed";
            var summary = LogRedactor.RedactText($"Restore drill failed ({code}): {ex.Message}");

            if (record is not null)
            {
                await PersistDrillFailureAsync(tenantId, record.Id, summary, verifiedAt, corrId);
                await _failureNotifier.NotifyFailureAsync(
                    tenantId,
                    "backup_restore_drill_failed",
                    BackupAlertSeverity.Critical,
                    summary,
                    corrId,
                    verifiedAt,
                    CancellationToken.None);

                return new BackupDrillResultDto(
                    record.Id,
                    BackupVerificationStatus.Failed,
                    summary,
                    verifiedAt,
                    record.SchemaVersion,
                    record.DbMigrationVersion,
                    record.EncryptionKeyVersion,
                    record.HasRecoveryWrapping);
            }

            throw;
        }
    }

    private async Task<(byte[] EnvelopeBytes, BackupIntegrityMetadata Metadata, int KeyVersion, bool HasRecoveryWrapping)>
        ExportAndEncryptInternalAsync(
            MuhaasibDbContext db,
            IAccessScope accessScope,
            IAuditWriter audit,
            Tenant tenant,
            int branchCount,
            string dbMigrationVersion,
            string cadence,
            Guid? triggeredByUserId,
            string? triggeredByDeviceId,
            CancellationToken ct)
    {
        var exportHandler = new ExportTenantDataHandler(db, accessScope, _objectStorage, _clock, Options.Create(_storageOptions));
        var backupDto = await exportHandler.Handle(new ExportTenantDataCommand(UploadPlaintextToStorage: false), ct);

        var bodyBytes = BackupPackageHelper.SerializeBackupDto(backupDto);
        var plaintextSha256 = BackupPackageHelper.ComputeSha256Hex(bodyBytes);

        var metadata = new BackupIntegrityMetadata(
            backupDto.SchemaVersion,
            dbMigrationVersion,
            tenant.Id,
            tenant.Name,
            branchCount,
            backupDto.ExportedAt,
            cadence,
            plaintextSha256);

        var package = new BackupPackageDto(BackupConstants.PackageFormatVersion, metadata, backupDto);
        var packageBytes = BackupPackageHelper.SerializePackage(package);

        var activeKey = await EnsureActiveEncryptionKeyAsync(db, audit, tenant.Id, triggeredByUserId, triggeredByDeviceId, ct);
        var tenantKeyBytes = _crypto.UnwrapWithServerMasterKey(
            tenant.Id, activeKey.KeyVersion, activeKey.MasterKeyId, activeKey.ServerWrappedKey);

        try
        {
            RecoveryWrappingBundle? recoveryBundle = activeKey.HasRecoveryWrapping
                ? new RecoveryWrappingBundle(activeKey.RecoveryWrappedKey!, activeKey.RecoveryKdfSalt!, activeKey.RecoveryKdfParams!)
                : null;

            var envelope = _crypto.EncryptPayload(
                packageBytes,
                tenant.Id,
                activeKey.KeyVersion,
                tenantKeyBytes,
                activeKey.KeyFingerprint,
                BackupConstants.PayloadKind,
                backupDto.ExportedAt,
                recoveryBundle);

            var envelopeBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, EnvelopeJsonOptions);
            return (envelopeBytes, metadata, activeKey.KeyVersion, activeKey.HasRecoveryWrapping);
        }
        finally
        {
            Array.Clear(tenantKeyBytes);
        }
    }

    private async Task<TenantEncryptionKey> EnsureActiveEncryptionKeyAsync(
        MuhaasibDbContext db,
        IAuditWriter audit,
        Guid tenantId,
        Guid? triggeredByUserId,
        string? triggeredByDeviceId,
        CancellationToken ct)
    {
        var activeKey = await db.TenantEncryptionKeys
            .FirstOrDefaultAsync(k => k.TenantId == tenantId && k.Status == EncryptionKeyStatus.Active, ct);
        if (activeKey is not null)
            return activeKey;

        await db.ExecuteRawSqlAsync(
            "SELECT pg_advisory_xact_lock(hashtextextended('tenant_enc_key_init:' || {0}, 0))",
            new object[] { tenantId.ToString("D") },
            ct);

        activeKey = await db.TenantEncryptionKeys
            .FirstOrDefaultAsync(k => k.TenantId == tenantId && k.Status == EncryptionKeyStatus.Active, ct);
        if (activeKey is not null)
            return activeKey;

        var actorUserId = await ResolveKeyActorUserIdAsync(db, tenantId, triggeredByUserId, ct);
        var maxVersion = await db.TenantEncryptionKeys.IgnoreQueryFilters()
            .Where(k => k.TenantId == tenantId)
            .Select(k => (int?)k.KeyVersion)
            .MaxAsync(ct) ?? 0;
        if (maxVersion >= TenantEncryptionKey.MaxKeyVersion)
            throw new DomainValidationException("encryption_key_version_exhausted", $"Maximum encryption key version ({TenantEncryptionKey.MaxKeyVersion}) has been reached for this tenant.");
        var nextVersion = checked(maxVersion + 1);
        var keyBytes = _crypto.GenerateKeyBytes();
        try
        {
            var wrapped = _crypto.WrapWithServerMasterKey(tenantId, nextVersion, keyBytes);
            var key = TenantEncryptionKey.CreateActive(
                tenantId,
                nextVersion,
                wrapped.MasterKeyId,
                wrapped.KeyFingerprint,
                wrapped.WrappedKey,
                actorUserId,
                triggeredByDeviceId,
                _clock.UtcNow);

            await db.TenantEncryptionKeys.AddAsync(key, ct);
            await audit.WriteAsync(
                branchId: null,
                action: "encryption_key.initialized",
                entityType: nameof(TenantEncryptionKey),
                entityId: key.Id.ToString("D"),
                changes: new
                {
                    key.KeyVersion,
                    key.Algorithm,
                    key.MasterKeyId,
                    key.KeyFingerprint,
                    HasRecoveryKey = false,
                    Reason = "Auto-initialized for automated encrypted backup"
                },
                ct: ct);

            await db.SaveChangesAsync(ct);
            return key;
        }
        finally
        {
            Array.Clear(keyBytes);
        }
    }

    private static async Task<Guid> ResolveKeyActorUserIdAsync(
        MuhaasibDbContext db,
        Guid tenantId,
        Guid? preferredUserId,
        CancellationToken ct)
    {
        if (preferredUserId.HasValue && preferredUserId.Value != Guid.Empty)
        {
            var exists = await db.Users.IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(u => u.TenantId == tenantId && u.Id == preferredUserId.Value, ct);
            if (exists)
                return preferredUserId.Value;
        }

        var ownerUserId = await (
            from ura in db.UserRoleAssignments.AsNoTracking()
            join r in db.Roles.IgnoreQueryFilters().AsNoTracking() on ura.RoleId equals r.Id
            join u in db.Users.IgnoreQueryFilters().AsNoTracking() on ura.UserId equals u.Id
            where u.TenantId == tenantId && r.TenantId == tenantId && u.IsActive && r.Name == "Owner"
            select (Guid?)u.Id).FirstOrDefaultAsync(ct);

        if (ownerUserId.HasValue)
            return ownerUserId.Value;

        var fallbackUserId = await db.Users.IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId)
            .OrderBy(u => u.CreatedAt)
            .Select(u => (Guid?)u.Id)
            .FirstOrDefaultAsync(ct);

        if (fallbackUserId.HasValue)
            return fallbackUserId.Value;

        throw new DomainException(
            "backup_encryption_key_unavailable",
            "Cannot initialize a tenant encryption key because no user exists for this tenant.");
    }

    private static void ValidateSnapshotInvariants(TenantBackupDto backup)
    {
        // Reject negative recorded stock snapshots (§23 I-11).
        foreach (var raw in backup.BranchInventories)
        {
            if (raw is JsonElement el
                && el.TryGetProperty("stockQty", out var sq)
                && sq.ValueKind == JsonValueKind.Number
                && sq.GetInt32() < 0)
            {
                throw new DomainException("backup_integrity_check_failed", "Backup snapshot violates non-negative stock invariant.");
            }
        }
    }

    private static IAccessScope ResolveSystemScope(IServiceProvider sp, Guid tenantId)
    {
        var accessScope = sp.GetRequiredService<IAccessScope>();
        if (!accessScope.IsAuthenticated)
        {
            accessScope.UseSystemContext(tenantId);
            return accessScope;
        }

        if (accessScope.TenantId != tenantId)
            throw new InvalidOperationException("Authenticated scope tenant does not match backup tenant.");

        return accessScope;
    }

    private static string ResolveCurrentMigrationVersion(MuhaasibDbContext db)
    {
        try
        {
            return db.Database.GetMigrations().LastOrDefault() ?? "unknown";
        }
        catch
        {
            return "unknown";
        }
    }

    private async Task PersistBackupFailureAsync(
        Guid tenantId,
        string cadence,
        string schemaVersion,
        string dbMigrationVersion,
        string businessName,
        int branchCount,
        string failureCode,
        string failureMessage,
        DateTimeOffset startedAt,
        DateTimeOffset completedAt,
        Guid? triggeredByUserId,
        string? triggeredByDeviceId,
        string correlationId)
    {
        try
        {
            await using var failScope = _scopeFactory.CreateAsyncScope();
            _ = ResolveSystemScope(failScope.ServiceProvider, tenantId);

            var db = failScope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();
            var corrAccessor = failScope.ServiceProvider.GetRequiredService<ICorrelationContextAccessor>();
            corrAccessor.CorrelationId = correlationId;
            var audit = failScope.ServiceProvider.GetRequiredService<IAuditWriter>();

            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, CancellationToken.None);

            var failedRecord = BackupRecord.CreateFailed(
                tenantId,
                cadence,
                schemaVersion,
                dbMigrationVersion,
                businessName,
                branchCount,
                failureCode,
                failureMessage,
                startedAt,
                completedAt,
                triggeredByUserId,
                triggeredByDeviceId,
                correlationId);

            var alert = BackupAlert.Create(
                tenantId,
                failedRecord.Id,
                BackupAlertSeverity.Critical,
                "backup_failed",
                $"{cadence} backup failed ({failureCode}): {failureMessage}",
                completedAt,
                correlationId);

            await db.BackupRecords.AddAsync(failedRecord, CancellationToken.None);
            await db.BackupAlerts.AddAsync(alert, CancellationToken.None);
            await audit.WriteAsync(
                branchId: null,
                action: "backup.failed",
                entityType: nameof(BackupRecord),
                entityId: failedRecord.Id.ToString("D"),
                changes: new { failedRecord.Cadence, failedRecord.FailureCode, failedRecord.FailureMessage },
                ct: CancellationToken.None);

            await db.SaveChangesAsync(CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
        }
        catch (Exception persistEx)
        {
            _logger.LogError(persistEx, "Failed to persist backup failure alert for tenant {TenantId}.", tenantId);
        }
    }

    private async Task PersistDrillFailureAsync(
        Guid tenantId,
        Guid backupRecordId,
        string summary,
        DateTimeOffset verifiedAt,
        string correlationId)
    {
        try
        {
            await using var failScope = _scopeFactory.CreateAsyncScope();
            _ = ResolveSystemScope(failScope.ServiceProvider, tenantId);

            var db = failScope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();
            var corrAccessor = failScope.ServiceProvider.GetRequiredService<ICorrelationContextAccessor>();
            corrAccessor.CorrelationId = correlationId;
            var audit = failScope.ServiceProvider.GetRequiredService<IAuditWriter>();

            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, CancellationToken.None);

            var record = await db.BackupRecords.FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == backupRecordId, CancellationToken.None);
            if (record is not null && record.Status == BackupStatus.Succeeded)
            {
                record.RecordVerificationResult(BackupVerificationStatus.Failed, summary, verifiedAt);
            }

            var alert = BackupAlert.Create(
                tenantId,
                record?.Id,
                BackupAlertSeverity.Critical,
                "backup_restore_drill_failed",
                summary,
                verifiedAt,
                correlationId);

            await db.BackupAlerts.AddAsync(alert, CancellationToken.None);
            await audit.WriteAsync(
                branchId: null,
                action: "backup.drill_failed",
                entityType: nameof(BackupRecord),
                entityId: backupRecordId.ToString("D"),
                changes: new { Summary = summary },
                ct: CancellationToken.None);

            await db.SaveChangesAsync(CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
        }
        catch (Exception persistEx)
        {
            _logger.LogError(persistEx, "Failed to persist restore-drill failure alert for tenant {TenantId}.", tenantId);
        }
    }
}
