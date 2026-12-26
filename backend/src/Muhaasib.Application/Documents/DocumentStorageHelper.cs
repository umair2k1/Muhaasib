using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Security;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Security;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Documents;

internal static class DocumentStorageHelper
{
    public const string AttachmentPayloadKind = "document_attachment";
    private static readonly JsonSerializerOptions EnvelopeJson = new(JsonSerializerDefaults.Web);

    public static DocumentAttachmentDto ToDto(DocumentAttachment entity) => new(
        entity.Id,
        entity.BranchId,
        entity.OwnerType,
        entity.OwnerId,
        entity.DocumentKind,
        entity.OriginalFileName,
        entity.ContentType,
        entity.SizeBytes,
        entity.PlaintextSha256,
        entity.StorageBucket,
        entity.StorageKey,
        entity.StorageSha256,
        entity.IsEncrypted,
        entity.EncryptionKeyVersion,
        entity.EncryptionEnvelopeVersion,
        entity.UploadedByUserId,
        entity.UploadedByDeviceId,
        entity.OperationId,
        entity.UploadedAt,
        entity.Status,
        entity.RemovedByUserId,
        entity.RemovedByDeviceId,
        entity.RemovedAt,
        entity.RemovalReason,
        entity.ReplacedByAttachmentId);

    public static string BuildStorageKey(Guid tenantId, string ownerType, Guid ownerId, Guid attachmentId, bool encrypted)
    {
        var segment = ownerType.Trim().ToLowerInvariant().Replace('_', '-');
        var ext = encrypted ? "enc.json" : "bin";
        return $"tenants/{tenantId:D}/{segment}/{ownerId:D}/{attachmentId:D}.{ext}";
    }

    public static void EnsurePermissionForOwner(IAccessScope scope, string canonicalOwnerType, bool isWrite)
    {
        if (scope.IsOwner)
            return;

        var allowed = canonicalOwnerType switch
        {
            DocumentOwnerType.Purchase => scope.HasPermission(PermissionCatalog.PurchasesManage),
            DocumentOwnerType.PurchaseExtractionDraft => scope.HasPermission(PermissionCatalog.PurchasesManage),
            DocumentOwnerType.Expense => scope.HasPermission(PermissionCatalog.ExpensesManage),
            DocumentOwnerType.SupplierReturn => scope.HasPermission(PermissionCatalog.PurchasesManage),
            DocumentOwnerType.DebitNote => scope.HasPermission(PermissionCatalog.PurchasesManage),
            DocumentOwnerType.SaleInvoice or DocumentOwnerType.DeliveryChallan or DocumentOwnerType.PaymentReceipt => !isWrite
                || scope.HasPermission(PermissionCatalog.PosCheckout)
                || scope.HasPermission(PermissionCatalog.SalesReadAnyBranch),
            DocumentOwnerType.CreditNote => !isWrite
                || scope.HasPermission(PermissionCatalog.SalesRefund)
                || scope.HasPermission(PermissionCatalog.SalesReadAnyBranch),
            DocumentOwnerType.Report => !isWrite && scope.HasPermission(PermissionCatalog.ReportsProfitView),
            _ => false
        };

        if (!allowed)
            throw new DomainException("forbidden", "You do not have permission to access attachments for this document type.");
    }

    public static async Task<Guid?> ResolveOwnerBranchAsync(
        IAppDbContext db,
        IAccessScope scope,
        string canonicalOwnerType,
        Guid ownerId,
        CancellationToken ct)
    {
        switch (canonicalOwnerType)
        {
            case DocumentOwnerType.Purchase:
            {
                var (_, branchId) = await ResolvePurchaseInvoiceOwnerAsync(db, scope, ownerId, ct);
                return branchId;
            }
            case DocumentOwnerType.PurchaseExtractionDraft:
            {
                var draft = await db.Set<PurchaseExtractionDraft>().AsNoTracking()
                    .Where(d => d.Id == ownerId && d.TenantId == scope.TenantId)
                    .Select(d => new { d.BranchId })
                    .FirstOrDefaultAsync(ct)
                    ?? throw new DomainException("attachment_owner_not_found", $"Purchase extraction draft '{ownerId}' was not found.");
                EnsureBranchAccess(scope, draft.BranchId);
                return draft.BranchId;
            }
            case DocumentOwnerType.Expense:
            {
                var expense = await db.Set<Expense>().AsNoTracking()
                    .Where(e => e.Id == ownerId && e.TenantId == scope.TenantId)
                    .Select(e => new { e.BranchId })
                    .FirstOrDefaultAsync(ct)
                    ?? throw new DomainException("attachment_owner_not_found", $"Expense '{ownerId}' was not found.");
                if (expense.BranchId.HasValue)
                    EnsureBranchAccess(scope, expense.BranchId.Value);
                return expense.BranchId;
            }
            case DocumentOwnerType.SaleInvoice:
            {
                var sale = await db.Set<Sale>().AsNoTracking()
                    .Where(s => s.Id == ownerId && s.TenantId == scope.TenantId)
                    .Select(s => new { s.BranchId })
                    .FirstOrDefaultAsync(ct)
                    ?? throw new DomainException("attachment_owner_not_found", $"Sale '{ownerId}' was not found.");
                EnsureBranchAccess(scope, sale.BranchId);
                return sale.BranchId;
            }
            case DocumentOwnerType.SupplierReturn:
            {
                var ret = await db.Set<SupplierReturn>().AsNoTracking()
                    .Where(r => r.Id == ownerId && r.TenantId == scope.TenantId)
                    .Select(r => new { r.BranchId })
                    .FirstOrDefaultAsync(ct)
                    ?? throw new DomainException("attachment_owner_not_found", $"Supplier return '{ownerId}' was not found.");
                EnsureBranchAccess(scope, ret.BranchId);
                return ret.BranchId;
            }
            case DocumentOwnerType.CreditNote:
            {
                var cn = await db.Set<CreditNote>().AsNoTracking()
                    .Where(x => x.Id == ownerId && x.TenantId == scope.TenantId)
                    .Select(x => new { x.BranchId })
                    .FirstOrDefaultAsync(ct)
                    ?? throw new DomainException("attachment_owner_not_found", $"Credit note '{ownerId}' was not found.");
                EnsureBranchAccess(scope, cn.BranchId);
                return cn.BranchId;
            }
            case DocumentOwnerType.DebitNote:
            {
                var dn = await db.Set<DebitNote>().AsNoTracking()
                    .Where(x => x.Id == ownerId && x.TenantId == scope.TenantId)
                    .Select(x => new { x.BranchId })
                    .FirstOrDefaultAsync(ct)
                    ?? throw new DomainException("attachment_owner_not_found", $"Debit note '{ownerId}' was not found.");
                EnsureBranchAccess(scope, dn.BranchId);
                return dn.BranchId;
            }
            case DocumentOwnerType.DeliveryChallan:
            {
                var dc = await db.Set<DeliveryChallan>().AsNoTracking()
                    .Where(x => x.Id == ownerId && x.TenantId == scope.TenantId)
                    .Select(x => new { x.BranchId })
                    .FirstOrDefaultAsync(ct)
                    ?? throw new DomainException("attachment_owner_not_found", $"Delivery challan '{ownerId}' was not found.");
                EnsureBranchAccess(scope, dc.BranchId);
                return dc.BranchId;
            }
            case DocumentOwnerType.PaymentReceipt:
            {
                var pr = await db.Set<PaymentReceipt>().AsNoTracking()
                    .Where(x => x.Id == ownerId && x.TenantId == scope.TenantId)
                    .Select(x => new { x.BranchId })
                    .FirstOrDefaultAsync(ct)
                    ?? throw new DomainException("attachment_owner_not_found", $"Payment receipt '{ownerId}' was not found.");
                EnsureBranchAccess(scope, pr.BranchId);
                return pr.BranchId;
            }
            case DocumentOwnerType.Report:
            {
                // Reports are tenant-wide archives keyed by an owner-supplied or generated report GUID.
                return null;
            }
            default:
                throw new DomainValidationException("attachment_invalid_owner_type", $"Invalid document owner type '{canonicalOwnerType}'.");
        }
    }

    public static async Task<(Guid ResolvedOwnerId, Guid BranchId)> ResolvePurchaseInvoiceOwnerAsync(
        IAppDbContext db,
        IAccessScope scope,
        Guid ownerId,
        CancellationToken ct)
    {
        var invoice = await db.Set<PurchaseInvoice>().AsNoTracking()
            .Where(pi => pi.Id == ownerId && pi.TenantId == scope.TenantId)
            .Select(pi => new { pi.Id, pi.BranchId })
            .FirstOrDefaultAsync(ct);

        if (invoice is not null)
        {
            EnsureBranchAccess(scope, invoice.BranchId);
            return (invoice.Id, invoice.BranchId);
        }

        var purchase = await db.Set<Purchase>().AsNoTracking()
            .Where(p => p.Id == ownerId && p.TenantId == scope.TenantId)
            .Select(p => new { p.PurchaseInvoiceId, p.BranchId })
            .FirstOrDefaultAsync(ct)
            ?? throw new DomainException("attachment_owner_not_found", $"Purchase invoice '{ownerId}' was not found.");

        EnsureBranchAccess(scope, purchase.BranchId);
        return (purchase.PurchaseInvoiceId, purchase.BranchId);
    }

    public static void EnsureBranchAccess(IAccessScope scope, Guid? branchId)
    {
        if (branchId is null || scope.IsOwner || scope.AllBranches)
            return;

        if (!scope.BranchIds.Contains(branchId.Value))
            throw new DomainException("forbidden", "You do not have access to this branch's documents.");
    }

    public static async Task<(DocumentAttachment Entity, string Bucket, string Key)> EncryptAndUploadAsync(
        IAppDbContext db,
        IObjectStorageService storage,
        ObjectStorageOptions options,
        IHybridEncryptionService crypto,
        IAccessScope scope,
        IClientRequestContext clientContext,
        IBusinessClock clock,
        IAuditWriter audit,
        string canonicalOwnerType,
        Guid ownerId,
        Guid? branchId,
        byte[] fileBytes,
        string originalFileName,
        string declaredContentType,
        string? operationId,
        CancellationToken ct,
        Muhaasib.Application.Behaviors.TransactionPostCommitContext? postCommit = null)
    {
        var maxBytes = options.MaxAttachmentSizeBytes > 0
            ? options.MaxAttachmentSizeBytes
            : DocumentFileValidator.DefaultMaxSizeBytes;

        var plaintextSha256 = DocumentFileValidator.ValidateAndComputeSha256(fileBytes, declaredContentType, maxBytes);
        var canonicalContentType = declaredContentType.Trim().ToLowerInvariant();
        var documentKind = DocumentKind.DefaultForOwner(canonicalOwnerType);

        var activeKey = await db.Set<TenantEncryptionKey>()
            .FirstOrDefaultAsync(k => k.TenantId == scope.TenantId && k.Status == EncryptionKeyStatus.Active, ct);

        if (activeKey is null)
        {
            // Serialize first-time tenant key creation with a transaction-scoped advisory lock.
            // Paired with IReadCommittedWriteRequest on upload/archive/replace commands, a racing
            // transaction immediately observes the winner's committed key and never hits SQLSTATE 23505.
            await db.ExecuteRawSqlAsync(
                "SELECT pg_advisory_xact_lock(hashtextextended('tenant_enc_key_init:' || {0}, 0))",
                new object[] { scope.TenantId.ToString("D") },
                ct);

            activeKey = await db.Set<TenantEncryptionKey>()
                .FirstOrDefaultAsync(k => k.TenantId == scope.TenantId && k.Status == EncryptionKeyStatus.Active, ct);
        }

        if (activeKey is null)
        {
            var nextVersion = await KeyLifecycleHelper.GetNextKeyVersionAsync(db, scope.TenantId, ct);
            activeKey = await KeyLifecycleHelper.CreateNextActiveKeyAsync(
                db,
                crypto,
                scope,
                clientContext,
                clock,
                audit,
                nextVersion,
                recoveryPassphrase: null,
                auditAction: "encryption_key.initialized",
                reason: "Auto-initialized for encrypted document attachment storage",
                ct);
        }

        var tenantKey = crypto.UnwrapWithServerMasterKey(
            scope.TenantId,
            activeKey.KeyVersion,
            activeKey.MasterKeyId,
            activeKey.ServerWrappedKey);

        byte[] storedBytes;
        string envelopeVersion;
        try
        {
            RecoveryWrappingBundle? recoveryBundle = activeKey.HasRecoveryWrapping
                ? new RecoveryWrappingBundle(activeKey.RecoveryWrappedKey!, activeKey.RecoveryKdfSalt!, activeKey.RecoveryKdfParams!)
                : null;

            var envelope = crypto.EncryptPayload(
                fileBytes,
                scope.TenantId,
                activeKey.KeyVersion,
                tenantKey,
                activeKey.KeyFingerprint,
                AttachmentPayloadKind,
                clock.UtcNow,
                recoveryBundle);

            envelopeVersion = envelope.EnvelopeVersion;
            storedBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, EnvelopeJson);
        }
        finally
        {
            Array.Clear(tenantKey);
        }

        var storageSha256 = DocumentFileValidator.ComputeSha256Hex(storedBytes);
        var attachmentId = Guid.NewGuid();
        var bucket = string.IsNullOrWhiteSpace(options.DocumentsBucket) ? "muhaasib-documents" : options.DocumentsBucket;
        var storageKey = BuildStorageKey(scope.TenantId, canonicalOwnerType, ownerId, attachmentId, encrypted: true);
        var deviceId = RequestAttribution.ResolveDeviceId(scope, clientContext);

        await storage.UploadAsync(bucket, storageKey, storedBytes, "application/json", ct);
        postCommit?.EnqueueRollback(() => TryCleanupUncommittedBlobAsync(storage, bucket, storageKey));

        var entity = DocumentAttachment.Create(
            attachmentId,
            scope.TenantId,
            branchId,
            canonicalOwnerType,
            ownerId,
            documentKind,
            originalFileName,
            canonicalContentType,
            fileBytes.LongLength,
            plaintextSha256,
            bucket,
            storageKey,
            storageSha256,
            isEncrypted: true,
            activeKey.KeyVersion,
            envelopeVersion,
            scope.UserId,
            deviceId,
            operationId,
            clock.UtcNow);

        return (entity, bucket, storageKey);
    }

    public static async Task TryCleanupUncommittedBlobAsync(IObjectStorageService storage, string bucket, string key)
    {
        try
        {
            await storage.DeleteAsync(bucket, key, CancellationToken.None);
        }
        catch
        {
            // Never mask the original database/commit exception during compensating cleanup.
        }
    }

    public static async Task<byte[]> FetchAndDecryptAsync(
        IAppDbContext db,
        IObjectStorageService storage,
        IHybridEncryptionService crypto,
        DocumentAttachment attachment,
        CancellationToken ct)
    {
        var stored = await storage.GetAsync(attachment.StorageBucket, attachment.StorageKey, ct);
        if (stored is null || stored.Content.Length == 0)
        {
            throw new DomainException("attachment_storage_missing", "The archived document object could not be found in object storage.");
        }

        var actualStorageHash = DocumentFileValidator.ComputeSha256Hex(stored.Content);
        if (!string.Equals(actualStorageHash, attachment.StorageSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("attachment_integrity_failed", "Stored document checksum verification failed.");
        }

        byte[] plaintext;
        if (attachment.IsEncrypted)
        {
            var envelope = ParseEnvelope(stored.Content);
            if (envelope.TenantId != attachment.TenantId || envelope.KeyVersion != attachment.EncryptionKeyVersion)
            {
                throw new DomainException("attachment_integrity_failed", "Encrypted document envelope metadata does not match attachment record.");
            }

            var key = await db.Set<TenantEncryptionKey>().AsNoTracking()
                .FirstOrDefaultAsync(k => k.TenantId == attachment.TenantId && k.KeyVersion == attachment.EncryptionKeyVersion!.Value, ct)
                ?? throw new DomainException("encryption_key_not_found", $"Encryption key version {attachment.EncryptionKeyVersion} was not found.");

            key.EnsureUsableForServerDecryption();

            var tenantKey = crypto.UnwrapWithServerMasterKey(
                attachment.TenantId,
                key.KeyVersion,
                key.MasterKeyId,
                key.ServerWrappedKey);
            try
            {
                plaintext = crypto.DecryptPayloadWithTenantKey(envelope, tenantKey);
            }
            finally
            {
                Array.Clear(tenantKey);
            }
        }
        else
        {
            plaintext = stored.Content;
        }

        var actualPlaintextHash = DocumentFileValidator.ComputeSha256Hex(plaintext);
        if (!string.Equals(actualPlaintextHash, attachment.PlaintextSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("attachment_integrity_failed", "Decrypted document checksum verification failed.");
        }

        return plaintext;
    }

    public static EncryptedEnvelope ParseEnvelope(byte[] content)
    {
        try
        {
            return JsonSerializer.Deserialize<EncryptedEnvelope>(content, EnvelopeJson)
                ?? throw new DomainException("encrypted_envelope_invalid", "Encrypted document envelope is empty.");
        }
        catch (JsonException)
        {
            throw new DomainException("encrypted_envelope_invalid", "Encrypted document envelope JSON is malformed.");
        }
    }
}
