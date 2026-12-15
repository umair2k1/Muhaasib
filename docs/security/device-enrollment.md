# Device Enrollment & Revocation (`requirements.md` §18.2, §4.4)

## Overview
Muhaasib requires explicit owner authorization before any new client device (Android POS, web browser, or desktop client) can obtain access tokens or synchronize business data.

## Enrollment Lifecycle
1. **First-Device Owner Bootstrap:** When a business has zero `Approved` devices, the first successful Owner login with a non-empty `X-Device-Id` automatically enrolls and approves that bootstrap device (`device.enrolled.bootstrap` audit event).
2. **Subsequent Device Requests:** Any subsequent login from an unknown `X-Device-Id` (or explicit `POST /api/devices/enroll`) with valid user credentials records a `Pending` device entry (`device.enrollment.requested` audit event) and returns `403 Forbidden` (`device_pending_approval`) with zero access or refresh tokens issued.
3. **Online-Only Owner Approval (§4.4):** An Owner on an already-approved device reviews pending devices in `/admin/devices` (backed by `GET /api/devices`, `POST /api/devices/{id}/approve`, `POST /api/devices/{id}/reject`) and approves or rejects them. Offline sync requests (`X-Offline-Sync` / `X-Sync-Mode: offline`) are rejected by `AuthorizationBehavior` (`offline_approval_not_allowed`). Unapproved devices cannot approve themselves (`self_device_approval_not_allowed`).

## Immediate Revocation
- Owners can revoke a lost, stolen, or compromised device from another authorized device (`POST /api/devices/{id}/revoke`).
- Revocation executes atomically inside a PostgreSQL transaction:
  1. Transitions the device status to `Revoked` with revoking actor, timestamp, and reason.
  2. Revokes all active refresh tokens bound to that `device_id`.
  3. Immediately invalidates the `DeviceStatusCacheCoordinator` cache entry post-commit.
  4. Persists a `device.revoked` record in `audit_log`.
- Every authenticated MediatR request carries the JWT `device_id` claim and is checked by `TokenVersionBehavior` against both `users.token_version` and `devices.status == 'Approved'` (and matching `X-Device-Id` header if supplied). Revoked devices receive `401 device_revoked` immediately on their next API or refresh request.

## Local Data & Backup Retention Caveat (§18.2)
> **Important:** Revoking a device immediately blocks all future API access and sync from that device, **but cannot guarantee deletion of local data, cached records, or exported backups already copied to or stored on the device**. Owners should treat any exported backups or local device storage on a lost or compromised device as potentially retained and follow the key-rotation and credential-rotation procedures in §18.3.
