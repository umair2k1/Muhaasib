# Backups, Owner-Device Distribution & Restore Drills (`requirements.md` §19)

This runbook covers automated encrypted backups, integrity verification, owner-device distribution, failure alerting, and disaster-recovery restore drills. Pair with [key-management.md](security/key-management.md) (`#30`) and [device-enrollment.md](security/device-enrollment.md) (`#13`).

## 1. Automated Schedules (Hangfire)

Registered in `HangfireSetup` (`backend/src/Muhaasib.Api/Jobs/HangfireSetup.cs`):

| Job ID | Class | Schedule (UTC) | Purpose |
| :--- | :--- | :--- | :--- |
| `daily-encrypted-backup` | `ScheduledBackupJob.RunDailyAsync` | Daily `02:00` | Full encrypted business backup for every active tenant |
| `weekly-encrypted-backup` | `ScheduledBackupJob.RunWeeklyAsync` | Sundays `03:00` | Weekly encrypted retention snapshot for every active tenant |
| `weekly-restore-drill` | `RestoreDrillJob.RunAsync` | Sundays `04:00` | Decrypts latest backup, verifies checksums, schema/migration compatibility, and snapshot invariants |

## 2. Encrypted Artifact Format & Integrity Metadata

- Automated backups **never** upload plaintext JSON to object storage (`muhaasib-backups`).
- Each artifact is an AES-256-GCM `EncryptedEnvelope` (`envelopeVersion = "1.0"`) wrapping a `BackupPackageDto`:
  - `metadata` (`BackupIntegrityMetadata`): `schemaVersion`, `dbMigrationVersion`, `tenantId`, `businessName`, `branchCount`, `exportedAt`, `cadence`, `plaintextSha256`.
  - `backup` (`TenantBackupDto`): complete tenant data snapshot across all business modules.
- Because `BackupIntegrityMetadata` lives **inside** the AES-256-GCM authenticated payload, any tampering breaks authentication.
- `backup_records` stores the catalog record including both `plaintext_sha256` and `ciphertext_sha256`, `encryption_key_version`, `has_recovery_wrapping`, and restore-drill verification timestamps/status.
- `backup_records`, `backup_alerts`, and `backup_delivery_receipts` are intentionally **preserved** across `delete_tenant_data_for_restore` (like `audit_log`) so restoring an older snapshot never wipes backup history or failure alerts.

## 3. Owner-Device Distribution & Revocation Handling

- All `/api/platform/backups/*` endpoints enforce live database **Owner** status (`IRequiresOwner`) and approved non-revoked device authentication (`#13`).
- `GET /api/platform/backups/status` returns:
  - Latest daily, weekly, succeeded, and verified backups
  - Recovery-key readiness (`recoveryKeyConfigured`)
  - Unacknowledged failure alerts (`unacknowledgedAlertCount`, `unacknowledgedAlerts`)
  - Active approved owner devices with download coverage (`hasDownloadedLatest`, `lastDownloadedAt`)
  - Count of revoked devices (`revokedDeviceCount`) explicitly excluded from distribution
- `GET /api/platform/backups/{id}/download`:
  - Verifies ciphertext SHA-256 against `backup_records.ciphertext_sha256` before streaming bytes
  - Emits integrity headers (`X-Backup-Plaintext-Sha256`, `X-Backup-Ciphertext-Sha256`, `X-Backup-Schema-Version`, `X-Backup-Db-Migration`, `X-Backup-Key-Version`, `X-Backup-Has-Recovery-Key`)
  - Records a `BackupDeliveryReceipt` and writes `backup.downloaded` to `audit_log`
- **Replacement / Lost Device Flow (`#13` + `#30` + `#32`):**
  1. Revoke the lost device immediately via `POST /api/devices/{id}/revoke`. It is immediately blocked from future backup downloads and excluded from active distribution status.
  2. Enroll and approve the replacement owner device.
  3. If `Encryption:MasterKey` or server is also lost, decrypt the distributed encrypted envelope offline using the Owner Recovery Passphrase:
     ```bash
     MUHAASIB_RECOVERY_PASSPHRASE="<owner-recovery-passphrase>" \
       dotnet run --project backend/src/Muhaasib.Api -- \
         --decrypt-envelope-and-exit \
         --envelope-path /path/to/backup.envelope.json \
         --output-path /path/to/recovered-package.json
     ```
  4. Verify integrity metadata, schema version, and migration compatibility before restoring:
     ```bash
     dotnet run --project backend/src/Muhaasib.Api -- \
       --verify-backup-and-exit \
       --backup-path /path/to/recovered-package.json
     ```
  5. Restore into the target PostgreSQL database (aborts loudly on schema, migration, tenant, or checksum mismatch before modifying live data):
     ```bash
     STOREOS_MIGRATIONS_CONNECTION="<owner-connection-string>" \
       dotnet run --project backend/src/Muhaasib.Api -- \
         --import-backup-and-exit \
         --backup-path /path/to/recovered-package.json
     ```
  6. Rotate tenant encryption key (`POST /api/security/keys/rotate`) and verify recovery (`POST /api/security/keys/recovery/verify`).

> **Retention Caveat (§18.2 / §19):** Device revocation blocks future downloads and server decryption under revoked keys, but cannot delete encrypted envelopes already downloaded onto a lost device prior to revocation.
>
> **Post-Restore Key Dependency Note:** Restoring an older snapshot replaces `tenant_encryption_keys` with the snapshot's key rows (while preserving `backup_records`, `backup_alerts`, and `backup_delivery_receipts`). If newer backups were created under a rotated key version absent from the older snapshot, those newer backups remain decryptable offline via Owner Recovery Passphrase (when recovery-wrapped) and will report `backup_encryption_key_unavailable` on server drills until the key version is present. Always take a fresh encrypted backup immediately after restore and key rotation.
>
> **Download Receipt Semantics:** `BackupDeliveryReceipt` records server-side download initiation after passing SHA-256 verification and authorization checks. An interrupted network transfer can still record a server-side receipt; confirm full file arrival on the owner device.

## 4. Restore-Drill Modes & Attachment Store Readiness

- Every restore drill verifies ciphertext SHA-256, AES-256-GCM decryption, plaintext SHA-256, schema/migration compatibility, snapshot invariants (non-negative stock), and **every referenced `DocumentAttachment` object's existence and `storageSha256` in object storage**.
- When `Backups:ScratchRestoreConnectionString` is configured (isolated scratch PostgreSQL database), `RestoreDrillJob` and `POST /api/platform/backups/drill/run-now` execute a full `ImportTenantDataHandler` restore inside a rolled-back transaction and assert restored ledger/stock invariants (`mode=scratch_restore`). Otherwise the drill runs `mode=envelope_and_invariants`, while CI (`.github/workflows/restore-drill.yml`) performs a full post-wipe decrypt → verify → import of the exact exported envelope artifact every Sunday.
- If a tenant has no succeeded backup at all when a drill runs, a `Critical` `BackupAlert` (`backup_record_id = NULL`) is still persisted and dispatched to the webhook.

## 5. Failure Alerting

- Backup and restore-drill failures are **never silent**:
  - `BackupArtifactService` persists a failed `BackupRecord` (or marks verification `Failed`) and inserts a `Critical` `BackupAlert` in an **isolated transaction** so failures survive rollback.
  - Failure details are scrubbed via `LogRedactor.RedactText` (no secrets/keys/tokens).
  - Unacknowledged alerts surface in `GET /api/platform/backups/status` and `GET /api/platform/backups/alerts`, and owners acknowledge them via `POST /api/platform/backups/alerts/{id}/acknowledge`.
  - If `Backups:FailureAlertWebhookUrl` is configured, `WebhookBackupFailureNotifier` posts a scrubbed JSON alert payload (best-effort, network faults isolated).

## 6. Pre-Production Restore Drill Checklist

1. Ensure the CI workflow `.github/workflows/restore-drill.yml` passes cleanly on `main`.
2. Ensure `AutomatedEncryptedBackupTests` and `RestoreDrillReconciliationTests` pass against real PostgreSQL.
3. Configure `Encryption:MasterKey`, `Encryption:MasterKeyId`, and `Backups:FailureAlertWebhookUrl` in production secrets.
4. Confirm every tenant owner has configured and verified their offline Recovery Passphrase (`POST /api/security/keys/recovery/verify`).
5. Trigger one live encrypted backup (`POST /api/platform/backups/run-now`), download it on an owner device, and execute one drill (`POST /api/platform/backups/drill/run-now`).
