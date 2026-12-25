package com.muhaasib.app

import android.content.Context
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.repository.AdminAccessRepository
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.DiagnosticSearchFilter
import com.muhaasib.app.data.repository.DiagnosticsRepository
import com.muhaasib.app.data.repository.DocumentLimits
import com.muhaasib.app.data.repository.DocumentsRepository
import com.muhaasib.app.data.repository.KeyManagementRepository
import com.muhaasib.app.data.repository.LiabilitiesRepository
import com.muhaasib.app.data.repository.LiabilityTypes
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.ui.adminaccess.AdminAccessScreen
import com.muhaasib.app.ui.adminaccess.AdminAccessUiState
import com.muhaasib.app.ui.adminaccess.AdminAccessViewModel
import com.muhaasib.app.ui.diagnostics.DiagnosticsScreen
import com.muhaasib.app.ui.diagnostics.DiagnosticsUiState
import com.muhaasib.app.ui.diagnostics.DiagnosticsViewModel
import com.muhaasib.app.ui.documents.DocumentsScreen
import com.muhaasib.app.ui.documents.DocumentsUiState
import com.muhaasib.app.ui.documents.DocumentsViewModel
import com.muhaasib.app.ui.keymanagement.KeyManagementScreen
import com.muhaasib.app.ui.keymanagement.KeyManagementUiState
import com.muhaasib.app.ui.keymanagement.KeyManagementViewModel
import com.muhaasib.app.ui.liabilities.LiabilitiesScreen
import com.muhaasib.app.ui.liabilities.LiabilitiesUiState
import com.muhaasib.app.ui.liabilities.LiabilitiesViewModel
import com.muhaasib.app.ui.theme.MuhaasibTheme
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okio.Buffer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal
import java.util.concurrent.TimeUnit

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class WaveDAdminParityTests {

    @get:Rule
    val composeRule = createComposeRule()

    private val testDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var db: MuhaasibDatabase
    private lateinit var clock: FakeClockProvider
    private lateinit var authRepo: AuthRepository

    @Before
    fun setUp() {
        Dispatchers.setMain(testDispatcher)
        server = MockWebServer()
        server.start()
        sessionVault = SessionVault(InMemoryKeyValueVault())
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        apiProvider = MuhaasibApiProvider(
            sessionVault = sessionVault,
            headersInterceptor = MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            tokenAuthenticator = TokenAuthenticator(sessionVault, deviceProvider, SessionEventBus()),
        )
        val context = ApplicationProvider.getApplicationContext<Context>()
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        clock = FakeClockProvider()
        authRepo = AuthRepository(
            apiProvider,
            sessionVault,
            deviceProvider,
            db.branchDao(),
            db.syncMetadataDao(),
            db,
            clock,
            SessionCacheCoordinator(),
            ioDispatcher = testDispatcher,
        )
    }

    @After
    fun tearDown() {
        db.close()
        server.shutdown()
        Dispatchers.resetMain()
    }

    private fun session(isOwner: Boolean) = StoredSession(
        accessToken = "tok-secret-value-123",
        refreshToken = "t1.r",
        expiresAt = "2026-12-26T12:00:00Z",
        userId = if (isOwner) "u-owner" else "u-worker",
        displayName = if (isOwner) "Owner" else "Worker",
        tenantId = "t-1",
        allBranches = isOwner,
        branchIds = listOf("branch-1"),
        permissions = if (isOwner) emptyList() else listOf("users:manage", "liabilities:manage"),
        isOwner = isOwner,
        deviceId = "dev-1",
        activeBranchId = "branch-1",
    )

    @Test
    fun adminAccessRepository_exercisesUsersRolesAndLocationTypes() = runTest {
        sessionVault.saveNewSession(session(isOwner = true))
        val repo = AdminAccessRepository(apiProvider, ioDispatcher = testDispatcher)

        // List users
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """[{"id":"u-1","email":"staff@shop.in","displayName":"Staff One","isActive":true,"tokenVersion":2,"roles":[],"branches":[],"isOwner":false,"maxDiscountPercent":5.25,"maxDiscountAmount":500.00}]""",
            ),
        )
        val usersRes = repo.listUsers()
        assertTrue(usersRes is AppResult.Success)
        val u = (usersRes as AppResult.Success).value.single()
        assertEquals(BigDecimal("5.25"), u.maxDiscountPercent)
        assertEquals(BigDecimal("500.00"), u.maxDiscountAmount)
        assertEquals("/api/users", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        // Create user validation + success
        val badPwd = repo.createUser("a@b.in", "A", "short")
        assertTrue(badPwd is AppResult.Failure)
        assertEquals("invalid_password", (badPwd as AppResult.Failure).error.code)
        assertEquals(0, server.requestCount - 1)

        server.enqueue(MockResponse().setResponseCode(201).setBody("""{"id":"u-2"}"""))
        val created = repo.createUser("cashier@shop.in", "Cashier", "StrongPass1!")
        assertEquals("u-2", (created as AppResult.Success).value)
        assertEquals("POST", server.takeRequest(5, TimeUnit.SECONDS)!!.method)

        // Assign role / branch / discount / reset-password / deactivate
        server.enqueue(MockResponse().setResponseCode(204))
        assertTrue(repo.assignRole("u-2", "r-1", "branch-1") is AppResult.Success)
        assertEquals("/api/users/u-2/roles", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        server.enqueue(MockResponse().setResponseCode(204))
        assertTrue(repo.assignBranch("u-2", "branch-1", true) is AppResult.Success)
        assertEquals("/api/users/u-2/branches", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        server.enqueue(MockResponse().setResponseCode(204))
        assertTrue(repo.setUserDiscountLimit("u-2", BigDecimal("10.50"), BigDecimal("250.00")) is AppResult.Success)
        val patchReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("PATCH", patchReq.method)
        assertTrue(patchReq.body.readUtf8().contains("10.50"))

        val weakReset = repo.resetUserPassword("u-2", "onlyletterslong")
        assertTrue(weakReset is AppResult.Failure)
        assertEquals("invalid_password", (weakReset as AppResult.Failure).error.code)

        server.enqueue(MockResponse().setResponseCode(204))
        assertTrue(repo.resetUserPassword("u-2", "TempPass123") is AppResult.Success)
        assertEquals("/api/users/u-2/reset-password", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        server.enqueue(MockResponse().setResponseCode(204))
        assertTrue(repo.deactivateUser("u-2") is AppResult.Success)
        assertEquals("/api/users/u-2/deactivate", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        // Roles
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """[{"id":"r-owner","name":"Owner","permissions":[],"isOwner":true}]""",
            ),
        )
        assertEquals(1, (repo.listRoles() as AppResult.Success).value.size)
        assertEquals("/api/roles", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        val ownerRename = repo.createRole("Owner", listOf("pos:checkout"))
        assertEquals("owner_role_immutable", (ownerRename as AppResult.Failure).error.code)

        server.enqueue(MockResponse().setResponseCode(201).setBody("""{"id":"r-2"}"""))
        assertEquals("r-2", (repo.createRole("Cashier", listOf("pos:checkout")) as AppResult.Success).value)
        assertEquals("/api/roles", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        server.enqueue(MockResponse().setResponseCode(204))
        assertTrue(repo.updateRole("r-2", "Senior Cashier", listOf("pos:checkout", "expenses:manage")) is AppResult.Success)
        assertEquals("PUT", server.takeRequest(5, TimeUnit.SECONDS)!!.method)

        // Location types
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """[{"id":"lt-1","code":"KIOSK","name":"Kiosk","maintainsCashBalance":true,"holdsInventory":true,"isBuiltIn":false,"isActive":true}]""",
            ),
        )
        assertEquals("KIOSK", (repo.listLocationTypes(includeInactive = true) as AppResult.Success).value.single().code)
        assertEquals("/api/location-types?includeInactive=true", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        val badLoc = repo.createLocationType("1bad", "Bad", false, false)
        assertEquals("invalid_location_code", (badLoc as AppResult.Failure).error.code)

        server.enqueue(MockResponse().setResponseCode(201).setBody("""{"id":"lt-2"}"""))
        assertEquals("lt-2", (repo.createLocationType("VAN_1", "Delivery Van", false, true) as AppResult.Success).value)
        assertEquals("POST", server.takeRequest(5, TimeUnit.SECONDS)!!.method)

        server.enqueue(MockResponse().setResponseCode(204))
        assertTrue(repo.updateLocationType("lt-2", "Van Updated", true, true, false) is AppResult.Success)
        assertEquals("PUT", server.takeRequest(5, TimeUnit.SECONDS)!!.method)
    }

    @Test
    fun diagnosticsRepository_searchesExportsAndRedactsUploadedReports() = runTest {
        sessionVault.saveNewSession(session(isOwner = true))
        val repo = DiagnosticsRepository(apiProvider, clock, ioDispatcher = testDispatcher)

        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"items":[{"id":"d-1","source":"server","severity":"Error","message":"Boom"}],"totalCount":1,"page":1,"pageSize":50,"hasMore":false}""",
            ),
        )
        val searchRes = repo.searchLogs(DiagnosticSearchFilter(source = "server", severity = "Error", correlationId = "cid-9"))
        assertTrue(searchRes is AppResult.Success)
        assertEquals(1, (searchRes as AppResult.Success).value.totalCount)
        val req1 = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertTrue(req1.path!!.contains("correlationId=cid-9"))
        assertTrue(req1.path!!.contains("source=server"))

        server.enqueue(
            MockResponse()
                .setResponseCode(200)
                .setHeader("Content-Disposition", "attachment; filename=\"../evil/diag-bundle.json\"")
                .setBody("""{"redacted":true,"entries":[]}"""),
        )
        val expRes = repo.exportBundle(DiagnosticSearchFilter())
        assertTrue(expRes is AppResult.Success)
        val payload = (expRes as AppResult.Success).value
        assertEquals("muhaasib-diagnostics.json", payload.fileName)
        assertEquals("application/json", payload.mimeType)
        server.takeRequest(5, TimeUnit.SECONDS)

        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"acceptedCount":1,"correlationId":"cid-up-1","reportIds":["rep-1"]}""",
            ),
        )
        val uploadRes = repo.uploadClientErrorReport(
            severity = "Error",
            category = "sync",
            module = "android",
            message = "Failed with Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.signature123",
            idempotencyKey = "idem-diag-1",
        )
        assertTrue(uploadRes is AppResult.Success)
        val upReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("idem-diag-1", upReq.getHeader("Idempotency-Key"))
        val body = upReq.body.readUtf8()
        assertFalse(body.contains("signature123"))
        assertTrue(body.contains("[REDACTED]"))
    }

    @Test
    fun documentsRepository_verifiesSha256MagicBytesAndEndpoints() = runTest {
        sessionVault.saveNewSession(session(isOwner = true))
        val repo = DocumentsRepository(apiProvider, ioDispatcher = testDispatcher)
        val docId = "11111111-1111-1111-1111-111111111111"
        val pdfBytes = "%PDF-1.4\nhello".toByteArray(Charsets.UTF_8)
        val pdfSha = DocumentLimits.computeSha256Hex(pdfBytes)

        // Get metadata
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"id":"$docId","originalFileName":"inv.pdf","contentType":"application/pdf","sizeBytes":${pdfBytes.size},"plaintextSha256":"$pdfSha","status":"Active","isEncrypted":true,"encryptionKeyVersion":2}""",
            ),
        )
        val metaRes = repo.getById(docId)
        assertTrue(metaRes is AppResult.Success)
        assertEquals(2, (metaRes as AppResult.Success).value.encryptionKeyVersion)
        assertEquals("/api/documents/$docId", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        // Tampered download rejected
        server.enqueue(
            MockResponse()
                .setResponseCode(200)
                .setHeader("Content-Type", "application/pdf")
                .setHeader("X-Content-SHA256", pdfSha)
                .setBody(Buffer().write("%PDF-1.4\ntampered".toByteArray())),
        )
        val tampered = repo.downloadContent(docId, expectedFileName = "inv.pdf", expectedSha256 = pdfSha)
        assertTrue(tampered is AppResult.Failure)
        assertEquals("document_integrity_mismatch", (tampered as AppResult.Failure).error.code)
        server.takeRequest(5, TimeUnit.SECONDS)

        // Valid download succeeds
        server.enqueue(
            MockResponse()
                .setResponseCode(200)
                .setHeader("Content-Type", "application/pdf")
                .setHeader("X-Content-SHA256", pdfSha)
                .setBody(Buffer().write(pdfBytes)),
        )
        val okDownload = repo.downloadContent(docId, expectedFileName = "inv.pdf", expectedSha256 = pdfSha)
        assertTrue(okDownload is AppResult.Success)
        server.takeRequest(5, TimeUnit.SECONDS)

        // Bad magic bytes rejected before network
        val badMagic = repo.replace(docId, "fake.pdf", "application/pdf", "not a pdf".toByteArray(), "Updated")
        assertEquals("attachment_magic_bytes_mismatch", (badMagic as AppResult.Failure).error.code)

        // Replace multipart succeeds
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"id":"22222222-2222-2222-2222-222222222222","status":"Active"}""",
            ),
        )
        val replaced = repo.replace(docId, "new.pdf", "application/pdf", pdfBytes, "Better scan", idempotencyKey = "idem-rep-1")
        assertTrue(replaced is AppResult.Success)
        val repReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("idem-rep-1", repReq.getHeader("Idempotency-Key"))
        assertTrue(repReq.getHeader("Content-Type").orEmpty().startsWith("multipart/form-data"))

        // Remove
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"id":"$docId","status":"Removed"}"""))
        val removed = repo.remove(docId, "Duplicate upload", idempotencyKey = "idem-rem-1")
        assertTrue(removed is AppResult.Success)
        assertEquals("idem-rem-1", server.takeRequest(5, TimeUnit.SECONDS)!!.getHeader("Idempotency-Key"))

        // Verify integrity
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"totalChecked":4,"validCount":4,"issueCount":0,"issues":[]}""",
            ),
        )
        val ver = repo.verifyIntegrity(includeRemoved = true)
        assertEquals(4, (ver as AppResult.Success).value.validCount)
        assertEquals("/api/documents/verify-integrity?includeRemoved=true", server.takeRequest(5, TimeUnit.SECONDS)!!.path)
    }

    private suspend fun awaitKeyState(
        vm: KeyManagementViewModel,
        predicate: (KeyManagementUiState) -> Boolean,
    ): KeyManagementUiState = withContext(Dispatchers.Default.limitedParallelism(1)) {
        withTimeout(5_000) {
            vm.uiState.first(predicate)
        }
    }

    @Test
    fun keyManagementRepositoryAndViewModel_neverRetainSecretsAndHashIdempotency() = runTest(testDispatcher) {
        sessionVault.saveNewSession(session(isOwner = true))
        val repo = KeyManagementRepository(apiProvider, ioDispatcher = testDispatcher)

        // Short passphrase rejected without hitting server
        val shortRes = repo.configureRecoveryKey("too-short")
        assertEquals("invalid_recovery_passphrase", (shortRes as AppResult.Failure).error.code)

        // Enqueue initial list response consumed by ViewModel init
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """[{"id":"k-1","keyVersion":1,"algorithm":"AES-256-GCM","status":"Active","masterKeyId":"mk-1","keyFingerprint":"ab:cd","hasRecoveryKey":true}]""",
            ),
        )
        val vm = KeyManagementViewModel(repo, authRepo)
        val loaded = awaitKeyState(vm) { !it.isLoading && it.keys.size == 1 }
        assertEquals(1, loaded.keys.size)
        assertEquals("/api/security/keys", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        // Rotate retries reuse same Idempotency-Key for identical input and rotate for changed input
        server.enqueue(MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Temp fail"}"""))
        vm.rotateKey("my-strong-passphrase-1", "Quarterly")
        awaitKeyState(vm) { !it.isSubmitting && it.actionError != null }
        val req1 = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("/api/security/keys/rotate", req1.path)
        val key1 = req1.getHeader("Idempotency-Key")
        assertTrue(!key1.isNullOrBlank())

        server.enqueue(MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Temp fail"}"""))
        vm.rotateKey("my-strong-passphrase-1", "Quarterly")
        awaitKeyState(vm) { !it.isSubmitting && it.actionError != null }
        val req2 = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("/api/security/keys/rotate", req2.path)
        val key2 = req2.getHeader("Idempotency-Key")
        assertEquals(key1, key2)

        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"id":"k-2","keyVersion":2,"status":"Active"}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""[{"id":"k-2","keyVersion":2,"status":"Active"}]"""))
        vm.rotateKey("different-strong-passphrase-2", "Quarterly")
        awaitKeyState(vm) { !it.isSubmitting && !it.isLoading && it.keys.any { k -> k.keyVersion == 2 } }
        val req3 = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("/api/security/keys/rotate", req3.path)
        val key3 = req3.getHeader("Idempotency-Key")
        assertNotEquals(key1, key3)
        // Drain refresh request triggered after rotation
        assertEquals("/api/security/keys", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        // Verify no passphrase ever surfaces in UiState
        assertFalse(vm.uiState.value.toString().contains("my-strong-passphrase-1"))
        assertFalse(vm.uiState.value.toString().contains("different-strong-passphrase-2"))

        // Configure, verify, and revoke endpoints
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"id":"k-2","keyVersion":2,"status":"Active","hasRecoveryKey":true}"""))
        assertTrue(repo.configureRecoveryKey("recovery-pass-1234", idempotencyKey = "idem-cfg-1") is AppResult.Success)
        val cfgReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("/api/security/keys/recovery", cfgReq.path)
        assertEquals("idem-cfg-1", cfgReq.getHeader("Idempotency-Key"))

        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"verified":true,"keyVersion":2,"keyFingerprint":"aa:bb"}"""))
        val verRes = repo.verifyRecoveryPassphrase("recovery-pass-1234", keyVersion = 2)
        assertTrue(verRes is AppResult.Success && (verRes as AppResult.Success).value.verified == true)
        assertEquals("/api/security/keys/recovery/verify", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"revokedKey":{"id":"k-2","keyVersion":2,"status":"Revoked"},"replacementActiveKey":{"id":"k-3","keyVersion":3,"status":"Active"}}""",
            ),
        )
        val revRes = repo.revokeKey(2, reason = "Rotation test", replacementRecoveryPassphrase = "replacement-pass-123", idempotencyKey = "idem-rev-1")
        assertEquals(3, (revRes as AppResult.Success).value.replacementActiveKey?.keyVersion)
        val revReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("/api/security/keys/2/revoke", revReq.path)
        assertEquals("idem-rev-1", revReq.getHeader("Idempotency-Key"))
    }

    @Test
    fun liabilitiesRepository_preservesBigDecimalAndIdempotency() = runTest {
        sessionVault.saveNewSession(session(isOwner = true))
        val repo = LiabilitiesRepository(apiProvider, ioDispatcher = testDispatcher)

        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"items":[{"id":"l-1","title":"Shop Loan","type":"Loan","totalPrincipal":150000.50,"currentBalance":100000.25,"status":"Active"}],"totalCount":1,"page":1,"pageSize":50}""",
            ),
        )
        val listRes = repo.listLiabilities()
        assertTrue(listRes is AppResult.Success)
        val item = (listRes as AppResult.Success).value.items.single()
        assertEquals(BigDecimal("150000.50"), item.totalPrincipal)
        assertEquals(BigDecimal("100000.25"), item.currentBalance)
        assertEquals("/api/liabilities?Page=1&PageSize=50", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        server.enqueue(MockResponse().setResponseCode(201).setBody("""{"id":"l-2"}"""))
        val created = repo.createLiability(
            title = "Van Finance",
            type = LiabilityTypes.FINANCING,
            lenderName = "HDFC",
            totalPrincipal = BigDecimal("250000.75"),
            dueDate = "2027-03-31",
            notes = null,
            idempotencyKey = "idem-liab-1",
        )
        assertEquals("l-2", (created as AppResult.Success).value)
        val createReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("idem-liab-1", createReq.getHeader("Idempotency-Key"))
        assertTrue(createReq.body.readUtf8().contains("250000.75"))

        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"id":"pay-1"}"""))
        val repaid = repo.recordRepayment(
            liabilityId = "l-2",
            amount = BigDecimal("5000.10"),
            paymentMode = "BankTransfer",
            paymentDate = "2026-12-25",
            notes = "EMI 1",
            paymentAccountId = "acct-bank-1",
            idempotencyKey = "idem-repay-1",
        )
        assertEquals("pay-1", (repaid as AppResult.Success).value)
        val repayReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("idem-repay-1", repayReq.getHeader("Idempotency-Key"))
        assertTrue(repayReq.body.readUtf8().contains("5000.10"))

        server.enqueue(MockResponse().setResponseCode(204))
        assertTrue(repo.updateLiability("l-2", "Van Finance Updated", "HDFC", "2027-04-30", "Active", "Updated") is AppResult.Success)
        assertEquals("PATCH", server.takeRequest(5, TimeUnit.SECONDS)!!.method)
    }

    @Test
    fun allWaveDViewModels_strictlyBlockNonOwnerSessions() = runTest(testDispatcher) {
        sessionVault.saveNewSession(session(isOwner = false))

        val adminVm = AdminAccessViewModel(AdminAccessRepository(apiProvider, testDispatcher), authRepo)
        val diagVm = DiagnosticsViewModel(DiagnosticsRepository(apiProvider, clock, testDispatcher), authRepo)
        val docsVm = DocumentsViewModel(DocumentsRepository(apiProvider, testDispatcher), authRepo)
        val keysVm = KeyManagementViewModel(KeyManagementRepository(apiProvider, testDispatcher), authRepo)
        val liabVm = LiabilitiesViewModel(LiabilitiesRepository(apiProvider, testDispatcher), authRepo)
        advanceUntilIdle()

        assertFalse(adminVm.uiState.value.isOwner)
        assertFalse(diagVm.uiState.value.isOwner)
        assertFalse(docsVm.uiState.value.isOwner)
        assertFalse(keysVm.uiState.value.isOwner)
        assertFalse(liabVm.uiState.value.isOwner)
        assertEquals(0, server.requestCount)
    }

    @Test
    fun adminAccessScreen_rendersOwnerOnlyCardForWorker() {
        composeRule.setContent {
            MuhaasibTheme {
                AdminAccessScreen(
                    state = AdminAccessUiState(isOwner = false),
                    onSelectTab = {},
                    onRefresh = {},
                    onIncludeInactiveChange = {},
                    onCreateUser = { _, _, _, _, _, _ -> },
                    onAssignRole = { _, _, _, _ -> },
                    onAssignBranch = { _, _, _, _ -> },
                    onDeactivateUser = { _, _ -> },
                    onResetPassword = { _, _, _ -> },
                    onSetDiscountLimit = { _, _, _, _ -> },
                    onCreateRole = { _, _, _ -> },
                    onUpdateRole = { _, _, _, _ -> },
                    onCreateLocationType = { _, _, _, _, _ -> },
                    onUpdateLocationType = { _, _, _, _, _, _ -> },
                    onDismissUsersError = {},
                    onDismissRolesError = {},
                    onDismissLocationTypesError = {},
                    onDismissActionError = {},
                )
            }
        }
        composeRule.onNodeWithText("Owner Access Required").assertIsDisplayed()
    }

    @Test
    fun diagnosticsScreen_rendersCopyDetailsErrorBannerForOwner() {
        val sampleErr = ApiError(code = "test_err", message = "Sample failure", correlationId = "cid-err-1")
        composeRule.setContent {
            MuhaasibTheme {
                DiagnosticsScreen(
                    state = DiagnosticsUiState(isOwner = true, listError = sampleErr),
                    onSourceChange = {},
                    onSeverityChange = {},
                    onModuleChange = {},
                    onCorrelationIdChange = {},
                    onOperationIdChange = {},
                    onDeviceIdChange = {},
                    onSearchQueryChange = {},
                    onFromDateChange = {},
                    onToDateChange = {},
                    onSearch = {},
                    onClearFilters = {},
                    onExportBundle = {},
                    onSelectEntry = {},
                    onUploadClientReport = { _, _, _, _, _, _, _, _, _ -> },
                    onDismissListError = {},
                    onDismissActionError = {},
                )
            }
        }
        composeRule.onNodeWithText("Copy details").assertIsDisplayed()
    }

    @Test
    fun codeRabbitRound1Regressions_areCovered() = runTest(testDispatcher) {
        sessionVault.saveNewSession(session(isOwner = true))

        // 1. Diagnostics end-of-day bound includes PostgreSQL microsecond precision (.999999)
        val upper = DiagnosticsRepository.parseIsoDateBound("2026-12-25", endOfDay = true)
        assertEquals("2026-12-25T18:29:59.999999Z", upper?.toString())

        // 2. Admin create user rejects initialBranchId without initialRoleId
        val adminRepo = AdminAccessRepository(apiProvider, ioDispatcher = testDispatcher)
        val missingRoleRes = adminRepo.createUser("x@shop.in", "X", "StrongPass1!", initialRoleId = null, initialBranchId = "branch-1")
        assertEquals("initial_role_required", (missingRoleRes as AppResult.Failure).error.code)

        // 3. KeyManagement verifyRecovery accepts short non-empty passphrases while configure keeps >= 12
        val keyRepo = KeyManagementRepository(apiProvider, ioDispatcher = testDispatcher)
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"verified":true,"keyVersion":1,"keyFingerprint":"aa"}"""))
        assertTrue(keyRepo.verifyRecoveryPassphrase("short-pw") is AppResult.Success)
        assertEquals("/api/security/keys/recovery/verify", server.takeRequest(5, TimeUnit.SECONDS)!!.path)
        assertEquals("invalid_recovery_passphrase", (keyRepo.configureRecoveryKey("short-pw") as AppResult.Failure).error.code)

        // 4. Diagnostics upload retains identical occurredAt + branchId + Idempotency-Key across retry after branch switch
        val diagRepo = DiagnosticsRepository(apiProvider, clock, ioDispatcher = testDispatcher)
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":50,"hasMore":false}"""))
        val diagVm = DiagnosticsViewModel(diagRepo, authRepo)
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) { diagVm.uiState.first { !it.isLoading } }
        }
        assertEquals("/api/diagnostics/logs?source=all&page=1&pageSize=50", server.takeRequest(5, TimeUnit.SECONDS)!!.path)

        server.enqueue(MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Temp"}"""))
        diagVm.uploadClientErrorReport("Error", "cat", "mod", "msg", null, null, null, null)
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) { diagVm.uiState.first { !it.isUploadingReport && it.actionError != null } }
        }
        val firstDiagReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        val firstDiagBody = firstDiagReq.body.readUtf8()
        val firstDiagKey = firstDiagReq.getHeader("Idempotency-Key")
        val firstDiagBranch = firstDiagReq.getHeader("X-Branch-Id")

        sessionVault.updateActiveBranch("branch-2")
        server.enqueue(MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Temp"}"""))
        diagVm.uploadClientErrorReport("Error", "cat", "mod", "msg", null, null, null, null)
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) { diagVm.uiState.first { !it.isUploadingReport && it.actionError != null } }
        }
        val retryDiagReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals(firstDiagKey, retryDiagReq.getHeader("Idempotency-Key"))
        assertEquals(firstDiagBranch, retryDiagReq.getHeader("X-Branch-Id"))
        assertEquals(firstDiagBody, retryDiagReq.body.readUtf8())

        // 5. Documents removeDocument targets explicit ID even if activeDocument changes & verify marks stale on toggle
        val docA = "11111111-1111-1111-1111-111111111111"
        val docB = "22222222-2222-2222-2222-222222222222"
        val docsRepo = DocumentsRepository(apiProvider, ioDispatcher = testDispatcher)
        val docsVm = DocumentsViewModel(docsRepo, authRepo)
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"id":"$docB","status":"Active"}"""))
        docsVm.lookupDocument(docB)
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) { docsVm.uiState.first { !it.isLoadingDocument && it.activeDocument?.id == docB } }
        }
        server.takeRequest(5, TimeUnit.SECONDS)

        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"id":"$docA","status":"Removed"}"""))
        docsVm.removeDocument(docA, "Remove A")
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) { docsVm.uiState.first { !it.isMutating && it.recentLookups.any { d -> d.id == docA } } }
        }
        assertEquals("/api/documents/$docA/remove", server.takeRequest(5, TimeUnit.SECONDS)!!.path)
        assertEquals(docB, docsVm.uiState.value.activeDocument?.id)

        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"totalChecked":2,"validCount":2,"issueCount":0,"issues":[]}"""))
        docsVm.verifyArchiveIntegrity()
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) { docsVm.uiState.first { !it.isVerifying && it.verificationResult != null } }
        }
        server.takeRequest(5, TimeUnit.SECONDS)
        assertEquals(false, docsVm.uiState.value.verificationScopeIncludeRemoved)
        assertFalse(docsVm.uiState.value.verificationStale)
        docsVm.setIncludeRemovedInVerification(true)
        assertTrue(docsVm.uiState.value.verificationStale)

        // 6. Liabilities persists pending repayment across VM recreation & replays original branch + Idempotency-Key
        sessionVault.updateActiveBranch("branch-1")
        val sharedVault = InMemoryKeyValueVault()
        val liabRepo = LiabilitiesRepository(apiProvider, ioDispatcher = testDispatcher, keyValueVault = sharedVault)
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":50}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""[]"""))
        val liabVm1 = LiabilitiesViewModel(liabRepo, authRepo)
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) { liabVm1.uiState.first { !it.isLoadingList } }
        }
        server.takeRequest(5, TimeUnit.SECONDS)
        server.takeRequest(5, TimeUnit.SECONDS)

        server.enqueue(MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Lost ack"}"""))
        liabVm1.recordRepayment(
            liabilityId = "l-9",
            liabilityTitle = "Shop Loan",
            amount = BigDecimal("100.00"),
            paymentMode = "Cash",
            paymentDate = "2026-12-25",
            notes = null,
            paymentAccountId = "acct-1",
            expectedBranchId = "branch-1",
        )
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) { liabVm1.uiState.first { !it.isSubmitting && it.actionError != null } }
        }
        val origRepayReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        val origRepayKey = origRepayReq.getHeader("Idempotency-Key")
        assertEquals("branch-1", origRepayReq.getHeader("X-Branch-Id"))

        // Switch branch and recreate ViewModel (simulating restart after lost ack)
        sessionVault.updateActiveBranch("branch-2")
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":50}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""[]"""))
        val liabVm2 = LiabilitiesViewModel(liabRepo, authRepo)
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) { liabVm2.uiState.first { !it.isLoadingList && it.pendingRepayment != null } }
        }
        server.takeRequest(5, TimeUnit.SECONDS)
        server.takeRequest(5, TimeUnit.SECONDS)

        // Fresh submission with stale branchId is rejected cleanly
        liabVm2.recordRepayment("l-9", "Shop Loan", BigDecimal("50.00"), "Cash", "2026-12-25", null, "acct-1", expectedBranchId = "branch-1")
        assertEquals("branch_changed", liabVm2.uiState.value.actionError?.code)

        // Explicit retry of pending repayment replays original key and original branch-1
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"id":"pay-9"}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":50}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"id":"l-9","title":"Shop Loan","type":"Loan","totalPrincipal":500.00,"currentBalance":400.00}"""))
        liabVm2.retryPendingRepayment()
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) { liabVm2.uiState.first { !it.isSubmitting && it.pendingRepayment == null } }
        }
        val replayReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals(origRepayKey, replayReq.getHeader("Idempotency-Key"))
        assertEquals("branch-1", replayReq.getHeader("X-Branch-Id"))
    }
}
