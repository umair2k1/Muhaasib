package com.muhaasib.app

import android.content.Context
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.hasScrollToNodeAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollToNode
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.update.ActiveWriteCoordinator
import com.muhaasib.app.core.update.AppUpdateErrorKind
import com.muhaasib.app.core.update.AppUpdateInstallOutcome
import com.muhaasib.app.core.update.AppUpdateInstaller
import com.muhaasib.app.core.update.AppUpdateManager
import com.muhaasib.app.core.update.AppUpdateManifest
import com.muhaasib.app.core.update.AppUpdatePhase
import com.muhaasib.app.core.update.AppUpdatePreferences
import com.muhaasib.app.core.update.AppUpdateUiState
import com.muhaasib.app.ui.settings.SettingsAndDevicesScreen
import com.muhaasib.app.ui.settings.SettingsUiState
import com.muhaasib.app.ui.theme.MuhaasibTheme
import com.muhaasib.app.ui.update.AppUpdateBanner
import com.muhaasib.app.ui.update.AppUpdateBottomSheet
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import kotlinx.coroutines.yield
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Response
import okhttp3.ResponseBody.Companion.asResponseBody
import okhttp3.ResponseBody.Companion.toResponseBody
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okio.Buffer
import okio.buffer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.io.File
import java.security.MessageDigest
import java.util.UUID

@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class AppUpdateTests {

    @get:Rule
    val composeRule = createComposeRule()

    private lateinit var context: Context
    private lateinit var server: MockWebServer
    private lateinit var updatesDir: File
    private lateinit var prefs: AppUpdatePreferences
    private lateinit var fakeInstaller: FakeInstaller
    private var isOnline: Boolean = true
    private lateinit var fakeClock: FakeClock

    @Before
    fun setUp() {
        context = ApplicationProvider.getApplicationContext()
        context.getSharedPreferences("muhaasib_app_update_prefs", Context.MODE_PRIVATE)
            .edit().clear().commit()
        prefs = AppUpdatePreferences(context)
        fakeInstaller = FakeInstaller()
        isOnline = true
        fakeClock = FakeClock(1_700_000_000_000L)
        updatesDir = File(context.cacheDir, "updates-test-${UUID.randomUUID()}").apply { mkdirs() }
        server = MockWebServer()
        server.start()
    }

    @After
    fun tearDown() {
        server.shutdown()
        updatesDir.deleteRecursively()
    }

    private fun createManager(
        currentVersionCode: Int = 1001,
        currentVersionName: String = "0.1.1",
        allowInsecureHttp: Boolean = true,
        updatesEnabled: Boolean = true,
        expectedPackageName: String = "com.muhaasib.app",
        activeWriteCoordinator: ActiveWriteCoordinator = ActiveWriteCoordinator(),
        manifestUrl: String = server.url("/latest.json").toString(),
        okHttpClient: OkHttpClient = AppUpdateManager.createDefaultHttpClient(),
    ): AppUpdateManager = AppUpdateManager.createForTesting(
        preferences = prefs,
        installer = fakeInstaller,
        activeWriteCoordinator = activeWriteCoordinator,
        isOnlineProvider = { isOnline },
        clock = fakeClock,
        ioDispatcher = Dispatchers.IO,
        okHttpClient = okHttpClient,
        updatesDir = updatesDir,
        manifestUrl = manifestUrl,
        currentVersionCode = currentVersionCode,
        currentVersionName = currentVersionName,
        expectedPackageName = expectedPackageName,
        updatesEnabled = updatesEnabled,
        allowInsecureHttp = allowInsecureHttp,
    )

    private fun sha256Hex(bytes: ByteArray): String =
        MessageDigest.getInstance("SHA-256").digest(bytes)
            .joinToString("") { "%02x".format(it) }

    private fun manifestJson(
        versionCode: Int,
        versionName: String = "0.1.$versionCode+abc1234",
        apkUrl: String = server.url("/muhaasib-android.apk").toString(),
        sha256: String,
        sizeBytes: Long,
        releaseNotes: String = "Bug fixes and improvements",
        minSupportedVersionCode: Int? = null,
    ): String = buildString {
        append('{')
        append("\"versionCode\":$versionCode,")
        append("\"versionName\":\"$versionName\",")
        append("\"commitSha\":\"abc1234\",")
        append("\"publishedAt\":\"2026-12-27T00:00:00Z\",")
        append("\"apkUrl\":\"$apkUrl\",")
        append("\"sha256\":\"$sha256\",")
        append("\"sizeBytes\":$sizeBytes,")
        append("\"releaseNotes\":\"$releaseNotes\",")
        append("\"minSupportedVersionCode\":${minSupportedVersionCode ?: "null"},")
        append("\"futureUnknownField\":\"ignored\"")
        append('}')
    }

    @Test
    fun manifestValidation_enforcesHttpsChecksumAndBounds() {
        val validSha = "a".repeat(64)
        val valid = AppUpdateManifest(
            versionCode = 1005,
            versionName = "0.1.5+deadbee",
            apkUrl = "https://github.com/umair2k1/Muhaasib/releases/download/android-latest/muhaasib-android.apk",
            sha256 = validSha.uppercase(),
            sizeBytes = 1024L,
        )
        val normalized = AppUpdateManifest.validate(valid, allowInsecureHttp = false).getOrThrow()
        assertEquals(validSha, normalized.sha256)

        assertTrue(AppUpdateManifest.validate(valid.copy(versionCode = 0)).isFailure)
        assertTrue(AppUpdateManifest.validate(valid.copy(versionName = "   ")).isFailure)
        assertTrue(AppUpdateManifest.validate(valid.copy(apkUrl = "http://example.com/a.apk"), allowInsecureHttp = false).isFailure)
        assertTrue(AppUpdateManifest.validate(valid.copy(apkUrl = "https://user:pass@example.com/a.apk")).isFailure)
        assertTrue(AppUpdateManifest.validate(valid.copy(sha256 = "not-a-sha")).isFailure)
        assertTrue(AppUpdateManifest.validate(valid.copy(sizeBytes = 0L)).isFailure)
        assertTrue(AppUpdateManifest.validate(valid.copy(sizeBytes = AppUpdateManifest.MAX_APK_BYTES + 1L)).isFailure)
        assertTrue(AppUpdateManifest.validate(valid.copy(minSupportedVersionCode = 0)).isFailure)
    }

    @Test
    fun checkForUpdate_comparesVersionCodesAndTracksMinSupported() = runBlocking {
        val dummyBytes = "fake-apk-payload".toByteArray()
        val sha = sha256Hex(dummyBytes)

        // Same version -> UP_TO_DATE
        server.enqueue(MockResponse().setBody(manifestJson(1001, sha256 = sha, sizeBytes = dummyBytes.size.toLong())))
        val manager = createManager(currentVersionCode = 1001)
        manager.checkForUpdate(force = true)
        assertEquals(AppUpdatePhase.UP_TO_DATE, manager.state.value.phase)
        assertNull(manager.state.value.availableManifest)

        // Newer version with minSupportedVersionCode above current -> AVAILABLE + advisory
        server.enqueue(
            MockResponse().setBody(
                manifestJson(
                    versionCode = 1010,
                    sha256 = sha,
                    sizeBytes = dummyBytes.size.toLong(),
                    minSupportedVersionCode = 1005,
                ),
            ),
        )
        manager.checkForUpdate(force = true)
        assertEquals(AppUpdatePhase.AVAILABLE, manager.state.value.phase)
        assertEquals(1010, manager.state.value.availableManifest?.versionCode)
        assertTrue(manager.state.value.isBelowMinSupportedVersion)
        assertTrue(manager.state.value.shouldShowBanner)
    }

    @Test
    fun checkForUpdate_throttlesAutomaticChecksAndRespectsManualForceAndOffline() = runBlocking {
        val sha = "b".repeat(64)
        server.enqueue(MockResponse().setBody(manifestJson(1005, sha256 = sha, sizeBytes = 500L)))
        val manager = createManager(currentVersionCode = 1001)

        // First auto check hits network
        manager.checkForUpdate(force = false)
        assertEquals(1, server.requestCount)
        assertEquals(AppUpdatePhase.AVAILABLE, manager.state.value.phase)

        // Immediate second auto check is throttled
        fakeClock.now += AppUpdateManager.AUTO_CHECK_INTERVAL_MS - 1_000L
        manager.checkForUpdate(force = false)
        assertEquals(1, server.requestCount)

        // Manual check bypasses throttle
        server.enqueue(MockResponse().setBody(manifestJson(1005, sha256 = sha, sizeBytes = 500L)))
        manager.checkForUpdate(force = true)
        assertEquals(2, server.requestCount)

        // Advance past interval -> auto check runs again
        fakeClock.now += AppUpdateManager.AUTO_CHECK_INTERVAL_MS
        server.enqueue(MockResponse().setBody(manifestJson(1006, sha256 = sha, sizeBytes = 500L)))
        manager.checkForUpdate(force = false)
        assertEquals(3, server.requestCount)
        assertEquals(1006, manager.state.value.availableManifest?.versionCode)

        // Offline auto check is silent; offline manual check reports OFFLINE
        isOnline = false
        fakeClock.now += AppUpdateManager.AUTO_CHECK_INTERVAL_MS
        manager.checkForUpdate(force = false)
        assertEquals(3, server.requestCount)
        assertEquals(AppUpdatePhase.AVAILABLE, manager.state.value.phase)

        manager.checkForUpdate(force = true)
        assertEquals(AppUpdatePhase.ERROR, manager.state.value.phase)
        assertEquals(AppUpdateErrorKind.OFFLINE, manager.state.value.errorKind)
    }

    @Test
    fun downloadAndVerify_validApkPassesAndCleansOlderArtifacts() = runBlocking {
        val oldApk = File(updatesDir, "muhaasib-1000.apk").apply { writeText("old") }
        val stalePart = File(updatesDir, "muhaasib-1002.apk.part").apply { writeText("stale") }
        val payload = ByteArray(16_384) { (it % 127).toByte() }
        val sha = sha256Hex(payload)

        server.enqueue(MockResponse().setBody(manifestJson(1005, sha256 = sha, sizeBytes = payload.size.toLong())))
        server.enqueue(MockResponse().setBody(Buffer().write(payload)))

        val manager = createManager(currentVersionCode = 1001)
        manager.checkForUpdate(force = true)
        val manifest = manager.state.value.availableManifest!!
        assertTrue(manager.downloadAndVerify(manifest))

        assertEquals(AppUpdatePhase.READY_TO_INSTALL, manager.state.value.phase)
        assertEquals(1f, manager.state.value.downloadFraction, 0.001f)
        assertTrue(File(updatesDir, "muhaasib-1005.apk").isFile)
        assertFalse(oldApk.exists())
        assertFalse(stalePart.exists())
        assertFalse(File(updatesDir, "muhaasib-1005.apk.part").exists())
        assertEquals(1005, prefs.pendingApkVersionCode)

        // Active write blocks installation
        assertEquals(
            AppUpdateInstallOutcome.BLOCKED_BY_ACTIVE_WRITE,
            manager.installVerifiedUpdate(additionalBusyCheck = { true }),
        )
        assertEquals(AppUpdateErrorKind.ACTIVE_WRITE_IN_FLIGHT, manager.state.value.errorKind)
        assertTrue(fakeInstaller.launchedFiles.isEmpty())

        // Busy-check exception fails closed (blocks installation)
        assertEquals(
            AppUpdateInstallOutcome.BLOCKED_BY_ACTIVE_WRITE,
            manager.installVerifiedUpdate(additionalBusyCheck = { error("db unavailable") }),
        )
        assertEquals(AppUpdateErrorKind.ACTIVE_WRITE_IN_FLIGHT, manager.state.value.errorKind)
        assertTrue(fakeInstaller.launchedFiles.isEmpty())

        // Missing install permission opens settings and flags needsInstallPermission
        fakeInstaller.canInstall = false
        assertEquals(
            AppUpdateInstallOutcome.PERMISSION_REQUIRED,
            manager.installVerifiedUpdate(additionalBusyCheck = { false }),
        )
        assertTrue(manager.state.value.needsInstallPermission)
        assertEquals(1, fakeInstaller.settingsOpens)

        // Granting permission clears flag and launches installer
        fakeInstaller.canInstall = true
        manager.refreshInstallPermissionState()
        assertFalse(manager.state.value.needsInstallPermission)
        assertEquals(
            AppUpdateInstallOutcome.LAUNCHED,
            manager.installVerifiedUpdate(additionalBusyCheck = { false }),
        )
        assertEquals(1, fakeInstaller.launchedFiles.size)
        assertEquals("muhaasib-1005.apk", fakeInstaller.launchedFiles.single().name)
    }

    @Test
    fun checkForUpdate_disabledForDebugBuild_andOfflineCheckPreservesReadyState() = runBlocking {
        val debugManager = createManager(currentVersionCode = 1001, updatesEnabled = false)
        debugManager.checkForUpdate(force = false)
        assertEquals(0, server.requestCount)
        assertEquals(AppUpdatePhase.IDLE, debugManager.state.value.phase)

        debugManager.checkForUpdate(force = true)
        assertEquals(0, server.requestCount)
        assertEquals(AppUpdatePhase.ERROR, debugManager.state.value.phase)
        assertEquals(AppUpdateErrorKind.DISABLED_FOR_DEBUG_BUILD, debugManager.state.value.errorKind)

        val payload = "verified-apk-ready-bytes".toByteArray()
        server.enqueue(MockResponse().setBody(manifestJson(1005, sha256 = sha256Hex(payload), sizeBytes = payload.size.toLong())))
        server.enqueue(MockResponse().setBody(Buffer().write(payload)))
        val manager = createManager(currentVersionCode = 1001)
        manager.checkForUpdate(force = true)
        assertTrue(manager.downloadAndVerify(manager.state.value.availableManifest!!))
        assertEquals(AppUpdatePhase.READY_TO_INSTALL, manager.state.value.phase)

        isOnline = false
        manager.checkForUpdate(force = true)
        assertEquals(AppUpdatePhase.READY_TO_INSTALL, manager.state.value.phase)
        assertEquals(AppUpdateErrorKind.OFFLINE, manager.state.value.errorKind)
        assertEquals("muhaasib-1005.apk", manager.state.value.verifiedApkFile?.name)
    }

    @Test
    fun downloadAndVerify_packageMismatchDeletesApkAndFails() = runBlocking {
        val payload = "wrong-package-apk-bytes".toByteArray()
        val manifest = AppUpdateManifest(
            versionCode = 1011,
            versionName = "0.1.11",
            apkUrl = server.url("/wrong-pkg.apk").toString(),
            sha256 = sha256Hex(payload),
            sizeBytes = payload.size.toLong(),
        )
        fakeInstaller.packageMatches = false
        server.enqueue(MockResponse().setBody(Buffer().write(payload)))
        val manager = createManager(currentVersionCode = 1001)
        assertFalse(manager.downloadAndVerify(manifest))
        assertEquals(AppUpdatePhase.ERROR, manager.state.value.phase)
        assertEquals(AppUpdateErrorKind.PACKAGE_MISMATCH, manager.state.value.errorKind)
        assertFalse(File(updatesDir, "muhaasib-1011.apk").exists())
    }

    @Test
    fun downloadAndVerify_olderManifestDoesNotOverwriteNewerManifest() = runBlocking {
        val payloadOld = "older-apk-payload-1005".toByteArray()
        val shaOld = sha256Hex(payloadOld)
        val shaNew = "f".repeat(64)

        // Seed state with newer manifest 1006 already observed.
        server.enqueue(MockResponse().setBody(manifestJson(1006, sha256 = shaNew, sizeBytes = 500L)))
        val manager = createManager(currentVersionCode = 1001)
        manager.checkForUpdate(force = true)
        assertEquals(1006, manager.state.value.availableManifest?.versionCode)

        // Start download when manifest 1005 is active, or attempt download after 1006 is observed -> must NOT downgrade state.
        val oldManifest = AppUpdateManifest(
            versionCode = 1005,
            versionName = "0.1.5",
            apkUrl = server.url("/old.apk").toString(),
            sha256 = shaOld,
            sizeBytes = payloadOld.size.toLong(),
        )
        server.enqueue(MockResponse().setBody(Buffer().write(payloadOld)))
        assertFalse(manager.downloadAndVerify(oldManifest))
        assertEquals(1006, manager.state.value.availableManifest?.versionCode)
        assertEquals(AppUpdatePhase.AVAILABLE, manager.state.value.phase)
        assertEquals(0, prefs.pendingApkVersionCode)
    }

    @Test
    fun cancelDownload_interruptsActiveHttpCallWithoutReportingError() = runBlocking {
        val callStarted = CompletableDeferred<Unit>()
        server.enqueue(MockResponse().setBody(manifestJson(1012, sha256 = "a".repeat(64), sizeBytes = 1024L)))
        val seedClient = AppUpdateManager.createDefaultHttpClient().newBuilder()
            .addInterceptor { chain ->
                if (chain.request().url.encodedPath.endsWith(".json")) {
                    chain.proceed(chain.request())
                } else {
                    callStarted.complete(Unit)
                    while (!chain.call().isCanceled()) {
                        Thread.sleep(20L)
                    }
                    throw java.io.IOException("Canceled")
                }
            }
            .build()
        val activeManager = createManager(currentVersionCode = 1001, okHttpClient = seedClient)
        activeManager.checkForUpdate(force = true)
        val job = activeManager.startDownload()!!
        callStarted.await()
        activeManager.cancelDownload()
        job.join()
        assertEquals(AppUpdatePhase.AVAILABLE, activeManager.state.value.phase)
        assertNull(activeManager.state.value.errorKind)
        assertFalse(File(updatesDir, "muhaasib-1012.apk.part").exists())
    }

    @Test
    fun cancelDownload_interruptsBlockedResponseBodyRead() = runBlocking {
        withTimeout(10_000L) {
            val bodyReadStarted = CompletableDeferred<Unit>()
            server.enqueue(MockResponse().setBody(manifestJson(1013, sha256 = "a".repeat(64), sizeBytes = 1024L)))
            val blockingBodyClient = AppUpdateManager.createDefaultHttpClient().newBuilder()
                .addInterceptor { chain ->
                    if (chain.request().url.encodedPath.endsWith(".json")) {
                        return@addInterceptor chain.proceed(chain.request())
                    }
                    val call = chain.call()
                    val source = object : okio.Source {
                        override fun read(sink: okio.Buffer, byteCount: Long): Long {
                            bodyReadStarted.complete(Unit)
                            while (!call.isCanceled()) {
                                Thread.sleep(20L)
                            }
                            throw java.io.IOException("Body read canceled")
                        }
                        override fun timeout(): okio.Timeout = okio.Timeout.NONE
                        override fun close() = Unit
                    }
                    Response.Builder()
                        .request(chain.request())
                        .protocol(Protocol.HTTP_1_1)
                        .code(200)
                        .message("OK")
                        .body(
                            source.buffer().asResponseBody(
                                "application/vnd.android.package-archive".toMediaType(),
                                1024L,
                            ),
                        )
                        .build()
                }
                .build()
            val manager = createManager(currentVersionCode = 1001, okHttpClient = blockingBodyClient)
            manager.checkForUpdate(force = true)
            val job = manager.startDownload()!!
            bodyReadStarted.await()
            manager.cancelDownload()
            job.join()
            assertEquals(AppUpdatePhase.AVAILABLE, manager.state.value.phase)
            assertNull(manager.state.value.errorKind)
            assertFalse(File(updatesDir, "muhaasib-1013.apk.part").exists())
        }
    }

    @Test
    fun downloadAndVerify_concurrentNewerCheckPreservesNewerApkAndPendingVersion() = runBlocking {
        withTimeout(10_000L) {
            val payloadOld = "older-apk-payload-1005".toByteArray()
            val payloadNew = "newer-apk-payload-1006".toByteArray()
            val newerApk = File(updatesDir, "muhaasib-1006.apk").apply { writeBytes(payloadNew) }
            val shaOld = sha256Hex(payloadOld)
            val shaNew = sha256Hex(payloadNew)
            val manifestCalls = java.util.concurrent.atomic.AtomicInteger(0)
            val downloadInFlight = CompletableDeferred<Unit>()
            val allowDownloadToFinish = CompletableDeferred<Unit>()

            val oldManifestJson = manifestJson(
                1005,
                apkUrl = server.url("/old.apk").toString(),
                sha256 = shaOld,
                sizeBytes = payloadOld.size.toLong(),
            )
            val newManifestJson = manifestJson(
                1006,
                apkUrl = server.url("/new.apk").toString(),
                sha256 = shaNew,
                sizeBytes = payloadNew.size.toLong(),
            )
            server.dispatcher = object : okhttp3.mockwebserver.Dispatcher() {
                override fun dispatch(request: okhttp3.mockwebserver.RecordedRequest): MockResponse {
                    val path = request.path.orEmpty()
                    return when {
                        path.startsWith("/latest.json") -> {
                            val body = if (manifestCalls.incrementAndGet() == 1) oldManifestJson else newManifestJson
                            MockResponse().setBody(body)
                        }
                        path.startsWith("/old.apk") -> MockResponse().setBody(Buffer().write(payloadOld))
                        else -> MockResponse().setResponseCode(404)
                    }
                }
            }

            val interceptorClient = AppUpdateManager.createDefaultHttpClient().newBuilder()
                .addInterceptor { chain ->
                    if (chain.request().url.encodedPath.endsWith("/old.apk")) {
                        downloadInFlight.complete(Unit)
                        runBlocking { allowDownloadToFinish.await() }
                    }
                    chain.proceed(chain.request())
                }
                .build()

            val manager = createManager(currentVersionCode = 1001, okHttpClient = interceptorClient)
            manager.checkForUpdate(force = true)
            assertEquals(1005, manager.state.value.availableManifest?.versionCode)

            val oldDownloadJob = async(Dispatchers.IO) {
                manager.downloadAndVerify(manager.state.value.availableManifest!!)
            }
            try {
                downloadInFlight.await()

                // Newer check publishes 1006 (with cached verified APK) while 1005 download is still in flight.
                manager.checkForUpdate(force = true)
                assertEquals(1006, manager.state.value.availableManifest?.versionCode)
                assertEquals(AppUpdatePhase.READY_TO_INSTALL, manager.state.value.phase)
                assertEquals(1006, prefs.pendingApkVersionCode)
            } finally {
                allowDownloadToFinish.complete(Unit)
            }
            assertFalse(oldDownloadJob.await())

            assertEquals(1006, manager.state.value.availableManifest?.versionCode)
            assertEquals(AppUpdatePhase.READY_TO_INSTALL, manager.state.value.phase)
            assertEquals(1006, prefs.pendingApkVersionCode)
            assertTrue(newerApk.isFile)
        }
    }

    @Test
    fun activeWriteCoordinator_blocksInstallerWhileCheckoutOrSyncActive() = runBlocking {
        val coordinator = ActiveWriteCoordinator()
        val payload = "coordinator-test-apk-bytes".toByteArray()
        server.enqueue(MockResponse().setBody(manifestJson(1009, sha256 = sha256Hex(payload), sizeBytes = payload.size.toLong())))
        server.enqueue(MockResponse().setBody(Buffer().write(payload)))
        val manager = createManager(currentVersionCode = 1001, activeWriteCoordinator = coordinator)
        manager.checkForUpdate(force = true)
        assertTrue(manager.downloadAndVerify(manager.state.value.availableManifest!!))

        val entered = CompletableDeferred<Unit>()
        val release = CompletableDeferred<Unit>()
        val writeJob = async(Dispatchers.IO) {
            coordinator.withLocalWrite {
                entered.complete(Unit)
                release.await()
            }
        }
        entered.await()
        yield()
        assertEquals(AppUpdateInstallOutcome.BLOCKED_BY_ACTIVE_WRITE, manager.installVerifiedUpdate())
        assertTrue(fakeInstaller.launchedFiles.isEmpty())

        release.complete(Unit)
        writeJob.await()

        val syncEntered = CompletableDeferred<Unit>()
        val syncRelease = CompletableDeferred<Unit>()
        val syncJob = async(Dispatchers.IO) {
            coordinator.withSyncRun {
                syncEntered.complete(Unit)
                syncRelease.await()
            }
        }
        syncEntered.await()
        assertEquals(AppUpdateInstallOutcome.BLOCKED_BY_ACTIVE_WRITE, manager.installVerifiedUpdate())
        syncRelease.complete(Unit)
        syncJob.await()

        assertEquals(AppUpdateInstallOutcome.LAUNCHED, manager.installVerifiedUpdate())
        assertEquals(1, fakeInstaller.launchedFiles.size)
    }

    @Test
    fun activeWriteCoordinator_decrementsCountersWhenCancelledUnderLockContention() = runBlocking {
        withTimeout(10_000L) {
            val coordinator = ActiveWriteCoordinator()
            val localEntered = CompletableDeferred<Unit>()
            val syncEntered = CompletableDeferred<Unit>()
            val localJob = async(Dispatchers.IO) {
                coordinator.withLocalWrite {
                    localEntered.complete(Unit)
                    CompletableDeferred<Unit>().await()
                }
            }
            val syncJob = async(Dispatchers.IO) {
                coordinator.withSyncRun {
                    syncEntered.complete(Unit)
                    CompletableDeferred<Unit>().await()
                }
            }
            localEntered.await()
            syncEntered.await()
            assertTrue(coordinator.hasActiveWork.value)

            // Hold admissionMutex deterministically while cancelling both jobs so both finally blocks contend.
            val lockHeld = CompletableDeferred<Unit>()
            val releaseLock = CompletableDeferred<Unit>()
            val lockHolder = async(Dispatchers.IO) {
                coordinator.withAdmissionLockForTesting {
                    lockHeld.complete(Unit)
                    releaseLock.await()
                }
            }
            lockHeld.await()
            localJob.cancel()
            syncJob.cancel()
            // Give both cancelled coroutines a turn to suspend on admissionMutex inside finally.
            kotlinx.coroutines.delay(50L)
            releaseLock.complete(Unit)
            lockHolder.await()
            localJob.join()
            syncJob.join()

            assertFalse(coordinator.hasActiveWork.value)
            assertEquals("idle", coordinator.tryRunIfIdle(onBusy = { "busy" }, action = { "idle" }))
        }
    }

    @Test
    fun cancelDownload_afterJobCompletes_keepsReadyToInstallState() = runBlocking {
        withTimeout(10_000L) {
            val payload = "completed-apk-payload".toByteArray()
            server.enqueue(MockResponse().setBody(manifestJson(1015, sha256 = sha256Hex(payload), sizeBytes = payload.size.toLong())))
            server.enqueue(MockResponse().setBody(Buffer().write(payload)))
            val manager = createManager(currentVersionCode = 1001)
            manager.checkForUpdate(force = true)
            manager.startDownload()!!.join()

            assertEquals(AppUpdatePhase.READY_TO_INSTALL, manager.state.value.phase)
            assertEquals("muhaasib-1015.apk", manager.state.value.verifiedApkFile?.name)

            // A queued Cancel arriving after activeDownload has been cleared must not wipe READY_TO_INSTALL.
            manager.cancelDownload()
            assertEquals(AppUpdatePhase.READY_TO_INSTALL, manager.state.value.phase)
            assertEquals("muhaasib-1015.apk", manager.state.value.verifiedApkFile?.name)
            assertEquals(1015, prefs.pendingApkVersionCode)
        }
    }

    @Test
    fun checkForUpdate_andDownload_sameVersionFinalizationNeverLeavesDeletedReadyFile() = runBlocking {
        withTimeout(10_000L) {
            val payload = "same-version-apk-bytes".toByteArray()
            val sha = sha256Hex(payload)
            val manifestBody = manifestJson(1016, apkUrl = server.url("/v1016.apk").toString(), sha256 = sha, sizeBytes = payload.size.toLong())
            server.dispatcher = object : okhttp3.mockwebserver.Dispatcher() {
                override fun dispatch(request: okhttp3.mockwebserver.RecordedRequest): MockResponse = when {
                    request.path.orEmpty().startsWith("/latest.json") -> MockResponse().setBody(manifestBody)
                    request.path.orEmpty().startsWith("/v1016.apk") -> MockResponse().setBody(Buffer().write(payload))
                    else -> MockResponse().setResponseCode(404)
                }
            }
            val manager = createManager(currentVersionCode = 1001)
            manager.checkForUpdate(force = true)
            val downloadJob = async(Dispatchers.IO) {
                manager.downloadAndVerify(manager.state.value.availableManifest!!)
            }
            val checkJob = async(Dispatchers.IO) {
                manager.checkForUpdate(force = true)
            }
            val downloaded = downloadJob.await()
            checkJob.await()

            assertTrue(downloaded || manager.state.value.phase == AppUpdatePhase.READY_TO_INSTALL)
            val readyFile = manager.state.value.verifiedApkFile
            if (manager.state.value.phase == AppUpdatePhase.READY_TO_INSTALL) {
                assertTrue("Expected ready APK file to still exist on disk", readyFile?.isFile == true)
                assertEquals(1016, prefs.pendingApkVersionCode)
            }
        }
    }

    @Test
    fun cancelDownload_immediateRetry_preservesRetryOwnershipAndCancelsRetryCall() = runBlocking {
        withTimeout(10_000L) {
            val attempts = java.util.concurrent.atomic.AtomicInteger(0)
            val firstStarted = CompletableDeferred<Unit>()
            val secondStarted = CompletableDeferred<Unit>()
            val secondCanceled = CompletableDeferred<Unit>()
            server.enqueue(MockResponse().setBody(manifestJson(1014, sha256 = "a".repeat(64), sizeBytes = 1024L)))
            val client = AppUpdateManager.createDefaultHttpClient().newBuilder()
                .addInterceptor { chain ->
                    if (chain.request().url.encodedPath.endsWith(".json")) {
                        return@addInterceptor chain.proceed(chain.request())
                    }
                    val attempt = attempts.incrementAndGet()
                    val call = chain.call()
                    if (attempt == 1) {
                        firstStarted.complete(Unit)
                    } else {
                        secondStarted.complete(Unit)
                    }
                    while (!call.isCanceled()) {
                        Thread.sleep(20L)
                    }
                    if (attempt == 2) {
                        secondCanceled.complete(Unit)
                    }
                    throw java.io.IOException("Canceled attempt $attempt")
                }
                .build()
            val manager = createManager(currentVersionCode = 1001, okHttpClient = client)
            manager.checkForUpdate(force = true)

            val job1 = manager.startDownload()!!
            firstStarted.await()
            manager.cancelDownload()
            val job2 = manager.startDownload()!!
            job1.join()
            secondStarted.await()
            manager.cancelDownload()
            secondCanceled.await()
            job2.join()

            assertEquals(AppUpdatePhase.AVAILABLE, manager.state.value.phase)
            assertNull(manager.state.value.errorKind)
        }
    }

    @Test
    fun downloadCancellationToken_cancelAfterPublish_preservesPublishedFlag() {
        val token = com.muhaasib.app.core.update.DownloadCancellationToken()
        assertTrue(token.tryPublish())
        val (_, alreadyPublished) = token.cancel()
        assertTrue(alreadyPublished)
        assertTrue(token.isCancelled)
    }

    @Test
    fun downloadAndVerify_tamperedSha256OrSizeMismatchDeletesTempFileAndFails() = runBlocking {
        val goodPayload = "expected-apk-contents-123456".toByteArray()
        val tamperedPayload = "tampered-apk-contents-123456".toByteArray()
        assertEquals(goodPayload.size, tamperedPayload.size)

        // Tampered checksum
        val manifest = AppUpdateManifest(
            versionCode = 1007,
            versionName = "0.1.7",
            apkUrl = server.url("/tampered.apk").toString(),
            sha256 = sha256Hex(goodPayload),
            sizeBytes = goodPayload.size.toLong(),
        )
        server.enqueue(MockResponse().setBody(Buffer().write(tamperedPayload)))
        val manager = createManager(currentVersionCode = 1001)
        assertFalse(manager.downloadAndVerify(manifest))
        assertEquals(AppUpdatePhase.ERROR, manager.state.value.phase)
        assertEquals(AppUpdateErrorKind.CHECKSUM_MISMATCH, manager.state.value.errorKind)
        assertFalse(File(updatesDir, "muhaasib-1007.apk").exists())
        assertFalse(File(updatesDir, "muhaasib-1007.apk.part").exists())

        // Truncated / size mismatch
        server.enqueue(MockResponse().setBody("short"))
        assertFalse(manager.downloadAndVerify(manifest.copy(versionCode = 1008)))
        assertEquals(AppUpdatePhase.ERROR, manager.state.value.phase)
        assertEquals(AppUpdateErrorKind.SIZE_MISMATCH, manager.state.value.errorKind)
        assertFalse(File(updatesDir, "muhaasib-1008.apk").exists())
        assertFalse(File(updatesDir, "muhaasib-1008.apk.part").exists())
    }

    @Test
    fun checkForUpdate_blocksInsecureHttpWhenProductionGuardActive() = runBlocking {
        val manager = createManager(
            currentVersionCode = 1001,
            allowInsecureHttp = false,
            manifestUrl = server.url("/latest.json").toString(),
        )
        manager.checkForUpdate(force = true)
        assertEquals(AppUpdatePhase.ERROR, manager.state.value.phase)
        assertEquals(AppUpdateErrorKind.INVALID_MANIFEST, manager.state.value.errorKind)
        assertEquals(0, server.requestCount)
    }

    @Test
    fun checkForUpdate_blocksHttpsToHttpRedirect() = runBlocking {
        val redirectClient = AppUpdateManager.createDefaultHttpClient().newBuilder()
            .addInterceptor { chain ->
                Response.Builder()
                    .request(chain.request())
                    .protocol(Protocol.HTTP_1_1)
                    .code(302)
                    .message("Found")
                    .header("Location", "http://evil.example.com/muhaasib-android.apk")
                    .body("".toResponseBody("text/plain".toMediaType()))
                    .build()
            }
            .build()
        val manager = createManager(
            currentVersionCode = 1001,
            allowInsecureHttp = false,
            manifestUrl = "https://github.com/umair2k1/Muhaasib/releases/download/android-latest/latest.json",
            okHttpClient = redirectClient,
        )
        manager.checkForUpdate(force = true)
        assertEquals(AppUpdatePhase.ERROR, manager.state.value.phase)
        assertEquals(AppUpdateErrorKind.INSECURE_REDIRECT, manager.state.value.errorKind)
    }

    @Test
    fun cleanupAndLaterDismiss_clearInstalledApkAndSuppressOnlySameVersion() = runBlocking {
        val installedApk = File(updatesDir, "muhaasib-1005.apk").apply { writeText("old-update") }
        val newerApk = File(updatesDir, "muhaasib-1009.apk").apply { writeText("newer") }
        val strayPart = File(updatesDir, "muhaasib-1009.apk.part").apply { writeText("partial") }
        prefs.pendingApkVersionCode = 1005

        val manager = createManager(currentVersionCode = 1005)
        manager.cleanupOldApks()
        assertFalse(installedApk.exists())
        assertFalse(strayPart.exists())
        assertTrue(newerApk.exists())
        assertEquals(0, prefs.pendingApkVersionCode)

        val sha = "c".repeat(64)
        server.enqueue(MockResponse().setBody(manifestJson(1006, sha256 = sha, sizeBytes = 100L)))
        manager.checkForUpdate(force = true)
        manager.dismissBannerForCurrentVersion()
        assertFalse(manager.state.value.shouldShowBanner)
        assertEquals(1006, prefs.dismissedVersionCode)

        // Same version stays dismissed on auto check
        fakeClock.now += AppUpdateManager.AUTO_CHECK_INTERVAL_MS
        server.enqueue(MockResponse().setBody(manifestJson(1006, sha256 = sha, sizeBytes = 100L)))
        manager.checkForUpdate(force = false)
        assertFalse(manager.state.value.shouldShowBanner)

        // Newer version clears dismissal and shows banner again
        fakeClock.now += AppUpdateManager.AUTO_CHECK_INTERVAL_MS
        server.enqueue(MockResponse().setBody(manifestJson(1007, sha256 = sha, sizeBytes = 100L)))
        manager.checkForUpdate(force = false)
        assertTrue(manager.state.value.shouldShowBanner)
        assertEquals(0, prefs.dismissedVersionCode)
    }

    @Test
    fun settingsAndUpdateComponents_renderVersionAndActions() {
        var checkClicks = 0
        var openSheetClicks = 0
        val manifest = AppUpdateManifest(
            versionCode = 1012,
            versionName = "0.1.12+f00ba12",
            apkUrl = "https://github.com/umair2k1/Muhaasib/releases/download/android-latest/muhaasib-android.apk",
            sha256 = "d".repeat(64),
            sizeBytes = 42L * 1024L * 1024L,
            releaseNotes = "Stable signing and in-app updates.",
        )
        val uiState = AppUpdateUiState(
            currentVersionCode = 1001,
            currentVersionName = "0.1.1",
            phase = AppUpdatePhase.AVAILABLE,
            availableManifest = manifest,
        )

        composeRule.setContent {
            MuhaasibTheme {
                AppUpdateBanner(
                    state = uiState,
                    onOpenSheet = { openSheetClicks++ },
                    onDismiss = {},
                )
            }
        }
        composeRule.onNodeWithText("Update available").assertIsDisplayed()
        composeRule.onNodeWithText("Version 0.1.12+f00ba12 (42.0 MB) is ready to download").assertIsDisplayed()
        composeRule.onNodeWithText("Update now").performClick()
        assertEquals(1, openSheetClicks)
    }

    @Test
    fun settingsAboutCard_triggersCheckForUpdates() {
        var checkClicks = 0
        composeRule.setContent {
            MuhaasibTheme {
                SettingsAndDevicesScreen(
                    state = SettingsUiState(),
                    onSwitchBranch = {},
                    onLoadDevices = {},
                    onApproveDevice = {},
                    onRejectDevice = {},
                    onRevokeDevice = {},
                    onSignOut = {},
                    onDismissError = {},
                    appVersionLabel = "0.1.0 (1)",
                    updateUiState = AppUpdateUiState(
                        currentVersionCode = 1,
                        currentVersionName = "0.1.0",
                        phase = AppUpdatePhase.UP_TO_DATE,
                    ),
                    onCheckForUpdates = { checkClicks++ },
                )
            }
        }
        composeRule.onNode(hasScrollToNodeAction())
            .performScrollToNode(hasText("Check for updates"))
        composeRule.onNodeWithText("Check for updates").assertIsDisplayed().performClick()
        assertEquals(1, checkClicks)
    }

    @Test
    fun updateBottomSheet_rendersMetadataMinSupportedBadgeAndActions() {
        var startClicks = 0
        var laterClicks = 0
        val manifest = AppUpdateManifest(
            versionCode = 1015,
            versionName = "0.1.15+abc1234",
            apkUrl = "https://github.com/umair2k1/Muhaasib/releases/download/android-latest/muhaasib-android.apk",
            sha256 = "e".repeat(64),
            sizeBytes = 38L * 1024L * 1024L,
            releaseNotes = "Fixes offline invoice sequence handling.",
            minSupportedVersionCode = 1010,
        )
        composeRule.setContent {
            MuhaasibTheme {
                AppUpdateBottomSheet(
                    state = AppUpdateUiState(
                        currentVersionCode = 1001,
                        currentVersionName = "0.1.1",
                        phase = AppUpdatePhase.AVAILABLE,
                        availableManifest = manifest,
                    ),
                    onStartDownload = { startClicks++ },
                    onCancelDownload = {},
                    onInstallNow = {},
                    onLater = { laterClicks++ },
                    onDismiss = {},
                )
            }
        }
        composeRule.onNodeWithText("Muhaasib Update").assertIsDisplayed()
        composeRule.onNodeWithText("0.1.1 (1001) → 0.1.15+abc1234 (1015)").assertIsDisplayed()
        composeRule.onNodeWithText("Download size: 38.0 MB").assertIsDisplayed()
        composeRule.onNodeWithText("Fixes offline invoice sequence handling.").assertIsDisplayed()
        composeRule.onNodeWithText("Recommended update — below minimum supported version").assertIsDisplayed()
        composeRule.onNodeWithText("Update now").performClick()
        assertEquals(1, startClicks)
        composeRule.onNodeWithText("Later").performClick()
        assertEquals(1, laterClicks)
    }

    private class FakeInstaller : AppUpdateInstaller {
        var canInstall: Boolean = true
        var packageMatches: Boolean = true
        var settingsOpens: Int = 0
        val launchedFiles = mutableListOf<File>()

        override fun canRequestPackageInstalls(): Boolean = canInstall
        override fun verifyPackageIdentity(apkFile: File, expectedPackageName: String): Boolean = packageMatches
        override fun openUnknownSourcesSettings(): Boolean {
            settingsOpens++
            return true
        }
        override fun launchPackageInstaller(apkFile: File): Boolean {
            launchedFiles.add(apkFile)
            return true
        }
    }

    private class FakeClock(var now: Long) : ClockProvider {
        override fun nowEpochMs(): Long = now
    }
}
