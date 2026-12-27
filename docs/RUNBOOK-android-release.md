# Android Release Signing & In-App Updates Runbook

This runbook documents how to maintain a **single persistent signing certificate** for Muhaasib Android releases so every update installs **in-place** without uninstalling the app, wiping offline outbox data, or triggering device re-approval (`403 device_pending_approval`).

## 1. Generate the Persistent Release Keystore (One Time)

Generate a PKCS12 keystore **outside the repository** (never commit `.jks` / `.keystore` files to git):

```bash
keytool -genkeypair \
  -v \
  -keystore ~/keys/muhaasib-release.jks \
  -storetype PKCS12 \
  -alias muhaasib-release \
  -keyalg RSA \
  -keysize 4096 \
  -validity 10000
```

> **Back up `muhaasib-release.jks`, its store password, alias, and key password offline in a password manager / encrypted vault.** Losing this keystore permanently prevents in-place upgrades to existing installs.

## 2. Configure GitHub Actions Secrets

Add all four secrets to the repository (via GitHub Settings → Secrets and variables → Actions, or `gh secret set`). Never paste secret values into chat, issues, or commits.

| Secret Name | Value |
|---|---|
| `ANDROID_KEYSTORE_BASE64` | Base64-encoded contents of `muhaasib-release.jks` (`base64 -w 0 ~/keys/muhaasib-release.jks`) |
| `ANDROID_KEYSTORE_PASSWORD` | Keystore password |
| `ANDROID_KEY_ALIAS` | Key alias (e.g. `muhaasib-release`) |
| `ANDROID_KEY_PASSWORD` | Key password (with PKCS12 this normally matches the store password) |

Example upload with `gh` (prompts interactively for passwords so they stay out of shell history):

```bash
base64 -w 0 ~/keys/muhaasib-release.jks | gh secret set ANDROID_KEYSTORE_BASE64
gh secret set ANDROID_KEY_ALIAS --body "muhaasib-release"
gh secret set ANDROID_KEYSTORE_PASSWORD
gh secret set ANDROID_KEY_PASSWORD
```

### Partial-Secret Safeguard

- **All 4 secrets set:** `.github/workflows/android-release.yml` decodes the keystore to `$RUNNER_TEMP/muhaasib-release.jks` (`chmod 600`), computes a monotonic `versionCode = 1000 + github.run_number`, builds a signed release APK (`assembleRelease`), verifies it with `apksigner verify --print-certs`, and publishes a **version-specific APK** (`muhaasib-android-v<versionCode>-a<attempt>-<shortSha>.apk`, uploaded without `--clobber`), `SHA256SUMS.txt`, and `latest.json` (uploading `latest.json` last under a single channel-wide concurrency group, failing closed on API errors, and refusing to overwrite `android-latest` with an older `versionCode`). After `latest.json` points to the new build, the `android-latest` pre-release prunes older `muhaasib-android-v*.apk` assets and stale debug fallback files (`muhaasib-android-debug.apk`, `SHA256SUMS-debug.txt`) so only the latest APK remains in pre-release; separate `v*` / `android-v*` tag releases retain their own APK permanently. The temporary keystore is deleted in an `if: always()` step.
- **0 secrets set:** The workflow emits a `::warning::` notice, falls back to building `muhaasib-android-debug.apk` + `SHA256SUMS-debug.txt`, and **does not publish `latest.json`** or overwrite a signed release's title/notes/`SHA256SUMS.txt`.
- **1–3 secrets set:** CI fails fast immediately and Gradle's `validateReleaseSigning` task fails release builds (without blocking `assembleDebug`, unit tests, or Gradle Sync).

> **Important:** Passwords (`ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_PASSWORD`) are read verbatim without trimming whitespace.

## 3. Verify Consecutive Releases Share the Same Signature

Every signed CI run prints the certificate SHA-256 fingerprint via `apksigner verify --print-certs`. You can also verify locally:

```bash
apksigner verify --print-certs muhaasib-android-v1069-a1-0c31b6c.apk
```

Consecutive releases `N` and `N+1` must show the exact same `Signer #1 certificate SHA-256 digest`, and `versionCode` must strictly increase.

## 4. Local Development Coexistence (`.dev` Suffix)

- Local `debug` builds use `applicationIdSuffix = ".dev"` (`com.muhaasib.app.dev`) and `BuildConfig.ENABLE_IN_APP_UPDATES = false`, so installing a local dev build sits **side-by-side** with the production signed release (`com.muhaasib.app`) and never offers a production APK as an upgrade to `.dev`.
- Optional local release signing: place the four properties (`ANDROID_KEYSTORE_PATH`, `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD`) in `~/.gradle/gradle.properties` (outside the repo) or export them as environment variables when running `./gradlew assembleRelease`.
- Optional version/manifest overrides: `MUHAASIB_VERSION_CODE`, `MUHAASIB_VERSION_NAME`, and `MUHAASIB_UPDATE_MANIFEST_URL`.

## 5. One-Time Transition From Old Debug APKs

Devices currently running an old CI-built `muhaasib-android-debug.apk` (signed with an ephemeral runner debug key) cannot upgrade in-place to the new persistent signed release APK because Android strictly enforces certificate continuity.

1. Ensure any pending offline outbox operations are synced before switching.
2. Perform a **single** one-time uninstall of the old debug APK and install the first signed `muhaasib-android-v<versionCode>-a<attempt>-<shortSha>.apk` (and approve the device once).
3. Every future release from `android-latest` or version tags will then upgrade **in-place** via Android's installer or the in-app updater, preserving Room/SQLCipher data, login session, offline outbox, and approved `deviceId`.

## 6. Release Manifest (`latest.json`)

Published alongside the immutable versioned APK on signed releases:

```json
{
  "versionCode": 1069,
  "versionName": "0.1.69+0c31b6c",
  "commitSha": "0c31b6c2857e8576a41b58c4253d972e64b0bbca",
  "publishedAt": "2026-12-27T00:00:00Z",
  "apkUrl": "https://github.com/umair2k1/Muhaasib/releases/download/android-latest/muhaasib-android-v1069-a1-0c31b6c.apk",
  "sha256": "<64 lowercase hex>",
  "sizeBytes": 45678901,
  "releaseNotes": "Release summary",
  "minSupportedVersionCode": null
}
```

> **Note on tagging policy:** Only push release tags (`v*` / `android-v*`) from commits that contain all current fixes on `main`. Because `android-latest` orders updates by monotonic `versionCode` (not commit ancestry), tagging an unpatched historical commit in a fresh workflow run would give it a higher `versionCode` and mirror it to `android-latest`.

> **Note on private repositories:** Already-installed APKs keep their compiled-in GitHub Releases manifest URL and the current in-app updater uses an **unauthenticated** `OkHttpClient` (never forwarding backend bearer tokens or tenant headers). Before switching this repository from public to private, ship a release that adds a supported authenticated update-client / public-mirror bootstrap URL first; otherwise existing installations will lose automatic update access.
