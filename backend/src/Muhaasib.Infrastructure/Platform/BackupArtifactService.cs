using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Platform.Backups;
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
        string? uploadedBucket = null;
        string? uploadedKey = null;

        try
        {
            // Ensure active key in its own short ReadCommitted transaction BEFORE starting the RepeatableRead snapshot.
            var activeKey = await EnsureActiveEncryptionKeyInOwnTxAsync(
                tenantId, triggeredByUserId, triggeredByDeviceId, corrId, ct);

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
                await ExportAndEncryptInternalAsync(db, accessScope, tenant, branchCount, dbMigrationVersion, normalizedCadence, activeKey, ct);

            var ciphertextSha256 = BackupPackageHelper.ComputeSha256Hex(envelopeBytes);
            uploadedBucket = ResolveBackupsBucket();
            uploadedKey = BuildStorageKey(tenantId, normalizedCadence, metadata.ExportedAt);

            await _objectStorage.UploadAsync(uploadedBucket, uploadedKey, envelopeBytes, "application/json", ct);

            var completedAt = _clock.UtcNow;
            var record = BackupRecord.CreateSucceeded(
                tenantId,
                normalizedCadence,
                metadata.SchemaVersion,
                metadata.DbMigrationVersion,
                metadata.BusinessName,
                metadata.BranchCount,
                uploadedBucket,
                uploadedKey,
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
            await WriteBackupCreatedAuditAsync(audit, record, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return BackupPackageHelper.ToDto(record, downloadedByCurrentDevice: false, deliveredDeviceCount: 0);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await CleanupOrphanObjectAsync(uploadedBucket, uploadedKey);
            throw;
        }
        catch (Exception ex)
        {
            await CleanupOrphanObjectAsync(uploadedBucket, uploadedKey);
            await RecordAndNotifyBackupFailureAsync(
                tenantId, normalizedCadence, dbMigrationVersion, businessName, branchCount,
                startedAt, triggeredByUserId, triggeredByDeviceId, corrId, ex);
            throw;
        }
    }

    public async Task<BackupRecordDto> CreateEncryptedBackupInCurrentTransactionAsync(
        IAppDbContext db,
        IAuditWriter audit,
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
        string? uploadedBucket = null;
        string? uploadedKey = null;

        try
        {
            var activeKey = await EnsureActiveEncryptionKeyInOwnTxAsync(
                tenantId, triggeredByUserId, triggeredByDeviceId, corrId, ct);

            await db.ExecuteRawSqlAsync("SET LOCAL app.all_branches = 'true'", Array.Empty<object>(), ct);

            var tenant = await db.Set<Tenant>().IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId, ct);
            if (tenant is null)
                throw new DomainException("backup_tenant_not_found", $"Tenant {tenantId} was not found.");

            businessName = tenant.Name;
            branchCount = await db.Set<Branch>().IgnoreQueryFilters()
                .AsNoTracking()
                .CountAsync(b => b.TenantId == tenantId, ct);
            dbMigrationVersion = db is MuhaasibDbContext efDb ? ResolveCurrentMigrationVersion(efDb) : "unknown";

            var systemScope = new BackupSystemScope(tenantId);
            var (envelopeBytes, metadata, keyVersion, hasRecoveryWrapping) =
                await ExportAndEncryptInternalAsync(db, systemScope, tenant, branchCount, dbMigrationVersion, normalizedCadence, activeKey, ct);

            var ciphertextSha256 = BackupPackageHelper.ComputeSha256Hex(envelopeBytes);
            uploadedBucket = ResolveBackupsBucket();
            uploadedKey = BuildStorageKey(tenantId, normalizedCadence, metadata.ExportedAt);

            await _objectStorage.UploadAsync(uploadedBucket, uploadedKey, envelopeBytes, "application/json", ct);

            var completedAt = _clock.UtcNow;
            var record = BackupRecord.CreateSucceeded(
                tenantId,
                normalizedCadence,
                metadata.SchemaVersion,
                metadata.DbMigrationVersion,
                metadata.BusinessName,
                metadata.BranchCount,
                uploadedBucket,
                uploadedKey,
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

            // Persisted in caller's transaction so BackupRecord and IdempotencyRecord commit atomically.
            await db.Set<BackupRecord>().AddAsync(record, ct);
            await WriteBackupCreatedAuditAsync(audit, record, ct);
            await db.SaveChangesAsync(ct);

            return BackupPackageHelper.ToDto(record, downloadedByCurrentDevice: false, deliveredDeviceCount: 0);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await CleanupOrphanObjectAsync(uploadedBucket, uploadedKey);
            throw;
        }
        catch (Exception ex)
        {
            await CleanupOrphanObjectAsync(uploadedBucket, uploadedKey);
            await RecordAndNotifyBackupFailureAsync(
                tenantId, normalizedCadence, dbMigrationVersion, businessName, branchCount,
                startedAt, triggeredByUserId, triggeredByDeviceId, corrId, ex);
            throw;
        }
    }

    public async Task<(byte[] EnvelopeBytes, BackupIntegrityMetadata Metadata, int KeyVersion, bool HasRecoveryWrapping)> BuildEncryptedEnvelopeAsync(
        Guid tenantId,
        string cadence,
        CancellationToken ct = default)
    {
        var normalizedCadence = BackupCadence.Normalize(cadence);
        var activeKey = await EnsureActiveEncryptionKeyInOwnTxAsync(tenantId, null, null, Guid.NewGuid().ToString("D"), ct);

        await using var workScope = _scopeFactory.CreateAsyncScope();
        var accessScope = ResolveSystemScope(workScope.ServiceProvider, tenantId);
        var db = workScope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();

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
            db, accessScope, tenant, branchCount, dbMigrationVersion, normalizedCadence, activeKey, ct);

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
            ResolveSystemScope(workScope.ServiceProvider, tenantId);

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

            var maxBytes = _backupOptions.MaxBackupArtifactBytes;
            if (maxBytes > 0 && record.SizeBytes.HasValue && record.SizeBytes.Value > maxBytes)
                throw new DomainException("backup_artifact_too_large", $"Encrypted backup exceeds configured maximum drill size ({maxBytes} bytes).");

            var stored = await _objectStorage.GetAsync(record.StorageBucket, record.StorageKey, ct);
            if (stored is null || stored.Content.Length == 0)
                throw new DomainException("backup_integrity_check_failed", "Encrypted backup artifact is missing from object storage.");

            if (maxBytes > 0 && stored.Content.LongLength > maxBytes)
                throw new DomainException("backup_artifact_too_large", $"Encrypted backup exceeds configured maximum drill size ({maxBytes} bytes).");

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
            var verifiedAttachments = await VerifyDocumentAttachmentsAsync(backup, ct);

            string drillMode;
            if (!string.IsNullOrWhiteSpace(_backupOptions.ScratchRestoreConnectionString))
            {
                await RunScratchDatabaseRestoreAsync(backup, _backupOptions.ScratchRestoreConnectionString, ct);
                drillMode = "scratch_restore";
            }
            else
            {
                drillMode = "envelope_and_invariants";
            }

            var summary = $"Verified encrypted backup (mode={drillMode}, schema={backup.SchemaVersion}, migration={metadata?.DbMigrationVersion ?? record.DbMigrationVersion}, key=v{envelope.KeyVersion}, branches={backup.Branches.Length}, products={backup.Products.Length}, sales={backup.Sales.Length}, attachments={verifiedAttachments}).";
            record.RecordVerificationResult(BackupVerificationStatus.Passed, summary, verifiedAt);

            await audit.WriteAsync(
                branchId: null,
                action: "backup.drill_passed",
                entityType: nameof(BackupRecord),
                entityId: record.Id.ToString("D"),
                changes: new
                {
                    Mode = drillMode,
                    record.Cadence,
                    record.SchemaVersion,
                    record.DbMigrationVersion,
                    KeyVersion = envelope.KeyVersion,
                    HasRecoveryWrapping = !string.IsNullOrWhiteSpace(envelope.RecoveryWrappedTenantKey),
                    VerifiedAttachments = verifiedAttachments,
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
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // Preserve a concurrently committed verification rather than overwriting it with a false failure alert.
            _logger.LogWarning(ex, "Concurrent update while recording restore drill result for tenant {TenantId} backup {BackupId}.", tenantId, record?.Id);
            throw new DomainException("backup_drill_conflict", "Another restore drill updated this backup concurrently. Please retry.");
        }
        catch (Exception ex)
        {
            var code = ex is DomainException de ? de.Code : "backup_drill_failed";
            var summary = LogRedactor.RedactText($"Restore drill failed ({code}): {ex.Message}");

            await PersistDrillFailureAsync(tenantId, record?.Id, summary, verifiedAt, corrId);
            await _failureNotifier.NotifyFailureAsync(
                tenantId,
                "backup_restore_drill_failed",
                BackupAlertSeverity.Critical,
                summary,
                corrId,
                verifiedAt,
                CancellationToken.None);

            if (record is not null)
            {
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

    private async Task VerifyDocumentAttachmentObjectAsync(string bucket, string key, string? expectedSha256, CancellationToken ct)
    {
        var obj = await _objectStorage.GetAsync(bucket, key, ct);
        if (obj is null || obj.Content.Length == 0)
        {
            throw new DomainException(
                "backup_integrity_check_failed",
                $"Referenced document attachment '{bucket}/{key}' is missing from object storage.");
        }

        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            var actual = BackupPackageHelper.ComputeSha256Hex(obj.Content);
            if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new DomainException(
                    "backup_integrity_check_failed",
                    $"Referenced document attachment '{bucket}/{key}' failed SHA-256 verification.");
            }
        }
    }

    private async Task<int> VerifyDocumentAttachmentsAsync(TenantBackupDto backup, CancellationToken ct)
    {
        if (backup.DocumentAttachments is null || backup.DocumentAttachments.Length == 0)
            return 0;

        var checkedCount = 0;
        foreach (var raw in backup.DocumentAttachments)
        {
            if (raw is not JsonElement el || el.ValueKind != JsonValueKind.Object)
                continue;

            var bucket = el.TryGetProperty("storageBucket", out var bProp) ? bProp.GetString() : null;
            var key = el.TryGetProperty("storageKey", out var kProp) ? kProp.GetString() : null;
            var storageSha = el.TryGetProperty("storageSha256", out var sProp) ? sProp.GetString() : null;

            if (string.IsNullOrWhiteSpace(bucket) || string.IsNullOrWhiteSpace(key))
                continue;

            await VerifyDocumentAttachmentObjectAsync(bucket, key, storageSha, ct);
            checkedCount++;
        }

        return checkedCount;
    }

    private async Task RunScratchDatabaseRestoreAsync(TenantBackupDto backup, string scratchConnectionString, CancellationToken ct)
    {
        var opts = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(scratchConnectionString)
            .Options;

        var scratchScope = new BackupSystemScope(backup.TenantId);
        await using var scratchDb = new MuhaasibDbContext(opts, scratchScope);

        await using var tx = await scratchDb.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        try
        {
            await scratchDb.ExecuteRawSqlAsync(
                "SELECT set_config('app.tenant_id', {0}, true)",
                new object[] { backup.TenantId.ToString("D") },
                ct);

            var handler = new ImportTenantDataHandler(scratchDb, scratchScope, _clock, objectStorage: _objectStorage);
            var importResult = await handler.Handle(new ImportTenantDataCommand(backup), ct);
            if (!importResult.Success)
                throw new DomainException("backup_integrity_check_failed", $"Scratch restore failed: {importResult.ErrorMessage}");

            // Validate core restored invariants inside the scratch transaction before rolling back.
            var negativeStockCount = await scratchDb.BranchInventories.IgnoreQueryFilters()
                .CountAsync(bi => bi.TenantId == backup.TenantId && bi.StockQty < 0, ct);
            if (negativeStockCount > 0)
                throw new DomainException("backup_integrity_check_failed", $"Scratch restore contains {negativeStockCount} negative stock row(s).");

            var customerLedgerEntries = await scratchDb.CustomerLedgerEntries.IgnoreQueryFilters()
                .Where(e => e.TenantId == backup.TenantId)
                .CountAsync(ct);
            var supplierLedgerEntries = await scratchDb.SupplierLedgerEntries.IgnoreQueryFilters()
                .Where(e => e.TenantId == backup.TenantId)
                .CountAsync(ct);

            if (customerLedgerEntries != backup.CustomerLedgerEntries.Length)
                throw new DomainException("backup_integrity_check_failed", "Scratch restore customer ledger entry count mismatch.");
            if (supplierLedgerEntries != backup.SupplierLedgerEntries.Length)
                throw new DomainException("backup_integrity_check_failed", "Scratch restore supplier ledger entry count mismatch.");

            // Always roll back the scratch transaction so scratch restore leaves zero residue.
            await tx.RollbackAsync(CancellationToken.None);
        }
        catch
        {
            try { await tx.RollbackAsync(CancellationToken.None); } catch { /* already aborted */ }
            throw;
        }
    }

    private async Task<(byte[] EnvelopeBytes, BackupIntegrityMetadata Metadata, int KeyVersion, bool HasRecoveryWrapping)>
        ExportAndEncryptInternalAsync(
            IAppDbContext db,
            IAccessScope accessScope,
            Tenant tenant,
            int branchCount,
            string dbMigrationVersion,
            string cadence,
            TenantEncryptionKey activeKey,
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

    private async Task<TenantEncryptionKey> EnsureActiveEncryptionKeyInOwnTxAsync(
        Guid tenantId,
        Guid? triggeredByUserId,
        string? triggeredByDeviceId,
        string correlationId,
        CancellationToken ct)
    {
        await using var keyScope = _scopeFactory.CreateAsyncScope();
        ResolveSystemScope(keyScope.ServiceProvider, tenantId);
        var db = keyScope.ServiceProvider.GetRequiredService<MuhaasibDbContext>();
        var corrAccessor = keyScope.ServiceProvider.GetRequiredService<ICorrelationContextAccessor>();
        corrAccessor.CorrelationId = correlationId;
        var audit = keyScope.ServiceProvider.GetRequiredService<IAuditWriter>();

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await db.ExecuteRawSqlAsync(
            "SELECT pg_advisory_xact_lock(hashtextextended('tenant_enc_key_init:' || {0}, 0))",
            new object[] { tenantId.ToString("D") },
            ct);

        var activeKey = await db.TenantEncryptionKeys
            .AsNoTracking()
            .FirstOrDefaultAsync(k => k.TenantId == tenantId && k.Status == EncryptionKeyStatus.Active, ct);
        if (activeKey is not null)
        {
            await tx.CommitAsync(ct);
            return activeKey;
        }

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
            await tx.CommitAsync(ct);
            return key;
        }
        finally
        {
            Array.Clear(keyBytes);
        }
    }

    private async Task RecordAndNotifyBackupFailureAsync(
        Guid tenantId,
        string cadence,
        string dbMigrationVersion,
        string businessName,
        int branchCount,
        DateTimeOffset startedAt,
        Guid? triggeredByUserId,
        string? triggeredByDeviceId,
        string correlationId,
        Exception ex)
    {
        var failureCode = ex is DomainException de ? de.Code : "backup_failed";
        var failureMessage = LogRedactor.RedactText(ex.Message);
        var completedAt = _clock.UtcNow;

        await PersistBackupFailureAsync(
            tenantId, cadence, BackupConstants.CurrentSchemaVersion, dbMigrationVersion,
            businessName, branchCount, failureCode, failureMessage,
            startedAt, completedAt, triggeredByUserId, triggeredByDeviceId, correlationId);

        await _failureNotifier.NotifyFailureAsync(
            tenantId,
            "backup_failed",
            BackupAlertSeverity.Critical,
            $"{cadence} encrypted backup failed ({failureCode}): {failureMessage}",
            correlationId,
            completedAt,
            CancellationToken.None);
    }

    private async Task CleanupOrphanObjectAsync(string? bucket, string? key)
    {
        if (string.IsNullOrWhiteSpace(bucket) || string.IsNullOrWhiteSpace(key))
            return;
        try
        {
            await _objectStorage.DeleteAsync(bucket, key, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to clean up orphaned backup object {Bucket}/{Key}.", bucket, key);
        }
    }

    private string ResolveBackupsBucket() =>
        string.IsNullOrWhiteSpace(_storageOptions.BackupsBucket)
            ? BackupConstants.DefaultBackupsBucket
            : _storageOptions.BackupsBucket;

    private static string BuildStorageKey(Guid tenantId, string cadence, DateTimeOffset exportedAt) =>
        $"{tenantId:D}/{cadence.ToLowerInvariant()}/backup-{exportedAt:yyyyMMddHHmmss}-{Guid.NewGuid():N}.envelope.json";

    private static Task WriteBackupCreatedAuditAsync(IAuditWriter audit, BackupRecord record, CancellationToken ct) =>
        audit.WriteAsync(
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
        foreach (var raw in backup.BranchInventories)
        {
            if (raw is JsonElement el
                && el.TryGetProperty("stockQty", out var sq)
                && sq.ValueKind == JsonValueKind.Number
                && sq.GetDecimal() < 0m)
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
        Guid? backupRecordId,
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

            BackupRecord? record = null;
            if (backupRecordId.HasValue)
            {
                record = await db.BackupRecords.FirstOrDefaultAsync(
                    b => b.TenantId == tenantId && b.Id == backupRecordId.Value,
                    CancellationToken.None);
                if (record is not null && record.Status == BackupStatus.Succeeded)
                {
                    record.RecordVerificationResult(BackupVerificationStatus.Failed, summary, verifiedAt);
                }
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
                entityId: (backupRecordId ?? tenantId).ToString("D"),
                changes: new { Summary = summary, HasBackupRecord = record is not null },
                ct: CancellationToken.None);

            await db.SaveChangesAsync(CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
        }
        catch (Exception persistEx)
        {
            _logger.LogError(persistEx, "Failed to persist restore-drill failure alert for tenant {TenantId}.", tenantId);
        }
    }

    private sealed class BackupSystemScope : IAccessScope
    {
        public BackupSystemScope(Guid tenantId) => TenantId = tenantId;
        public Guid TenantId { get; }
        public bool HasTenantContext => true;
        public Guid UserId => Guid.Empty;
        public IReadOnlySet<Guid> BranchIds { get; } = new HashSet<Guid>();
        public bool AllBranches => true;
        public IReadOnlySet<string> Permissions { get; } = new HashSet<string> { "settings:manage" };
        public int TokenVersion => 1;
        public bool IsOwner => true;
        public bool IsAuthenticated => true;
        public bool HasBranchAccess(Guid branchId) => true;
        public bool HasPermission(string permissionCode) => true;
        public void UseAnonymousTenant(Guid tenantId) { }
        public void UseSystemContext(Guid tenantId) { }
    }
}
