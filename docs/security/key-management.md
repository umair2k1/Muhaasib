# Hybrid Encryption & Key Management (`requirements.md` §18.3, §19)

## 1. Purpose & Explicit Non-E2EE Threat Model

Muhaasib uses a **hybrid encryption architecture** — explicitly **not** blanket end-to-end encryption (E2EE).

- **Structured financial records remain backend-readable:** Sales, purchases, inventory balances, pooled weighted-average cost, customer *udhaar*, *wasooli* collections, savings ledgers, and GST reports are stored and queried by the central PostgreSQL backend (`MuhaasibDbContext`) so multi-device accounting, server-side search, concurrent stock checks, and automated Hangfire reconciliation function reliably.
- **What this protects against:**
  - Network eavesdropping and tampering (TLS 1.2+/1.3 for all API, web, Android, and S3/MinIO traffic).
  - Plaintext leakage of full business backups (`#32`), sensitive purchase/expense attachments (`#27`), and local device caches/backups (`#16`) if storage media, object buckets, or lost devices are accessed offline.
  - Permanent data lock-out if a primary server or owner device is lost or destroyed (via explicit Owner Recovery Key wrapping).
- **What this does NOT claim:** A party with full runtime access to the API server's secret manager (`Encryption:MasterKey`, `Jwt:SigningKey`) and PostgreSQL database can read structured financial records and decrypt server-wrapped tenant keys (until those keys are rotated/revoked).

---

## 2. Key Hierarchy & Cryptographic Primitives

| Layer | Purpose | Algorithm & Strength | Key Generation | Storage & Protection |
|---|---|---|---|---|
| **Transport (TLS)** | API, web, Android, and S3 in transit | TLS 1.2+ / 1.3 (AEAD) | ACME / CA-issued certs | Reverse proxy / ingress TLS termination + `UseHttpsRedirection` |
| **Server Master Key (`Encryption:MasterKey`)** | Root KEK wrapping per-tenant keys | 256-bit+ secret + HKDF-SHA256 (`muhaasib:master-wrap:v1:{tenantId}:{version}:{masterKeyId}`) | CSPRNG (`openssl rand -base64 32`) by operator | Secret manager / env (`Encryption__MasterKey`, `Encryption__MasterKeyId`); **never** committed to repo or DB |
| **Tenant Key (`TenantEncryptionKey`)** | Versioned per-tenant KEK (`v1, v2, ...`) | 256-bit random key (`AES-256-GCM`) | CSPRNG via `IHybridEncryptionService.GenerateKeyBytes()` | Stored in PostgreSQL `tenant_encryption_keys` (RLS-enforced) wrapped by `Encryption:MasterKey` and optionally by Owner Recovery KEK |
| **Payload DEK** | Per-artifact key for backups (`#32`) and sensitive attachments (`#27`) | Fresh 256-bit random key (`AES-256-GCM`, 96-bit nonce, 128-bit tag) | Ephemeral CSPRNG per artifact | Embedded in `EncryptedEnvelope` (`serverWrappedPayloadKey`), bound via AAD (`tenantId\|keyVersion\|payloadKind\|envelopeVersion`) |
| **Owner Recovery KEK** | Offline disaster recovery independent of server secrets | Argon2id (`m=65536 KiB`, `t=3`, `p=4`, 16-byte CSPRNG salt) -> 256-bit KEK | Derived from Owner Recovery Passphrase (>= 12 chars / 256-bit recovery code) | Passphrase kept offline by Owner(s); `recoveryWrappedTenantKey`, salt, and KDF params stored in DB + every `EncryptedEnvelope` |
| **JWT Signing Key (`Jwt:SigningKey`)** | Access token signing | HMAC-SHA256 (>= 256-bit secret) | CSPRNG by operator | Secret manager / env (`Jwt__SigningKey`); never logged |
| **Android Local Keys (`#16`)** | Room/SQLCipher DB, local backups, token storage | AES-256-GCM master wrapping key + SQLCipher 256-bit DEK | Generated on-device | Hardware-backed **Android Keystore** (StrongBox / TEE where available, non-exportable); `EncryptedSharedPreferences` / Tink AEAD |

---

## 3. Pre-Production Key Lifecycle Procedures

### 3.1 Generation
1. **Operator secrets (before first production boot):**
   - Generate a 256-bit `Encryption:MasterKey` (`openssl rand -base64 32`), a distinct `Encryption:MasterKeyId` (e.g., `mk-prod-2026-01`), and a 256-bit `Jwt:SigningKey`.
   - Inject via deployment secret manager / environment variables (`Encryption__MasterKey`, `Encryption__MasterKeyId`, `Jwt__SigningKey`). Development fallback keys in `appsettings.Development.json` are restricted to `Development` only; non-Development environments reject key operations with `422 encryption_master_key_not_configured` if `Encryption:MasterKey` is absent.
2. **Tenant key initialization:**
   - An authenticated Owner on an approved online device (`IRequiresOwner`, `IHighImpactOperation`, `IOnlineOnlyOperation`) initializes key version `1` and configures the Owner Recovery Passphrase via `POST /api/security/keys/recovery` (or `POST /api/security/keys/rotate`).
   - Only `KeyFingerprint` (16-hex-char keyed HMAC check value), `KeyVersion`, `MasterKeyId`, `Status`, and timestamps are persisted/returned in API responses and `audit_log`; raw key bytes are cleared (`Array.Clear`) immediately after wrapping.
3. **Android device keys (`#16`):**
   - On device enrollment, the Android client generates a non-exportable AES-256-GCM wrapping key inside **Android Keystore** (`KeyGenParameterSpec` backed by StrongBox/TEE where supported, `setRandomizedEncryptionRequired(true)`), and wraps a random 256-bit SQLCipher database key and local backup key.
   - Authentication tokens (`accessToken`, `refreshToken`) are stored encrypted via Jetpack Security (`EncryptedSharedPreferences` / Tink AEAD) bound to Android Keystore — never plaintext `SharedPreferences` or world-readable files.

### 3.2 Storage
- **Server-side:** `Encryption:MasterKey` and `Jwt:SigningKey` reside only in the runtime secret store/environment variables. `tenant_encryption_keys` in PostgreSQL stores only wrapped key blobs (`server_wrapped_key`, `recovery_wrapped_key`) protected by `FORCE ROW LEVEL SECURITY` (`app.tenant_id`).
- **Offline Owner Recovery Card:** The Owner writes down or prints the Recovery Passphrase / 256-bit recovery code in a sealed physical safe or offline password manager. It is never stored in plaintext on the server, in `audit_log`, or in structured logs.
- **Verification without exposure:** Owners can verify that their stored offline Recovery Passphrase still unwraps the active key at any time via `POST /api/security/keys/recovery/verify` (verified by `KeyFingerprint` match without returning key bytes).

### 3.3 Key Backup & Automated Encrypted Backup Distribution (`#32`)
1. **Server Master Key backup:** Store an offline copy of `Encryption:MasterKey` and `Encryption:MasterKeyId` in two separate sealed locations (business owner safe + technical operator vault) so a host rebuild can unwrap historical server-side secrets.
2. **Automated encrypted backups (`ScheduledBackupJob` / `BackupArtifactService`):**
   - Hangfire runs daily (`02:00 UTC`) and weekly (`Sunday 03:00 UTC`) encrypted backups for every active business, storing **only** AES-256-GCM `EncryptedEnvelope` artifacts in `muhaasib-backups` (never plaintext JSON).
   - Inside each `EncryptedEnvelope`, the authenticated plaintext is a `BackupPackageDto` containing `BackupIntegrityMetadata` (`schemaVersion`, `dbMigrationVersion`, `tenantId`, `businessName`, `branchCount`, `exportedAt`, `cadence`, `plaintextSha256`) alongside the full `TenantBackupDto`.
   - Every `EncryptedEnvelope` embeds `serverWrappedPayloadKey` (unwrappable with `TenantEncryptionKey` + `Encryption:MasterKey`) and, when an Owner Recovery Passphrase is configured, `recoveryWrappedTenantKey` + `recoveryKdfSalt` + `recoveryKdfParams` (unwrappable offline with **only** the Owner Recovery Passphrase).
   - Approved owner devices download encrypted envelopes via `GET /api/platform/backups/{id}/download` (recording a `BackupDeliveryReceipt`, verifying ciphertext SHA-256 on read, and returning integrity metadata headers). Revoked devices (`#13`) are immediately blocked from downloading new backups and excluded from active distribution coverage.
   - Manual `POST /api/tenant/export` and `--export-backup-and-exit` remain available for operator workflows, but should be treated as sensitive plaintext archives; prefer `--export-encrypted-backup-and-exit` and `/api/platform/backups/run-now` for stored or distributed backups.
   - See [docs/RUNBOOK-backups-and-restore.md](../RUNBOOK-backups-and-restore.md) for scheduling, alerting, and restore-drill verification steps.

### 3.4 Owner Key-Recovery Procedure (Disaster Recovery)
Use this procedure when an owner loses all enrolled devices, replaces a server, or loses `Encryption:MasterKey`:
1. **Isolate compromised device (if lost/stolen):** From another authorized owner device (or after recovery), revoke the lost device via `POST /api/devices/{id}/revoke` (`#13`), blocking future API access and refresh tokens.
2. **Locate encrypted envelope & Owner Recovery Passphrase:** Retrieve the `EncryptedEnvelope` JSON file (`<envelope.json>`) plus the offline Owner Recovery Passphrase.
3. **Unwrap & decrypt offline / on a clean host via the operator CLI:**
   ```bash
   MUHAASIB_RECOVERY_PASSPHRASE="<owner-recovery-passphrase>" \
     dotnet run --project backend/src/Muhaasib.Api -- \
       --decrypt-envelope-and-exit \
       --envelope-path /path/to/envelope.json \
       --output-path /path/to/recovered-backup.json
   ```
   - Runs completely offline without database connectivity or `Encryption:MasterKey`.
   - Derives the Argon2id Recovery KEK from `recoveryKdfSalt` and `recoveryKdfParams` (bounded to supported Argon2id profiles), unwraps `TenantKey` and `PayloadDek`, verifies AES-256-GCM AAD (`tenantId|keyVersion|payloadKind|envelopeVersion`), and writes the decrypted `TenantBackupDto` JSON to `--output-path`.
4. **Restore into clean/target PostgreSQL instance:** Run `ImportTenantDataHandler` (`POST /api/tenant/import` with `Idempotency-Key`, or `--import-backup-and-exit --backup-path /path/to/recovered-backup.json`), which validates `SchemaVersion`, `TenantId`, KDF profile bounds, and all intra-tenant foreign keys before replacing tenant state inside a repeatable-read transaction.
5. **Post-recovery hardening:**
   - Enroll and approve the replacement device (`#13`).
   - Review `/admin/devices` and `/admin/users`; revoke any lost device and change passwords of affected accounts.
   - Rotate the tenant encryption key (`POST /api/security/keys/rotate` with `recoveryPassphrase`) and revoke the prior key version if compromise was suspected (`POST /api/security/keys/{version}/revoke` with `replacementRecoveryPassphrase`), then verify via `POST /api/security/keys/recovery/verify`. If the original `Encryption:MasterKey` was permanently lost, restored historical key rows retain their prior `masterKeyId` and cannot be unwrapped by the new server key; rotating immediately establishes forward server-wrapping under the replacement server's `Encryption:MasterKey`.

### 3.5 Rotation
- **Tenant Encryption Key (`TenantEncryptionKey`):**
  - Recommended cadence: every **180 days** or immediately after any suspected compromise / personnel offboarding.
  - Execute `POST /api/security/keys/rotate` (Owner-only, online-only, idempotent), supplying `recoveryPassphrase` in the request body so the new active key version retains offline recovery wrapping (if omitted, follow immediately with `POST /api/security/keys/recovery`), and confirm with `POST /api/security/keys/recovery/verify`.
  - Transitions the current `Active` key version (`vN`) to `Rotated` and creates `vN+1` as `Active` (enforced by unique partial index `ux_tenant_encryption_keys_one_active`).
  - **Zero-downtime decryption:** Historical backups and S3 attachments (`#27`) tagged with `KeyVersion = vN` continue to decrypt while `vN` is `Rotated`; all new exports and uploads use `vN+1`.
- **Server Master Key (`Encryption:MasterKey`):**
  - Move the retiring master key into `Encryption:PreviousMasterKeys:<oldMasterKeyId>`, set the new `Encryption:MasterKeyId` and `Encryption:MasterKey`, and run the operator re-wrap command to re-wrap every non-revoked `tenant_encryption_keys` row under the new active master key:
    ```bash
    STOREOS_MIGRATIONS_CONNECTION="<owner-connection-string>" \
      dotnet run --project backend/src/Muhaasib.Api -- --rewrap-master-key-and-exit
    ```
  - Verify `GET /api/security/keys` shows every non-revoked key version updated to the new `masterKeyId` before removing the retired key from `Encryption:PreviousMasterKeys` (and retain the retired entry until any in-flight `Idempotency-Key` retention window has elapsed).
- **JWT Signing Key (`Jwt:SigningKey`):**
  - Recommended cadence: every **90–180 days**. Rotate during a maintenance window or bump `users.token_version` + revoke active refresh tokens so clients re-authenticate cleanly.
- **Android Local Keys (`#16`):**
  - Rotate SQLCipher / local backup DEKs by re-wrapping under a new Keystore alias on OS security-patch upgrades or user credential reset.

### 3.6 Revocation & Compromise Handling
1. **Compromised device:** Immediately call `POST /api/devices/{id}/revoke` (`#13`) from another approved owner device, then rotate affected user passwords and call `POST /api/security/keys/{version}/revoke` (supplying `replacementRecoveryPassphrase` when revoking the `Active` key) on any key version exposed to that device, followed by `POST /api/security/keys/recovery/verify` on the replacement key.
2. **Key version revocation (`POST /api/security/keys/{version}/revoke`):**
   - Marks `vN` as `Revoked` with actor, UTC timestamp, and `RevocationReason` (audited via `encryption_key.revoked`).
   - If `vN` was `Active`, atomically issues `vN+1` as the new `Active` key (wrapped with `replacementRecoveryPassphrase` when supplied) so ongoing business operations are never deadlocked.
   - Server-side active decryption (`TenantEncryptionKey.EnsureUsableForServerDecryption()`) rejects `Revoked` key versions with `422 encryption_key_revoked`. Restoring older snapshots onto a live database where a key version has already been revoked is rejected (`409 encryption_key_revocation_rollback_not_allowed`). Emergency recovery of historical backups using an offline Owner Recovery Passphrase remains possible on distributed envelopes, subject to explicit owner audit.
3. **Retention Caveat (§18.2 / §18.3):**
   > Revocation immediately blocks future server API access, sync, and server-side decryption under revoked keys, and excludes revoked devices from future key/backup distribution. **Revocation cannot delete local databases, cached documents, or exported backups already copied onto a lost or compromised device prior to revocation.**

---

## 4. Secret Hygiene & Logging Invariant (`Invariant 17`)

- **Never log secrets:** Passwords, JWTs, refresh tokens, `Encryption:MasterKey`, `TenantEncryptionKey` bytes, `RecoveryPassphrase`, recovery codes, S3 access/secret keys, PEM private keys, and PostgreSQL URI/connection-string passwords must never appear in console logs, `audit_log`, or `client_diagnostic_reports`.
- **Enforced redaction:** `LogRedactor` (`Muhaasib.Domain/Platform/LogRedactor.cs`) scrubs sensitive property names and inline patterns (`Bearer`, JWTs, key=value pairs, PEM blocks, PostgreSQL URI passwords) across `StructuredJsonLogFormatter`, `AuditWriter`, and `UploadClientDiagnosticsHandler`.
- **Fault isolation:** Logging or diagnostic serialization failures are caught and isolated (`StructuredJsonLogFormatter`, `ObservabilityEnrichmentMiddleware`) so they never abort or roll back a valid financial transaction.
