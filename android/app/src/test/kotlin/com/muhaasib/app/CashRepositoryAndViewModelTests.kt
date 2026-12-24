package com.muhaasib.app

import android.content.Context
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.api.generated.models.DailyCashSessionDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.InternalTransferDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CashAccountTypes
import com.muhaasib.app.data.repository.CashRepository
import com.muhaasib.app.data.repository.CashSessionStatuses
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.ui.cash.CashScreen
import com.muhaasib.app.ui.cash.CashTab
import com.muhaasib.app.ui.cash.CashUiState
import com.muhaasib.app.ui.cash.CashViewModel
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.navigation.ModuleCatalog
import com.muhaasib.app.ui.navigation.ModuleId
import com.muhaasib.app.ui.navigation.AppRoutes
import com.muhaasib.app.ui.theme.MuhaasibTheme
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal
import java.util.UUID
import java.util.concurrent.TimeUnit

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class CashRepositoryAndViewModelTests {

    @get:Rule
    val composeRule = createComposeRule()

    private val mainDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var vault: InMemoryKeyValueVault
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var db: MuhaasibDatabase
    private lateinit var clock: FakeClockProvider
    private lateinit var cacheCoordinator: SessionCacheCoordinator
    private lateinit var authRepo: AuthRepository
    private lateinit var cashRepo: CashRepository
    private val createdViewModels = mutableListOf<ViewModel>()

    private fun <T : ViewModel> track(vm: T): T = vm.also { createdViewModels += it }

    @Before
    fun setUp() {
        Dispatchers.setMain(mainDispatcher)
        server = MockWebServer()
        server.start()
        vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val sessionEventBus = SessionEventBus()
        cacheCoordinator = SessionCacheCoordinator()
        clock = FakeClockProvider()
        apiProvider = MuhaasibApiProvider(
            sessionVault = sessionVault,
            headersInterceptor = MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            tokenAuthenticator = TokenAuthenticator(sessionVault, deviceProvider, sessionEventBus),
        )
        val context = ApplicationProvider.getApplicationContext<Context>()
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        authRepo = AuthRepository(
            apiProvider,
            sessionVault,
            deviceProvider,
            db.branchDao(),
            db.syncMetadataDao(),
            db,
            clock,
            cacheCoordinator,
        )
        cashRepo = CashRepository(apiProvider, Dispatchers.IO)
    }

    @After
    fun tearDown() {
        createdViewModels.forEach { it.viewModelScope.cancel() }
        createdViewModels.clear()
        db.close()
        server.shutdown()
        Dispatchers.resetMain()
    }

    private fun sampleSession(
        isOwner: Boolean,
        permissions: List<String>,
        activeBranchId: String = "branch-1",
    ) = StoredSession(
        accessToken = "tok",
        refreshToken = "t1.r",
        expiresAt = "2026-12-24T12:00:00Z",
        userId = if (isOwner) "u-owner" else "u-worker",
        displayName = if (isOwner) "Owner" else "Worker",
        tenantId = "t-1",
        allBranches = isOwner,
        branchIds = listOf("branch-1", "branch-2"),
        permissions = permissions,
        isOwner = isOwner,
        deviceId = "dev-1",
        activeBranchId = activeBranchId,
    )

    private fun enqueueEmptyRefresh() {
        server.enqueue(MockResponse().setResponseCode(200).setBody("[]"))
        server.enqueue(MockResponse().setResponseCode(200).setBody("[]"))
        server.enqueue(MockResponse().setResponseCode(200).setBody("[]"))
    }

    private suspend fun <T> Flow<T>.awaitState(predicate: (T) -> Boolean): T =
        withTimeout(5_000) { first(predicate) }

    private suspend fun waitAndDrainRequests(count: Int) {
        repeat(count) { server.takeRequest(5, TimeUnit.SECONDS) }
    }

    @Test
    fun moduleCatalog_routesCashToAppRoutesCash() {
        val cashModule = ModuleCatalog.all.first { it.id == ModuleId.CASH }
        assertEquals(AppRoutes.CASH, cashModule.route)
        assertTrue(cashModule.isAvailable)
        assertNull(cashModule.waveBadgeRes)
    }

    @Test
    fun cashRepository_sendsIdempotencyKeysBranchHeaderAndRowVersions() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true, permissions = emptyList(), activeBranchId = "branch-1"))

        // 1. Create transfer sends Idempotency-Key + X-Branch-Id + unquoted decimal amount
        val transferIdem = UUID.randomUUID()
        server.enqueue(
            MockResponse().setResponseCode(201).setBody(
                """{"id":"tr-1","transferNumber":"TRF-2026-001","fromAccountId":"a1","toAccountId":"a2","amount":1250.50,"transferDate":"2026-12-24","isReversal":false}""",
            ),
        )
        val trRes = cashRepo.createTransfer(
            fromAccountId = "a1",
            toAccountId = "a2",
            amount = BigDecimal("1250.50"),
            transferDate = "2026-12-24",
            reference = "DEP-9",
            notes = "Evening deposit",
            branchId = "branch-pinned",
            idempotencyKey = transferIdem,
        )
        assertTrue(trRes is AppResult.Success)
        assertEquals(BigDecimal("1250.50"), (trRes as AppResult.Success).value.amount)
        val trReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("POST", trReq.method)
        assertEquals("/api/cash/transfers", trReq.path)
        assertEquals("branch-pinned", trReq.getHeader("X-Branch-Id"))
        assertEquals(transferIdem.toString(), trReq.getHeader("Idempotency-Key"))
        val trBody = trReq.body.readUtf8()
        assertTrue(trBody.contains("1250.50"))

        // 2. Open session sends Idempotency-Key + X-Branch-Id
        val openIdem = UUID.randomUUID()
        server.enqueue(
            MockResponse().setResponseCode(201).setBody(
                """{"id":"ses-1","branchId":"branch-pinned","branchName":"Main","businessDate":"2026-12-24","status":"Open","openingCash":5000.00,"rowVersion":11}""",
            ),
        )
        val openRes = cashRepo.openSession(
            branchId = "branch-pinned",
            openingCash = BigDecimal("5000.00"),
            businessDate = "2026-12-24",
            notes = "Float",
            idempotencyKey = openIdem,
        )
        assertTrue(openRes is AppResult.Success)
        val openReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("POST", openReq.method)
        assertEquals("/api/cash/sessions/open", openReq.path)
        assertEquals("branch-pinned", openReq.getHeader("X-Branch-Id"))
        assertEquals(openIdem.toString(), openReq.getHeader("Idempotency-Key"))

        // 3. Approve closing sends Idempotency-Key + X-Branch-Id + expectedRowVersion
        val approveIdem = UUID.randomUUID()
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"id":"ses-1","branchId":"branch-pinned","branchName":"Main","businessDate":"2026-12-24","status":"Closed","openingCash":5000.00,"expectedClosingCash":6000.00,"countedClosingCash":5950.00,"discrepancyAmount":-50.00,"rowVersion":12}""",
            ),
        )
        val approveRes = cashRepo.approveClosing(
            sessionId = "ses-1",
            notes = "Approved shortage",
            expectedRowVersion = 11,
            branchId = "branch-pinned",
            idempotencyKey = approveIdem,
        )
        assertTrue(approveRes is AppResult.Success)
        assertEquals("Closed", (approveRes as AppResult.Success).value.status)
        val approveReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("POST", approveReq.method)
        assertEquals("/api/cash/sessions/ses-1/approve", approveReq.path)
        assertEquals("branch-pinned", approveReq.getHeader("X-Branch-Id"))
        assertEquals(approveIdem.toString(), approveReq.getHeader("Idempotency-Key"))
        assertTrue(approveReq.body.readUtf8().contains("\"expectedRowVersion\":11"))

        // 4. Ledger decodes propertyEntries cleanly
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"account":{"id":"a1","code":"CASH-01","name":"Main Cash","accountType":"ShopCash","balance":500.00,"isActive":true,"rowVersion":1},"entries":[{"id":9,"entryType":"TransferOut","debit":0.00,"credit":100.00,"runningBalance":500.00,"entryDate":"2026-12-24"}],"openingBalance":600.00,"closingBalance":500.00}""",
            ),
        )
        val ledgerRes = cashRepo.getAccountLedger("a1", "2026-12-01", "2026-12-24", branchId = "branch-1")
        assertTrue(ledgerRes is AppResult.Success)
        val ledger = (ledgerRes as AppResult.Success).value
        assertEquals(1, ledger.propertyEntries?.size)
        assertEquals(BigDecimal("600.00"), ledger.openingBalance)
        assertEquals(BigDecimal("500.00"), ledger.closingBalance)
        val ledgerReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("/api/cash/accounts/a1/ledger?fromDate=2026-12-01&toDate=2026-12-24", ledgerReq.path)
    }

    @Test
    fun cashViewModel_enforcesOwnerAndTransferPermissions() = runBlocking {
        sessionVault.saveNewSession(
            sampleSession(isOwner = false, permissions = listOf(BackendPermissions.WASOOLI_COLLECT)),
        )
        enqueueEmptyRefresh()
        val vm = track(CashViewModel(authRepo, cashRepo))
        vm.uiState.awaitState { it.session != null && !it.isLoading }
        waitAndDrainRequests(3)

        // Worker without expenses:manage cannot create transfers or owner actions
        vm.ensureDefaultAccounts()
        assertEquals("forbidden", vm.uiState.awaitState { it.actionError != null }.actionError?.code)
        vm.dismissActionError()

        vm.createAccount("BK1", "Bank", CashAccountTypes.BANK, null, null, "HDFC", "1234", null)
        assertEquals("forbidden", vm.uiState.awaitState { it.actionError != null }.actionError?.code)
        vm.dismissActionError()

        vm.prepareTransferConfirmation("a1", "a2", "100")
        assertEquals("forbidden", vm.uiState.awaitState { it.actionError != null }.actionError?.code)
        vm.dismissActionError()

        vm.approveClosing(DailyCashSessionDto(id = "s1", rowVersion = 1), "ok")
        assertEquals("forbidden", vm.uiState.awaitState { it.actionError != null }.actionError?.code)
        vm.dismissActionError()

        vm.rejectClosing(DailyCashSessionDto(id = "s1", rowVersion = 1), "no")
        assertEquals("forbidden", vm.uiState.awaitState { it.actionError != null }.actionError?.code)
        vm.dismissActionError()

        vm.reopenSession(DailyCashSessionDto(id = "s1", rowVersion = 1), "fix")
        assertEquals("forbidden", vm.uiState.awaitState { it.actionError != null }.actionError?.code)
        vm.dismissActionError()

        vm.reverseTransfer(InternalTransferDto(id = "t1"), "oops")
        assertEquals("forbidden", vm.uiState.awaitState { it.actionError != null }.actionError?.code)
    }

    @Test
    fun cashViewModel_reusesIdempotencyKeyAcrossTransientFailure_andRotatesAfterDefinitiveRejection() = runBlocking {
        sessionVault.saveNewSession(
            sampleSession(isOwner = false, permissions = listOf(BackendPermissions.EXPENSES_MANAGE)),
        )
        // Initial load: 2 transferable accounts
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """[
                    {"id":"a1","code":"SC-1","name":"Shop Cash","accountType":"ShopCash","branchId":"branch-1","isActive":true,"balance":2000.00,"rowVersion":1},
                    {"id":"a2","code":"BK-1","name":"HDFC Bank","accountType":"Bank","isActive":true,"balance":5000.00,"rowVersion":2}
                ]""",
            ),
        )
        server.enqueue(MockResponse().setResponseCode(200).setBody("[]"))
        server.enqueue(MockResponse().setResponseCode(200).setBody("[]"))

        val vm = track(CashViewModel(authRepo, cashRepo))
        val loaded = vm.uiState.awaitState { it.accounts.size == 2 && !it.isLoading }
        assertEquals(2, loaded.transferableAccounts.size)
        waitAndDrainRequests(3)

        vm.prepareTransferConfirmation("a1", "a2", "500.00", reference = "R1", notes = "Deposit")
        assertNotNull(vm.uiState.awaitState { it.pendingTransferConfirmation != null }.pendingTransferConfirmation)

        // First attempt: transient 500 error
        server.enqueue(MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Temporary failure"}"""))
        vm.confirmCreateTransfer()
        val err1 = vm.uiState.awaitState { !it.isSubmitting && it.actionError != null }
        val req1 = server.takeRequest(5, TimeUnit.SECONDS)!!
        val key1 = req1.getHeader("Idempotency-Key")
        assertNotNull(key1)
        assertEquals("server_error", err1.actionError?.code)

        // Second attempt: retry same draft -> must reuse exact same key
        server.enqueue(MockResponse().setResponseCode(422).setBody("""{"code":"day_closed","title":"Day already closed"}"""))
        vm.confirmCreateTransfer()
        val err2 = vm.uiState.awaitState { !it.isSubmitting && it.actionError?.code == "day_closed" }
        val req2 = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals(key1, req2.getHeader("Idempotency-Key"))
        assertEquals("day_closed", err2.actionError?.code)

        // Third attempt after definitive 422 rejection -> must rotate to a fresh key
        server.enqueue(
            MockResponse().setResponseCode(201).setBody(
                """{"id":"tr-9","transferNumber":"TRF-9","fromAccountId":"a1","toAccountId":"a2","amount":500.00,"transferDate":"2026-12-24"}""",
            ),
        )
        enqueueEmptyRefresh()
        vm.confirmCreateTransfer()
        val afterSuccess = vm.uiState.awaitState { !it.isSubmitting && it.pendingTransferConfirmation == null }
        val req3 = server.takeRequest(5, TimeUnit.SECONDS)!!
        val key3 = req3.getHeader("Idempotency-Key")
        assertNotNull(key3)
        assertNotEquals(key1, key3)
        assertNull(afterSuccess.pendingTransferConfirmation)
        waitAndDrainRequests(3)
    }

    @Test
    fun cashViewModel_validatesDiscrepancyReasonAndHandlesSessionApprovalFlow() = runBlocking {
        sessionVault.saveNewSession(sampleSession(isOwner = true, permissions = emptyList()))
        enqueueEmptyRefresh()
        val vm = track(CashViewModel(authRepo, cashRepo))
        vm.uiState.awaitState { it.session != null && !it.isLoading }
        waitAndDrainRequests(3)

        val openSession = DailyCashSessionDto(
            id = "ses-1",
            branchId = "branch-1",
            branchName = "Main",
            businessDate = "2026-12-24",
            status = CashSessionStatuses.OPEN,
            openingCash = BigDecimal("1000.00"),
            expectedClosingCash = BigDecimal("1500.00"),
            rowVersion = 3,
        )

        // Discrepancy without reason blocked locally
        vm.submitClosing(openSession, "1400.00", "", liveExpectedCash = BigDecimal("1500.00"))
        assertEquals("validation_error", vm.uiState.awaitState { it.actionError != null }.actionError?.code)
        vm.dismissActionError()

        // Discrepancy with reason submits successfully and refreshes detail
        val recordedRequests = mutableListOf<RecordedRequest>()
        var currentDetailBody =
            """{"session":{"id":"ses-1","branchId":"branch-1","status":"PendingApproval","expectedClosingCash":1500.00,"countedClosingCash":1400.00,"discrepancyAmount":-100.00,"rowVersion":4},"events":[]}"""
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                synchronized(recordedRequests) { recordedRequests.add(request) }
                val path = request.path.orEmpty()
                return when {
                    path == "/api/cash/sessions/ses-1/submit-closing" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"id":"ses-1","branchId":"branch-1","status":"PendingApproval","expectedClosingCash":1500.00,"countedClosingCash":1400.00,"discrepancyAmount":-100.00,"rowVersion":4}""",
                        )
                    path == "/api/cash/sessions/ses-1/approve" -> {
                        currentDetailBody =
                            """{"session":{"id":"ses-1","branchId":"branch-1","status":"Closed","expectedClosingCash":1500.00,"countedClosingCash":1400.00,"discrepancyAmount":-100.00,"rowVersion":5},"events":[]}"""
                        MockResponse().setResponseCode(200).setBody(
                            """{"id":"ses-1","branchId":"branch-1","status":"Closed","expectedClosingCash":1500.00,"countedClosingCash":1400.00,"discrepancyAmount":-100.00,"rowVersion":5}""",
                        )
                    }
                    path == "/api/cash/sessions/ses-1" ->
                        MockResponse().setResponseCode(200).setBody(currentDetailBody)
                    else -> MockResponse().setResponseCode(200).setBody("[]")
                }
            }
        }

        vm.submitClosing(openSession, "1400.00", "Short change", liveExpectedCash = BigDecimal("1500.00"))
        val pendingState = vm.uiState.awaitState {
            !it.isSubmitting && it.selectedSessionDetail?.session?.status == CashSessionStatuses.PENDING_APPROVAL
        }
        val submitReq = synchronized(recordedRequests) {
            recordedRequests.first { it.path == "/api/cash/sessions/ses-1/submit-closing" }
        }
        assertEquals("branch-1", submitReq.getHeader("X-Branch-Id"))
        assertNotNull(submitReq.getHeader("Idempotency-Key"))

        val loadedSession = pendingState.selectedSessionDetail?.session
        assertNotNull(loadedSession)
        assertEquals(CashSessionStatuses.PENDING_APPROVAL, loadedSession?.status)

        // Approve closing sends rowVersion 4
        vm.approveClosing(loadedSession!!, "Verified")
        val closedState = vm.uiState.awaitState {
            !it.isSubmitting && it.selectedSessionDetail?.session?.status == CashSessionStatuses.CLOSED
        }
        val approveReq = synchronized(recordedRequests) {
            recordedRequests.first { it.path == "/api/cash/sessions/ses-1/approve" }
        }
        assertTrue(approveReq.body.readUtf8().contains("\"expectedRowVersion\":4"))
        assertEquals(CashSessionStatuses.CLOSED, closedState.selectedSessionDetail?.session?.status)
    }

    @Test
    fun cashScreen_displaysTabsCopyErrorDetailsAndRoleAwareActions() {
        val workerSession = sampleSession(
            isOwner = false,
            permissions = listOf(BackendPermissions.EXPENSES_MANAGE),
        )
        val pendingAccount = FinancialAccountDto(
            id = "acc-pv",
            code = "PV-CLEAR",
            name = "Pending Clearing",
            accountType = CashAccountTypes.PENDING_VERIFICATION_CLEARING,
            isActive = true,
            isSystem = true,
            balance = BigDecimal("750.00"),
            rowVersion = 1,
        )
        val state = CashUiState(
            session = workerSession,
            activeBranch = BranchEntity(
                id = "branch-1",
                code = "S01",
                name = "Main Shop",
                address = null,
                phone = null,
                locationType = "Shop",
                maintainsCashBalance = true,
                holdsInventory = true,
                isActive = true,
                lastSyncedAtEpochMs = 0L,
            ),
            selectedTab = CashTab.ACCOUNTS,
            accounts = listOf(pendingAccount),
            error = ApiError(code = "cash_load_failed", message = "Unable to load cash", correlationId = "corr-cash-1"),
        )

        val selectedTabs = mutableListOf<CashTab>()
        composeRule.setContent {
            MuhaasibTheme {
                CashScreen(
                    state = state,
                    onSelectTab = { selectedTabs.add(it) },
                    onSetIncludeInactive = {},
                    onRefresh = {},
                    onEnsureDefaultAccounts = {},
                    onCreateAccount = { _, _, _, _, _, _, _, _ -> },
                    onUpdateAccount = { _, _, _, _, _ -> },
                    onToggleAccountStatus = {},
                    onOpenAccountLedger = { _, _, _ -> },
                    onCloseAccountLedger = {},
                    onPrepareTransfer = { _, _, _, _, _, _ -> },
                    onConfirmTransfer = {},
                    onDismissTransferConfirmation = {},
                    onOpenTransferDetail = {},
                    onCloseTransferDetail = {},
                    onReverseTransfer = { _, _, _ -> },
                    onOpenDailySession = { _, _, _ -> },
                    onOpenSessionDetail = {},
                    onCloseSessionDetail = {},
                    onSubmitClosing = { _, _, _, _ -> },
                    onApproveClosing = { _, _ -> },
                    onRejectClosing = { _, _ -> },
                    onReopenSession = { _, _ -> },
                    onDismissError = {},
                    onDismissActionError = {},
                )
            }
        }

        // Copy-error-details button (#64)
        composeRule.onNodeWithText("Copy details").assertIsDisplayed()
        // Owner-only buttons hidden for worker
        assertEquals(0, composeRule.onAllNodesWithText("New Account").fetchSemanticsNodes().size)
        assertEquals(0, composeRule.onAllNodesWithText("Defaults").fetchSemanticsNodes().size)
        assertEquals(0, composeRule.onAllNodesWithText("Edit").fetchSemanticsNodes().size)
        // Pending verification clearing note shown
        composeRule.onNodeWithText("Unverified UPI/Card receipts remain PENDING_VERIFICATION until reconciled.").assertIsDisplayed()
        // Tab switching works
        composeRule.onNodeWithText("Transfers").performClick()
        composeRule.onNodeWithText("Daily Close").performClick()
        assertEquals(listOf(CashTab.TRANSFERS, CashTab.DAILY_CLOSE), selectedTabs)
    }
}
