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
import java.util.concurrent.atomic.AtomicBoolean
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.coroutines.coroutineContext

private class InsecureRedirectException(message: String) : IOException(message)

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
    private val downloadScope = CoroutineScope(SupervisorJob() + ioDispatcher)

    @Volatile
    private var activeDownloadJob: Job? = null

    @Volatile
    private var activeHttpCall: Call? = null

    @Volatile
    private var activeCancelFlag: AtomicBoolean? = null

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
        val dir = updatesDir
        if (!dir.exists()) return@withContext
        val canonicalDir = runCatching { dir.canonicalFile }.getOrNull() ?: return@withContext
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
                if (activeDownloadJob?.isActive != true) {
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
            if (activeDownloadJob?.isActive == true) {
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
                    if (manifest.versionCode <= currentVersionCode) {
                        cleanupOldApks(keepApkName = null)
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
                        preferences.clearDismissedIfOlderThan(manifest.versionCode)
                        val dismissed = !force && preferences.dismissedVersionCode == manifest.versionCode
                        val existingFile = apkFileForVersion(manifest.versionCode)
                        val hasVerifiedExisting = withContext(ioDispatcher) {
                            existingFile.isFile &&
                                existingFile.length() == manifest.sizeBytes &&
                                verifyFileSha256(existingFile, manifest.sha256) &&
                                installer.verifyPackageIdentity(existingFile, expectedPackageName)
                        }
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
        if (activeDownloadJob?.isActive == true) return activeDownloadJob
        val cancelFlag = AtomicBoolean(false)
        var createdJob: Job? = null
        val job = downloadScope.launch(start = CoroutineStart.LAZY) {
            try {
                downloadAndVerify(manifest, cancelFlag)
            } finally {
                if (activeDownloadJob === createdJob) {
                    activeDownloadJob = null
                }
                if (activeCancelFlag === cancelFlag) {
                    activeCancelFlag = null
                }
            }
        }
        createdJob = job
        activeCancelFlag = cancelFlag
        activeDownloadJob = job
        job.start()
        return job
    }

    fun cancelDownload() {
        val cancelFlag = activeCancelFlag
        val callToCancel = activeHttpCall
        val job = activeDownloadJob
        cancelFlag?.set(true)
        activeCancelFlag = null
        activeDownloadJob = null
        job?.cancel()
        if (callToCancel != null) {
            downloadScope.launch { callToCancel.cancel() }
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
        cancelFlag: AtomicBoolean = AtomicBoolean(false),
    ): Boolean = withContext(ioDispatcher) {
        downloadMutex.withLock {
            if (cancelFlag.get()) return@withLock false
            val dir = updatesDir
            if (!dir.exists() && !dir.mkdirs()) {
                if (!cancelFlag.get()) {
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
            var canStart = false
            _state.update { current ->
                canStart = false
                val currentVersion = current.availableManifest?.versionCode
                if (currentVersion != null && currentVersion > manifest.versionCode) {
                    current
                } else {
                    canStart = true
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
            }
            if (!canStart) {
                return@withLock false
            }
            if (partFile.exists()) {
                partFile.delete()
            }

            var response: Response? = null
            var succeeded = false
            try {
                response = executeWithHttpsRedirects(manifest.apkUrl, cancelFlag)
                if (cancelFlag.get()) throw CancellationException("Download cancelled")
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
                            if (cancelFlag.get()) throw CancellationException("Download cancelled")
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
                                if (!cancelFlag.get()) {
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
                succeeded = true

                // Do not overwrite state or pendingApkVersionCode if a newer manifest arrived while downloading.
                var published = false
                _state.update { current ->
                    published = false
                    val currentVersion = current.availableManifest?.versionCode
                    if (currentVersion != null && currentVersion != manifest.versionCode) {
                        current
                    } else {
                        published = true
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
                }
                if (published) {
                    cleanupOldApks(keepApkName = finalFile.name)
                    preferences.pendingApkVersionCode = manifest.versionCode
                }
                published
            } catch (ce: CancellationException) {
                throw ce
            } catch (ex: Exception) {
                if (cancelFlag.get()) {
                    return@withLock false
                }
                val (errorKind, detail) = when (ex) {
                    is InsecureRedirectException -> AppUpdateErrorKind.INSECURE_REDIRECT to null
                    is SizeMismatchException -> AppUpdateErrorKind.SIZE_MISMATCH to ex.message
                    is ChecksumMismatchException -> AppUpdateErrorKind.CHECKSUM_MISMATCH to ex.message
                    is PackageMismatchException -> AppUpdateErrorKind.PACKAGE_MISMATCH to ex.message
                    else -> AppUpdateErrorKind.DOWNLOAD_FAILED to ex.message
                }
                _state.update { current ->
                    val currentVersion = current.availableManifest?.versionCode
                    if (currentVersion != null && currentVersion != manifest.versionCode) {
                        current
                    } else {
                        current.copy(
                            phase = AppUpdatePhase.ERROR,
                            verifiedApkFile = null,
                            bytesDownloaded = 0L,
                            errorKind = errorKind,
                            errorDetail = detail,
                        )
                    }
                }
                false
            } finally {
                response?.close()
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
            response = executeWithHttpsRedirects(url, cancelFlag = null)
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

    private fun executeWithHttpsRedirects(initialUrl: String, cancelFlag: AtomicBoolean?): Response {
        var currentUrl = initialUrl.toHttpUrlOrNull()
            ?: throw IOException("Invalid URL: $initialUrl")
        repeat(MAX_REDIRECTS + 1) { hop ->
            if (cancelFlag?.get() == true) throw CancellationException("Download cancelled")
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
            if (cancelFlag != null) {
                activeHttpCall = call
                if (cancelFlag.get()) {
                    call.cancel()
                    activeHttpCall = null
                    throw CancellationException("Download cancelled")
                }
            }
            val response = try {
                call.execute()
            } catch (io: IOException) {
                if (cancelFlag?.get() == true || call.isCanceled()) {
                    throw CancellationException("Download cancelled", io)
                }
                throw io
            } finally {
                if (cancelFlag != null && activeHttpCall === call) {
                    activeHttpCall = null
                }
            }
            if (response.code in REDIRECT_CODES) {
                val location = response.header("Location")?.trim()
                response.close()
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
                return response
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
            val clean = hex.trim().lowercase()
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
