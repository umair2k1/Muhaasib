package com.muhaasib.app.core.update

import android.content.Context
import com.muhaasib.app.BuildConfig
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.di.IoDispatcher
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import okhttp3.Call
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.io.IOException
import java.security.MessageDigest
import java.util.concurrent.TimeUnit
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.coroutines.coroutineContext

private class InsecureRedirectException(message: String) : IOException(message)

/**
 * Coordinates cancellation and active OkHttp [Call] ownership atomically so cancelling a download
 * cannot race against call registration and always interrupts both `execute()` and body reads.
 */
internal class DownloadCancellationToken {
    private val lock = Any()

    @Volatile
    var isCancelled: Boolean = false
        private set

    private var activeCall: Call? = null
    private var published: Boolean = false

    fun register(call: Call): Boolean = synchronized(lock) {
        if (isCancelled) {
            call.cancel()
            false
        } else {
            activeCall = call
            true
        }
    }

    fun clear(call: Call) {
        synchronized(lock) {
            if (activeCall === call) {
                activeCall = null
            }
        }
    }

    /** Returns false when the download was already cancelled, so the caller must not publish. */
    fun tryPublish(): Boolean = synchronized(lock) {
        if (isCancelled) {
            false
        } else {
            published = true
            true
        }
    }

    /** Returns active call and whether this download had already published its ready state. */
    fun cancel(): Pair<Call?, Boolean> = synchronized(lock) {
        isCancelled = true
        activeCall to published
    }
}

/**
 * Coordinates throttled update checks, HTTPS-only streaming downloads with strict byte-length,
 * SHA-256, and package-identity verification, stale APK cleanup, and active-write-guarded
 * in-place installation.
 *
 * Uses a dedicated unauthenticated [OkHttpClient] so backend bearer tokens and tenant headers
 * are never sent to GitHub Releases or external update mirrors.
 */
@Singleton
class AppUpdateManager private constructor(
    private val preferences: AppUpdatePreferences,
    private val installer: AppUpdateInstaller,
    private val activeWriteCoordinator: ActiveWriteCoordinator,
    private val isOnlineProvider: () -> Boolean,
    private val clock: ClockProvider,
    private val ioDispatcher: CoroutineDispatcher,
    private val okHttpClient: OkHttpClient,
    private val updatesDir: File,
    private val manifestUrl: String,
    private val currentVersionCode: Int,
    private val currentVersionName: String,
    private val expectedPackageName: String,
    private val updatesEnabled: Boolean,
    private val allowInsecureHttp: Boolean,
) {
    @Inject
    constructor(
        @ApplicationContext context: Context,
        preferences: AppUpdatePreferences,
        installer: AppUpdateInstaller,
        activeWriteCoordinator: ActiveWriteCoordinator,
        networkMonitor: NetworkMonitor,
        clock: ClockProvider,
        @IoDispatcher ioDispatcher: CoroutineDispatcher,
    ) : this(
        preferences = preferences,
        installer = installer,
        activeWriteCoordinator = activeWriteCoordinator,
        isOnlineProvider = { networkMonitor.isOnline.value },
        clock = clock,
        ioDispatcher = ioDispatcher,
        okHttpClient = createDefaultHttpClient(),
        updatesDir = File(context.cacheDir, UPDATES_DIR_NAME),
        manifestUrl = BuildConfig.UPDATE_MANIFEST_URL,
        currentVersionCode = BuildConfig.VERSION_CODE,
        currentVersionName = BuildConfig.VERSION_NAME,
        expectedPackageName = context.packageName,
        updatesEnabled = BuildConfig.ENABLE_IN_APP_UPDATES,
        allowInsecureHttp = false,
    )

    private val checkMutex = Mutex()
    private val downloadMutex = Mutex()
    // Serializes check/download state publication, cleanupOldApks, and pendingApkVersionCode writes.
    private val publishMutex = Mutex()
    private val downloadScope = CoroutineScope(SupervisorJob() + ioDispatcher)

    private data class ActiveDownload(val job: Job, val cancelToken: DownloadCancellationToken)

    private val downloadStateLock = Any()
    private var activeDownload: ActiveDownload? = null

    private val _state = MutableStateFlow(
        AppUpdateUiState(
            currentVersionCode = currentVersionCode,
            currentVersionName = currentVersionName,
            lastCheckedEpochMs = preferences.lastCheckEpochMs,
        ),
    )
    val state: StateFlow<AppUpdateUiState> = _state.asStateFlow()

    suspend fun onAppForeground() {
        cleanupOldApks()
        refreshInstallPermissionState()
        if (updatesEnabled) {
            checkForUpdate(force = false)
        }
    }

    fun refreshInstallPermissionState() {
        if (_state.value.needsInstallPermission && installer.canRequestPackageInstalls()) {
            _state.update { it.copy(needsInstallPermission = false) }
        }
    }

    suspend fun cleanupOldApks(keepApkName: String? = null) = withContext(ioDispatcher) {
        publishMutex.withLock {
            cleanupOldApksLocked(keepApkName = keepApkName)
        }
    }

    private fun cleanupOldApksLocked(keepApkName: String? = null) {
        val dir = updatesDir
        if (!dir.exists()) return
        val canonicalDir = runCatching { dir.canonicalFile }.getOrNull() ?: return
        val entries = dir.listFiles().orEmpty()
        var activeFileStillPresent = false
        val currentTargetName = _state.value.verifiedApkFile?.name
        for (file in entries) {
            val canonicalFile = runCatching { file.canonicalFile }.getOrNull() ?: continue
            if (canonicalFile.parentFile != canonicalDir || !file.isFile) continue
            val name = file.name
            if (keepApkName != null && name == keepApkName) {
                activeFileStillPresent = true
                continue
            }
            val partMatch = APK_PART_REGEX.matchEntire(name)
            if (partMatch != null) {
                val downloadActive = synchronized(downloadStateLock) { activeDownload?.job?.isActive == true }
                if (!downloadActive) {
                    file.delete()
                }
                continue
            }
            val apkMatch = APK_FILE_REGEX.matchEntire(name)
            if (apkMatch != null) {
                val versionCode = apkMatch.groupValues[1].toIntOrNull() ?: 0
                val isObsolete = versionCode <= currentVersionCode
                val isSuperseded = keepApkName != null && name != keepApkName
                if (isObsolete || isSuperseded) {
                    file.delete()
                } else if (name == currentTargetName) {
                    activeFileStillPresent = true
                }
            }
        }
        val pendingVersion = preferences.pendingApkVersionCode
        if (pendingVersion in 1..currentVersionCode) {
            preferences.clearPendingApk()
        }
        if (keepApkName == null && _state.value.phase == AppUpdatePhase.READY_TO_INSTALL && !activeFileStillPresent) {
            val manifest = _state.value.availableManifest
            _state.update {
                it.copy(
                    phase = if (manifest != null) AppUpdatePhase.AVAILABLE else AppUpdatePhase.IDLE,
                    verifiedApkFile = null,
                    bytesDownloaded = 0L,
                    totalBytes = manifest?.sizeBytes ?: 0L,
                )
            }
        }
    }

    suspend fun checkForUpdate(force: Boolean = false) {
        if (!checkMutex.tryLock()) return
        try {
            if (!updatesEnabled) {
                if (force) {
                    _state.update {
                        it.copy(
                            phase = AppUpdatePhase.ERROR,
                            errorKind = AppUpdateErrorKind.DISABLED_FOR_DEBUG_BUILD,
                            errorDetail = null,
                        )
                    }
                }
                return
            }

            val now = clock.nowEpochMs()
            val lastChecked = preferences.lastCheckEpochMs
            if (!force && !shouldAutoCheck(now, lastChecked)) {
                return
            }
            if (synchronized(downloadStateLock) { activeDownload?.job?.isActive == true }) {
                return
            }

            val previousManifest = _state.value.availableManifest
            val previousPhase = _state.value.phase
            val previousApk = _state.value.verifiedApkFile
            val keepReadyState = previousManifest != null &&
                previousApk != null &&
                previousPhase == AppUpdatePhase.READY_TO_INSTALL

            if (!isOnlineProvider()) {
                if (force) {
                    _state.update {
                        it.copy(
                            phase = if (keepReadyState) AppUpdatePhase.READY_TO_INSTALL else AppUpdatePhase.ERROR,
                            availableManifest = previousManifest,
                            verifiedApkFile = previousApk,
                            errorKind = AppUpdateErrorKind.OFFLINE,
                            errorDetail = null,
                        )
                    }
                }
                return
            }

            val parsedManifestUrl = manifestUrl.toHttpUrlOrNull()
            if (parsedManifestUrl == null || (!parsedManifestUrl.isHttps && !allowInsecureHttp)) {
                if (force) {
                    _state.update {
                        it.copy(
                            phase = if (keepReadyState) AppUpdatePhase.READY_TO_INSTALL else AppUpdatePhase.ERROR,
                            availableManifest = previousManifest,
                            verifiedApkFile = previousApk,
                            errorKind = AppUpdateErrorKind.INVALID_MANIFEST,
                            errorDetail = "Invalid update manifest URL.",
                        )
                    }
                }
                return
            }

            if (force || previousManifest == null) {
                _state.update {
                    it.copy(
                        phase = AppUpdatePhase.CHECKING,
                        errorKind = null,
                        errorDetail = null,
                    )
                }
            }

            val result = withContext(ioDispatcher) {
                fetchAndValidateManifest(manifestUrl)
            }
            when (result) {
                is ManifestFetchResult.Success -> {
                    val manifest = result.manifest
                    preferences.lastCheckEpochMs = now
                    val existingFile = apkFileForVersion(manifest.versionCode)
                    // Verify existing APK under publishMutex so validation, deletion, and state publish stay atomic.
                    withContext(ioDispatcher) {
                        publishMutex.withLock {
                            if (manifest.versionCode <= currentVersionCode) {
                                cleanupOldApksLocked(keepApkName = null)
                                _state.update {
                                    it.copy(
                                        phase = AppUpdatePhase.UP_TO_DATE,
                                        availableManifest = null,
                                        verifiedApkFile = null,
                                        bytesDownloaded = 0L,
                                        totalBytes = 0L,
                                        isBannerDismissed = false,
                                        needsInstallPermission = false,
                                        lastCheckedEpochMs = now,
                                        errorKind = null,
                                        errorDetail = null,
                                    )
                                }
                            } else {
                                val hasVerifiedExisting = existingFile.isFile &&
                                    existingFile.length() == manifest.sizeBytes &&
                                    verifyFileSha256(existingFile, manifest.sha256) &&
                                    installer.verifyPackageIdentity(existingFile, expectedPackageName) &&
                                    installer.verifyPackageVersionGreaterThan(existingFile, currentVersionCode.toLong())
                                preferences.clearDismissedIfOlderThan(manifest.versionCode)
                                val dismissed = !force && preferences.dismissedVersionCode == manifest.versionCode
                                if (hasVerifiedExisting) {
                                    preferences.pendingApkVersionCode = manifest.versionCode
                                    _state.update {
                                        it.copy(
                                            phase = AppUpdatePhase.READY_TO_INSTALL,
                                            availableManifest = manifest,
                                            verifiedApkFile = existingFile,
                                            bytesDownloaded = manifest.sizeBytes,
                                            totalBytes = manifest.sizeBytes,
                                            isBannerDismissed = dismissed,
                                            lastCheckedEpochMs = now,
                                            errorKind = null,
                                            errorDetail = null,
                                        )
                                    }
                                } else {
                                    if (existingFile.exists()) {
                                        existingFile.delete()
                                    }
                                    _state.update {
                                        it.copy(
                                            phase = AppUpdatePhase.AVAILABLE,
                                            availableManifest = manifest,
                                            verifiedApkFile = null,
                                            bytesDownloaded = 0L,
                                            totalBytes = manifest.sizeBytes,
                                            isBannerDismissed = dismissed,
                                            lastCheckedEpochMs = now,
                                            errorKind = null,
                                            errorDetail = null,
                                        )
                                    }
                                }
                            }
                        }
                    }
                }
                is ManifestFetchResult.Failure -> {
                    if (force) {
                        _state.update {
                            it.copy(
                                phase = if (keepReadyState) AppUpdatePhase.READY_TO_INSTALL else AppUpdatePhase.ERROR,
                                availableManifest = previousManifest,
                                verifiedApkFile = previousApk,
                                errorKind = result.kind,
                                errorDetail = result.detail,
                            )
                        }
                    } else {
                        // Automatic checks stay silent and non-blocking when offline or before first signed release.
                        _state.update {
                            it.copy(
                                phase = if (previousPhase == AppUpdatePhase.CHECKING) AppUpdatePhase.IDLE else previousPhase,
                            )
                        }
                    }
                }
            }
        } finally {
            checkMutex.unlock()
        }
    }

    fun dismissBannerForCurrentVersion() {
        val manifest = _state.value.availableManifest ?: return
        preferences.dismissedVersionCode = manifest.versionCode
        _state.update { it.copy(isBannerDismissed = true) }
    }

    fun startDownload(): Job? {
        if (!updatesEnabled) return null
        val manifest = _state.value.availableManifest ?: return null
        val jobToStart: Job
        synchronized(downloadStateLock) {
            val existing = activeDownload
            if (existing?.job?.isActive == true) return existing.job
            val cancelToken = DownloadCancellationToken()
            lateinit var entry: ActiveDownload
            val job = downloadScope.launch(start = CoroutineStart.LAZY) {
                try {
                    downloadAndVerify(manifest, cancelToken)
                } finally {
                    synchronized(downloadStateLock) {
                        if (activeDownload === entry) {
                            activeDownload = null
                        }
                    }
                }
            }
            entry = ActiveDownload(job, cancelToken)
            activeDownload = entry
            jobToStart = job
        }
        jobToStart.start()
        return jobToStart
    }

    fun cancelDownload() {
        val previous = synchronized(downloadStateLock) {
            activeDownload.also { activeDownload = null }
        } ?: return
        val (callToCancel, alreadyPublished) = previous.cancelToken.cancel()
        previous.job.cancel()
        if (callToCancel != null) {
            downloadScope.launch { callToCancel.cancel() }
        }
        if (alreadyPublished) {
            return
        }
        val manifest = _state.value.availableManifest
        _state.update {
            it.copy(
                phase = if (manifest != null) AppUpdatePhase.AVAILABLE else AppUpdatePhase.IDLE,
                bytesDownloaded = 0L,
                totalBytes = manifest?.sizeBytes ?: 0L,
                verifiedApkFile = null,
                errorKind = null,
                errorDetail = null,
            )
        }
        // Part-file deletion happens inside downloadAndVerify's finally block under downloadMutex
        // so cancelling and immediately retrying can never race on deleting the new download's file.
    }

    internal suspend fun downloadAndVerify(
        manifest: AppUpdateManifest,
        cancelToken: DownloadCancellationToken = DownloadCancellationToken(),
    ): Boolean = withContext(ioDispatcher) {
        downloadMutex.withLock {
            if (cancelToken.isCancelled) return@withLock false
            val dir = updatesDir
            if (!dir.exists() && !dir.mkdirs()) {
                if (!cancelToken.isCancelled) {
                    _state.update {
                        it.copy(
                            phase = AppUpdatePhase.ERROR,
                            errorKind = AppUpdateErrorKind.DOWNLOAD_FAILED,
                            errorDetail = "Unable to create update cache directory.",
                        )
                    }
                }
                return@withLock false
            }
            val partFile = partFileForVersion(manifest.versionCode)
            val finalFile = apkFileForVersion(manifest.versionCode)
            val canStart = publishMutex.withLock {
                val currentVersion = _state.value.availableManifest?.versionCode
                if (currentVersion != null && currentVersion > manifest.versionCode) {
                    false
                } else {
                    _state.update { current ->
                        current.copy(
                            phase = AppUpdatePhase.DOWNLOADING,
                            availableManifest = manifest,
                            verifiedApkFile = null,
                            bytesDownloaded = 0L,
                            totalBytes = manifest.sizeBytes,
                            isBannerDismissed = false,
                            errorKind = null,
                            errorDetail = null,
                        )
                    }
                    true
                }
            }
            if (!canStart) {
                return@withLock false
            }
            if (partFile.exists()) {
                partFile.delete()
            }

            var response: Response? = null
            var activeCall: Call? = null
            var succeeded = false
            try {
                val fetched = executeWithHttpsRedirects(manifest.apkUrl, cancelToken)
                response = fetched.first
                activeCall = fetched.second
                if (cancelToken.isCancelled) throw CancellationException("Download cancelled")
                if (!response.isSuccessful) {
                    throw IOException("HTTP ${response.code}")
                }
                val body = response.body ?: throw IOException("Empty download response body.")
                val contentLength = body.contentLength()
                if (contentLength > 0L && contentLength != manifest.sizeBytes) {
                    throw SizeMismatchException("Expected ${manifest.sizeBytes} bytes, server reported $contentLength.")
                }

                val digest = MessageDigest.getInstance("SHA-256")
                var written = 0L
                var lastUiUpdateMs = 0L
                var lastPercent = -1
                val buffer = ByteArray(DOWNLOAD_BUFFER_BYTES)

                body.byteStream().use { input ->
                    FileOutputStream(partFile).use { output ->
                        while (true) {
                            coroutineContext.ensureActive()
                            if (cancelToken.isCancelled) throw CancellationException("Download cancelled")
                            val read = input.read(buffer)
                            if (read == -1) break
                            written += read
                            if (written > AppUpdateManifest.MAX_APK_BYTES || written > manifest.sizeBytes) {
                                throw SizeMismatchException(
                                    "Downloaded payload exceeded expected size (${manifest.sizeBytes} bytes).",
                                )
                            }
                            output.write(buffer, 0, read)
                            digest.update(buffer, 0, read)

                            val now = clock.nowEpochMs()
                            val pct = ((written * 100L) / manifest.sizeBytes).toInt().coerceIn(0, 100)
                            if (pct != lastPercent && (now - lastUiUpdateMs >= PROGRESS_EMIT_INTERVAL_MS || pct == 100)) {
                                lastPercent = pct
                                lastUiUpdateMs = now
                                if (!cancelToken.isCancelled) {
                                    _state.update { current ->
                                        val currentVersion = current.availableManifest?.versionCode
                                        if (currentVersion != null && currentVersion != manifest.versionCode) {
                                            current
                                        } else {
                                            current.copy(bytesDownloaded = written)
                                        }
                                    }
                                }
                            }
                        }
                        output.fd.sync()
                    }
                }

                if (written != manifest.sizeBytes) {
                    throw SizeMismatchException("Downloaded $written bytes, expected ${manifest.sizeBytes}.")
                }
                val actualDigest = digest.digest()
                val expectedDigest = hexToBytes(manifest.sha256)
                if (!MessageDigest.isEqual(expectedDigest, actualDigest)) {
                    throw ChecksumMismatchException("APK SHA-256 checksum does not match release manifest.")
                }

                // Serialize APK finalization, package check, manifest/cancel check, publish, cleanup, and pendingApkVersionCode.
                publishMutex.withLock {
                    val currentVersion = _state.value.availableManifest?.versionCode
                    if (currentVersion != null && currentVersion != manifest.versionCode) {
                        false
                    } else if (!cancelToken.tryPublish()) {
                        false
                    } else {
                        if (finalFile.exists()) {
                            finalFile.delete()
                        }
                        if (!partFile.renameTo(finalFile)) {
                            throw IOException("Failed to finalize downloaded APK file.")
                        }
                        if (!installer.verifyPackageIdentity(finalFile, expectedPackageName)) {
                            finalFile.delete()
                            throw PackageMismatchException("Downloaded APK package ID does not match $expectedPackageName.")
                        }
                        if (!installer.verifyPackageVersionGreaterThan(finalFile, currentVersionCode.toLong())) {
                            finalFile.delete()
                            throw PackageMismatchException("Downloaded APK version is not newer than the installed app.")
                        }
                        succeeded = true
                        _state.update { current ->
                            current.copy(
                                phase = AppUpdatePhase.READY_TO_INSTALL,
                                availableManifest = manifest,
                                verifiedApkFile = finalFile,
                                bytesDownloaded = manifest.sizeBytes,
                                totalBytes = manifest.sizeBytes,
                                errorKind = null,
                                errorDetail = null,
                            )
                        }
                        cleanupOldApksLocked(keepApkName = finalFile.name)
                        preferences.pendingApkVersionCode = manifest.versionCode
                        true
                    }
                }
            } catch (ce: CancellationException) {
                throw ce
            } catch (ex: Exception) {
                if (cancelToken.isCancelled || activeCall?.isCanceled() == true) {
                    return@withLock false
                }
                val (errorKind, detail) = when (ex) {
                    is InsecureRedirectException -> AppUpdateErrorKind.INSECURE_REDIRECT to null
                    is SizeMismatchException -> AppUpdateErrorKind.SIZE_MISMATCH to ex.message
                    is ChecksumMismatchException -> AppUpdateErrorKind.CHECKSUM_MISMATCH to ex.message
                    is PackageMismatchException -> AppUpdateErrorKind.PACKAGE_MISMATCH to ex.message
                    else -> AppUpdateErrorKind.DOWNLOAD_FAILED to ex.message
                }
                publishMutex.withLock {
                    val currentVersion = _state.value.availableManifest?.versionCode
                    if (currentVersion == null || currentVersion == manifest.versionCode) {
                        _state.update { current ->
                            current.copy(
                                phase = AppUpdatePhase.ERROR,
                                verifiedApkFile = null,
                                bytesDownloaded = 0L,
                                errorKind = errorKind,
                                errorDetail = detail,
                            )
                        }
                    }
                }
                false
            } finally {
                response?.close()
                if (activeCall != null) {
                    cancelToken.clear(activeCall)
                }
                if (!succeeded && partFile.exists()) {
                    partFile.delete()
                }
            }
        }
    }

    suspend fun installVerifiedUpdate(
        additionalBusyCheck: suspend () -> Boolean = { false },
    ): AppUpdateInstallOutcome {
        val current = _state.value
        val manifest = current.availableManifest ?: return AppUpdateInstallOutcome.VERIFICATION_FAILED
        val apkFile = current.verifiedApkFile ?: apkFileForVersion(manifest.versionCode)

        if (activeWriteCoordinator.isBusy(additionalBusyCheck)) {
            _state.update {
                it.copy(
                    errorKind = AppUpdateErrorKind.ACTIVE_WRITE_IN_FLIGHT,
                    errorDetail = null,
                )
            }
            return AppUpdateInstallOutcome.BLOCKED_BY_ACTIVE_WRITE
        }

        // Re-verify canonical location, exact length, SHA-256, and package identity right before handoff.
        val verificationFailure = withContext(ioDispatcher) {
            val canonicalDir = runCatching { updatesDir.canonicalFile }.getOrNull()
                ?: return@withContext AppUpdateErrorKind.CHECKSUM_MISMATCH
            val canonicalFile = runCatching { apkFile.canonicalFile }.getOrNull()
                ?: return@withContext AppUpdateErrorKind.CHECKSUM_MISMATCH
            if (canonicalFile.parentFile != canonicalDir ||
                !apkFile.isFile ||
                apkFile.length() != manifest.sizeBytes ||
                !verifyFileSha256(apkFile, manifest.sha256)
            ) {
                return@withContext AppUpdateErrorKind.CHECKSUM_MISMATCH
            }
            if (!installer.verifyPackageIdentity(apkFile, expectedPackageName)) {
                return@withContext AppUpdateErrorKind.PACKAGE_MISMATCH
            }
            if (!installer.verifyPackageVersionGreaterThan(apkFile, currentVersionCode.toLong())) {
                return@withContext AppUpdateErrorKind.PACKAGE_MISMATCH
            }
            null
        }
        if (verificationFailure != null) {
            withContext(ioDispatcher) {
                if (apkFile.exists()) apkFile.delete()
            }
            preferences.clearPendingApk()
            _state.update {
                it.copy(
                    phase = AppUpdatePhase.ERROR,
                    verifiedApkFile = null,
                    bytesDownloaded = 0L,
                    errorKind = verificationFailure,
                    errorDetail = null,
                )
            }
            return AppUpdateInstallOutcome.VERIFICATION_FAILED
        }

        if (!installer.canRequestPackageInstalls()) {
            _state.update {
                it.copy(
                    needsInstallPermission = true,
                    errorKind = null,
                    errorDetail = null,
                )
            }
            installer.openUnknownSourcesSettings()
            return AppUpdateInstallOutcome.PERMISSION_REQUIRED
        }

        // Atomically guard against active checkout/sync admission and launch the package installer.
        return activeWriteCoordinator.tryRunIfIdle(
            additionalBusyCheck = additionalBusyCheck,
            onBusy = {
                _state.update {
                    it.copy(
                        errorKind = AppUpdateErrorKind.ACTIVE_WRITE_IN_FLIGHT,
                        errorDetail = null,
                    )
                }
                AppUpdateInstallOutcome.BLOCKED_BY_ACTIVE_WRITE
            },
            action = {
                val launched = installer.launchPackageInstaller(apkFile)
                if (!launched) {
                    _state.update {
                        it.copy(
                            errorKind = AppUpdateErrorKind.INSTALLER_UNAVAILABLE,
                            errorDetail = null,
                        )
                    }
                    AppUpdateInstallOutcome.INSTALLER_UNAVAILABLE
                } else {
                    _state.update {
                        it.copy(
                            needsInstallPermission = false,
                            errorKind = null,
                            errorDetail = null,
                        )
                    }
                    AppUpdateInstallOutcome.LAUNCHED
                }
            },
        )
    }

    private fun shouldAutoCheck(nowEpochMs: Long, lastCheckEpochMs: Long): Boolean {
        if (lastCheckEpochMs <= 0L) return true
        // Re-check if the device clock moved backward.
        if (nowEpochMs < lastCheckEpochMs) return true
        return (nowEpochMs - lastCheckEpochMs) >= AUTO_CHECK_INTERVAL_MS
    }

    private sealed interface ManifestFetchResult {
        data class Success(val manifest: AppUpdateManifest) : ManifestFetchResult
        data class Failure(val kind: AppUpdateErrorKind, val detail: String? = null) : ManifestFetchResult
    }

    private fun fetchAndValidateManifest(url: String): ManifestFetchResult {
        var response: Response? = null
        return try {
            response = executeWithHttpsRedirects(url, cancelToken = null).first
            if (response.code == 404) {
                return ManifestFetchResult.Failure(AppUpdateErrorKind.NOT_FOUND)
            }
            if (!response.isSuccessful) {
                return ManifestFetchResult.Failure(AppUpdateErrorKind.NETWORK, "HTTP ${response.code}")
            }
            val body = response.body
                ?: return ManifestFetchResult.Failure(AppUpdateErrorKind.INVALID_MANIFEST, "Empty response.")
            val bytes = body.byteStream().use { readBoundedBytes(it, AppUpdateManifest.MAX_MANIFEST_BYTES) }
            val text = bytes.toString(Charsets.UTF_8)
            val parsed = manifestJson.decodeFromString<AppUpdateManifest>(text)
            AppUpdateManifest.validate(parsed, allowInsecureHttp = allowInsecureHttp).fold(
                onSuccess = { ManifestFetchResult.Success(it) },
                onFailure = { ManifestFetchResult.Failure(AppUpdateErrorKind.INVALID_MANIFEST, it.message) },
            )
        } catch (_: InsecureRedirectException) {
            ManifestFetchResult.Failure(AppUpdateErrorKind.INSECURE_REDIRECT)
        } catch (ex: kotlinx.serialization.SerializationException) {
            ManifestFetchResult.Failure(AppUpdateErrorKind.INVALID_MANIFEST, ex.message)
        } catch (ex: IllegalArgumentException) {
            ManifestFetchResult.Failure(AppUpdateErrorKind.INVALID_MANIFEST, ex.message)
        } catch (ex: IOException) {
            ManifestFetchResult.Failure(AppUpdateErrorKind.NETWORK, ex.message)
        } finally {
            response?.close()
        }
    }

    private fun executeWithHttpsRedirects(
        initialUrl: String,
        cancelToken: DownloadCancellationToken?,
    ): Pair<Response, Call?> {
        var currentUrl = initialUrl.toHttpUrlOrNull()
            ?: throw IOException("Invalid URL: $initialUrl")
        repeat(MAX_REDIRECTS + 1) { hop ->
            if (cancelToken?.isCancelled == true) throw CancellationException("Download cancelled")
            if (!currentUrl.isHttps && !allowInsecureHttp) {
                throw InsecureRedirectException("Blocked non-HTTPS URL: ${currentUrl.scheme}")
            }
            if (currentUrl.username.isNotEmpty() || currentUrl.password.isNotEmpty()) {
                throw IOException("URL must not contain embedded credentials.")
            }
            val request = Request.Builder()
                .url(currentUrl)
                .header("Accept", "*/*")
                .header("Accept-Encoding", "identity")
                .build()
            val call = okHttpClient.newCall(request)
            if (cancelToken != null && !cancelToken.register(call)) {
                throw CancellationException("Download cancelled")
            }
            val response = try {
                call.execute()
            } catch (io: IOException) {
                if (cancelToken != null) {
                    cancelToken.clear(call)
                }
                if (cancelToken?.isCancelled == true || call.isCanceled()) {
                    throw CancellationException("Download cancelled", io)
                }
                throw io
            }
            if (response.code in REDIRECT_CODES) {
                val location = response.header("Location")?.trim()
                response.close()
                if (cancelToken != null) {
                    cancelToken.clear(call)
                }
                if (location.isNullOrEmpty()) {
                    throw IOException("Redirect response missing Location header.")
                }
                if (hop >= MAX_REDIRECTS) {
                    throw IOException("Too many redirects while downloading update.")
                }
                val resolved = currentUrl.resolve(location)
                    ?: throw IOException("Invalid redirect Location header.")
                if (!resolved.isHttps && !allowInsecureHttp) {
                    throw InsecureRedirectException("Blocked redirect to non-HTTPS URL.")
                }
                currentUrl = resolved
            } else {
                // Keep the call registered on cancelToken until the caller closes the response body.
                return response to if (cancelToken != null) call else null
            }
        }
        throw IOException("Too many redirects while downloading update.")
    }

    private fun apkFileForVersion(versionCode: Int): File =
        File(updatesDir, "muhaasib-$versionCode.apk")

    private fun partFileForVersion(versionCode: Int): File =
        File(updatesDir, "muhaasib-$versionCode.apk.part")

    private class SizeMismatchException(message: String) : IOException(message)
    private class ChecksumMismatchException(message: String) : IOException(message)
    private class PackageMismatchException(message: String) : IOException(message)

    companion object {
        const val UPDATES_DIR_NAME = "updates"
        const val AUTO_CHECK_INTERVAL_MS: Long = 6L * 60L * 60L * 1000L
        private const val MAX_REDIRECTS = 5
        private const val DOWNLOAD_BUFFER_BYTES = 32 * 1024
        private const val PROGRESS_EMIT_INTERVAL_MS = 100L
        private val REDIRECT_CODES = setOf(301, 302, 303, 307, 308)
        private val APK_FILE_REGEX = Regex("^muhaasib-(\\d+)\\.apk$")
        private val APK_PART_REGEX = Regex("^muhaasib-(\\d+)\\.apk\\.part$")
        private val manifestJson = Json { ignoreUnknownKeys = true }

        fun createDefaultHttpClient(): OkHttpClient = OkHttpClient.Builder()
            .followRedirects(false)
            .followSslRedirects(false)
            .connectTimeout(15, TimeUnit.SECONDS)
            .readTimeout(60, TimeUnit.SECONDS)
            .writeTimeout(15, TimeUnit.SECONDS)
            .build()

        internal fun readBoundedBytes(stream: java.io.InputStream, maxBytes: Long): ByteArray {
            val out = ByteArrayOutputStream()
            val buf = ByteArray(4096)
            var total = 0L
            while (true) {
                val read = stream.read(buf)
                if (read == -1) break
                total += read
                if (total > maxBytes) {
                    throw IOException("Update manifest exceeded maximum allowed size ($maxBytes bytes).")
                }
                out.write(buf, 0, read)
            }
            return out.toByteArray()
        }

        internal fun verifyFileSha256(file: File, expectedHex: String): Boolean {
            if (!file.isFile) return false
            val expectedBytes = runCatching { hexToBytes(expectedHex) }.getOrNull() ?: return false
            val digest = MessageDigest.getInstance("SHA-256")
            val buf = ByteArray(DOWNLOAD_BUFFER_BYTES)
            FileInputStream(file).use { input ->
                while (true) {
                    val read = input.read(buf)
                    if (read == -1) break
                    digest.update(buf, 0, read)
                }
            }
            return MessageDigest.isEqual(expectedBytes, digest.digest())
        }

        internal fun hexToBytes(hex: String): ByteArray {
            val clean = hex.trim().lowercase(java.util.Locale.ROOT)
            require(clean.length == 64) { "Expected 64-character SHA-256 hex string." }
            val result = ByteArray(32)
            for (i in 0 until 32) {
                val hi = Character.digit(clean[i * 2], 16)
                val lo = Character.digit(clean[i * 2 + 1], 16)
                require(hi >= 0 && lo >= 0) { "Invalid hex character in SHA-256 digest." }
                result[i] = ((hi shl 4) or lo).toByte()
            }
            return result
        }

        internal fun createForTesting(
            preferences: AppUpdatePreferences,
            installer: AppUpdateInstaller,
            activeWriteCoordinator: ActiveWriteCoordinator = ActiveWriteCoordinator(),
            isOnlineProvider: () -> Boolean,
            clock: ClockProvider,
            ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
            okHttpClient: OkHttpClient = createDefaultHttpClient(),
            updatesDir: File,
            manifestUrl: String,
            currentVersionCode: Int,
            currentVersionName: String,
            expectedPackageName: String = "com.muhaasib.app",
            updatesEnabled: Boolean = true,
            allowInsecureHttp: Boolean = false,
        ): AppUpdateManager = AppUpdateManager(
            preferences = preferences,
            installer = installer,
            activeWriteCoordinator = activeWriteCoordinator,
            isOnlineProvider = isOnlineProvider,
            clock = clock,
            ioDispatcher = ioDispatcher,
            okHttpClient = okHttpClient,
            updatesDir = updatesDir,
            manifestUrl = manifestUrl,
            currentVersionCode = currentVersionCode,
            currentVersionName = currentVersionName,
            expectedPackageName = expectedPackageName,
            updatesEnabled = updatesEnabled,
            allowInsecureHttp = allowInsecureHttp,
        )
    }
}
