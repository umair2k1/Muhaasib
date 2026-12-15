# Device Enrollment & Revocation (`requirements.md` §18.2, §4.4)

## Overview
Muhaasib requires explicit owner authorization before any new client device (Android POS, web browser, or desktop client) can obtain access tokens or synchronize business data.

## Enrollment Lifecycle
1. **First-Device Owner Bootstrap:** When a business has zero `Approved` devices, the first successful Owner login with a non-empty `X-Device-Id` automatically enrolls and approves that bootstrap device (`device.enrolled.bootstrap` audit event). If an earlier non-owner login created a `Pending` record for that device while zero `Approved` devices existed, the Owner's login upgrades that `Pending` device to `Approved`.
2. **Subsequent Device Requests:**
   - **Login (`POST /api/auth/login`):** Any login from an unknown or `Pending` `X-Device-Id` with valid credentials records a `Pending` device entry (`device.enrollment.requested` audit event) and returns `403 Forbidden` (`device_pending_approval`) with zero access or refresh tokens issued.
   - **Explicit Enrollment (`POST /api/devices/enroll`):** Submitting credentials with an optional friendly name and platform returns `200 OK` with a `DeviceEnrollmentResult` payload (status `Pending`, or `Approved` if eligible for first-owner bootstrap) so clients can register or update a device name before retrying sign-in.
3. **Online-Only Owner Approval (§4.4):** An Owner on an already-approved device reviews pending devices in `/admin/devices` (backed by `GET /api/devices`, `POST /api/devices/{id}/approve`, `POST /api/devices/{id}/reject`) and approves or rejects them. Offline sync requests (`X-Offline-Sync` / `X-Sync-Mode: offline`) are rejected by `AuthorizationBehavior` (`offline_approval_not_allowed`). Unapproved devices cannot approve themselves (`self_device_approval_not_allowed`).

## Immediate Revocation
- Owners can revoke a lost, stolen, or compromised device from another authorized device (`POST /api/devices/{id}/revoke`).
- Revocation executes atomically inside a PostgreSQL transaction:
  1. Transitions the device status to `Revoked` with revoking actor, timestamp, and reason.
  2. Revokes all active refresh tokens bound to that `device_id`.
  3. Immediately invalidates the `DeviceStatusCacheCoordinator` cache entry post-commit.
  4. Persists a `device.revoked` record in `audit_log`.
- Every authenticated MediatR request (including `GET /api/auth/me` and all business endpoints) carries the JWT `device_id` claim and is checked by `TokenVersionBehavior` against both `users.token_version` and `devices.status == 'Approved'` (and matching `X-Device-Id` header if supplied). Refresh requests (`POST /api/auth/refresh`) also enforce `device_id` and device approval before token rotation.
- **Process-local cache scope:** Revoked devices receive `401 device_revoked` on their next authenticated API or refresh request immediately after the revoking API process commits. Because `DeviceStatusCacheCoordinator` is backed by process-local `IMemoryCache`, that immediate guarantee assumes a single API process (matching the single-`api` compose deployment); in a multi-process deployment, another API process could serve a cached `Approved` status until its 30-second cache entry expires.
- **Backup restore note:** Restoring a tenant backup replaces the `devices` table with the snapshot's device states (and invalidates cached device statuses post-commit). Restoring also reinstates each user's password hash from the snapshot. Owners should review `/admin/devices` after restoring an older snapshot, re-revoke any compromised device if needed, and change the password of every user whose password changed after the snapshot was taken or who may be compromised.

## Local Data & Backup Retention Caveat (§18.2)
> **Important:** Revoking a device immediately blocks all future API access and refresh tokens bound to that device's ID (within the single-process cache scope noted above). It does not block a user with valid credentials who signs in with a different approved device ID. **Revocation also cannot guarantee deletion of local data, cached records, or exported backups already copied to or stored on the device**. Owners should treat any exported backups or local device storage on a lost or compromised device as potentially retained. Automated key- and credential-rotation procedures referenced in `requirements.md` §18.3 are not yet defined; until they are, owners should change affected user passwords and review active users and devices in `/admin`.
