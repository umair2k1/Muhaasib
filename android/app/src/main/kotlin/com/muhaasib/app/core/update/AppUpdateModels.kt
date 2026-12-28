package com.muhaasib.app.core.update

import kotlinx.serialization.Serializable
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import java.io.File

@Serializable
data class AppUpdateManifest(
    val versionCode: Int,
    val versionName: String,
    val commitSha: String = "",
    val publishedAt: String = "",
    val apkUrl: String,
    val sha256: String,
    val sizeBytes: Long,
    val releaseNotes: String = "",
    val minSupportedVersionCode: Int? = null,
) {
    fun normalized(): AppUpdateManifest = copy(
        versionName = versionName.trim(),
        commitSha = commitSha.trim(),
        publishedAt = publishedAt.trim(),
        apkUrl = apkUrl.trim(),
        sha256 = sha256.trim().lowercase(java.util.Locale.ROOT),
        releaseNotes = releaseNotes.replace(CONTROL_CHARS_REGEX, " ").trim().take(MAX_RELEASE_NOTES_LENGTH),
    )

    companion object {
        const val MAX_APK_BYTES: Long = 250L * 1024L * 1024L
        const val MAX_MANIFEST_BYTES: Long = 256L * 1024L
        const val MAX_RELEASE_NOTES_LENGTH: Int = 500
        private val SHA256_HEX_REGEX = Regex("^[0-9a-fA-F]{64}$")
        private val CONTROL_CHARS_REGEX = Regex("[\\p{Cntrl}&&[^\n]]+")

        fun validate(
            raw: AppUpdateManifest,
            allowInsecureHttp: Boolean = false,
        ): Result<AppUpdateManifest> {
            val manifest = raw.normalized()
            if (manifest.versionCode <= 0) {
                return Result.failure(IllegalArgumentException("Invalid manifest versionCode: ${manifest.versionCode}"))
            }
            if (manifest.versionName.isBlank()) {
                return Result.failure(IllegalArgumentException("Manifest versionName must not be blank."))
            }
            val parsedUrl = manifest.apkUrl.toHttpUrlOrNull()
                ?: return Result.failure(IllegalArgumentException("Manifest apkUrl is not a valid HTTP(S) URL."))
            if (!parsedUrl.isHttps && !allowInsecureHttp) {
                return Result.failure(IllegalArgumentException("Manifest apkUrl must use HTTPS."))
            }
            if (parsedUrl.username.isNotEmpty() || parsedUrl.password.isNotEmpty()) {
                return Result.failure(IllegalArgumentException("Manifest apkUrl must not embed credentials."))
            }
            if (parsedUrl.encodedPath.isBlank() || parsedUrl.encodedPath == "/") {
                return Result.failure(IllegalArgumentException("Manifest apkUrl must point to an APK asset."))
            }
            if (!SHA256_HEX_REGEX.matches(manifest.sha256)) {
                return Result.failure(IllegalArgumentException("Manifest sha256 must be 64 hexadecimal characters."))
            }
            if (manifest.sizeBytes !in 1..MAX_APK_BYTES) {
                return Result.failure(IllegalArgumentException("Manifest sizeBytes is out of range: ${manifest.sizeBytes}"))
            }
            val minSupported = manifest.minSupportedVersionCode
            if (minSupported != null && minSupported <= 0) {
                return Result.failure(IllegalArgumentException("Manifest minSupportedVersionCode must be positive."))
            }
            return Result.success(manifest)
        }
    }
}

enum class AppUpdateErrorKind {
    DISABLED_FOR_DEBUG_BUILD,
    OFFLINE,
    NOT_FOUND,
    NETWORK,
    INVALID_MANIFEST,
    INSECURE_REDIRECT,
    CHECKSUM_MISMATCH,
    SIZE_MISMATCH,
    PACKAGE_MISMATCH,
    DOWNLOAD_FAILED,
    ACTIVE_WRITE_IN_FLIGHT,
    INSTALLER_UNAVAILABLE,
}

enum class AppUpdatePhase {
    IDLE,
    CHECKING,
    UP_TO_DATE,
    AVAILABLE,
    DOWNLOADING,
    READY_TO_INSTALL,
    ERROR,
}

data class AppUpdateUiState(
    val currentVersionCode: Int = 1,
    val currentVersionName: String = "",
    val phase: AppUpdatePhase = AppUpdatePhase.IDLE,
    val availableManifest: AppUpdateManifest? = null,
    val verifiedApkFile: File? = null,
    val bytesDownloaded: Long = 0L,
    val totalBytes: Long = 0L,
    val isBannerDismissed: Boolean = false,
    val needsInstallPermission: Boolean = false,
    val lastCheckedEpochMs: Long = 0L,
    val errorKind: AppUpdateErrorKind? = null,
    val errorDetail: String? = null,
) {
    val downloadFraction: Float
        get() = if (totalBytes > 0L) {
            (bytesDownloaded.toDouble() / totalBytes.toDouble()).toFloat().coerceIn(0f, 1f)
        } else {
            0f
        }

    val isBelowMinSupportedVersion: Boolean
        get() {
            val min = availableManifest?.minSupportedVersionCode ?: return false
            return currentVersionCode < min
        }

    val shouldShowBanner: Boolean
        get() = availableManifest != null &&
            !isBannerDismissed &&
            (phase == AppUpdatePhase.AVAILABLE ||
                phase == AppUpdatePhase.DOWNLOADING ||
                phase == AppUpdatePhase.READY_TO_INSTALL ||
                phase == AppUpdatePhase.ERROR)
}

enum class AppUpdateInstallOutcome {
    LAUNCHED,
    PERMISSION_REQUIRED,
    BLOCKED_BY_ACTIVE_WRITE,
    VERIFICATION_FAILED,
    INSTALLER_UNAVAILABLE,
}
