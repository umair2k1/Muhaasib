package com.muhaasib.app

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.hasAnyAncestor
import androidx.compose.ui.test.hasScrollAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.isDialog
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.compose.ui.test.performScrollToNode
import androidx.compose.ui.test.performTextInput
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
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
import com.muhaasib.app.data.repository.ApprovalDecisions
import com.muhaasib.app.data.repository.ApprovalOperationTypes
import com.muhaasib.app.data.repository.ApprovalsRepository
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.ui.approvals.ApprovalEvent
import com.muhaasib.app.ui.approvals.ApprovalFilterTab
import com.muhaasib.app.ui.approvals.ApprovalsScreen
import com.muhaasib.app.ui.approvals.ApprovalsUiState
import com.muhaasib.app.ui.approvals.ApprovalsViewModel
import com.muhaasib.app.ui.approvals.PriceSuggestionTerms
import com.muhaasib.app.ui.approvals.formatApprovalTimestamp
import com.muhaasib.app.ui.approvals.parseMetadataEntries
import com.muhaasib.app.ui.approvals.parsePriceSuggestionTerms
import com.muhaasib.app.ui.navigation.AppRoutes
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.navigation.ModuleCatalog
import com.muhaasib.app.ui.navigation.ModuleId
import com.muhaasib.app.ui.navigation.MoreModulesScreen
import com.muhaasib.app.ui.theme.MuhaasibTheme
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import kotlinx.coroutines.withTimeout
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal
import java.time.OffsetDateTime
import java.time.format.DateTimeFormatter
import java.util.Locale
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class ApprovalsRepositoryAndViewModelTests {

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
    private lateinit var approvalsRepo: ApprovalsRepository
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
        approvalsRepo = ApprovalsRepository(apiProvider)
    }

    @After
    fun tearDown() {
        try {
            createdViewModels.forEach { it.viewModelScope.cancel() }
            createdViewModels.clear()
            db.close()
            server.shutdown()
        } finally {
            Dispatchers.resetMain()
        }
    }

    private fun sampleSession(
        isOwner: Boolean,
        userId: String = if (isOwner) "u-owner" else "u-worker",
        activeBranchId: String = "branch-1",
    ) = StoredSession(
        accessToken = "tok",
        refreshToken = "t1.r",
        expiresAt = "2026-12-24T12:00:00Z",
        userId = userId,
        displayName = if (isOwner) "Owner" else "Worker",
        tenantId = "t-1",
        allBranches = isOwner,
        branchIds = listOf("branch-1", "branch-2"),
        permissions = if (isOwner) emptyList() else listOf(BackendPermissions.POS_CHECKOUT, BackendPermissions.EXPENSES_MANAGE),
        isOwner = isOwner,
        deviceId = "dev-owner-1",
        activeBranchId = activeBranchId,
    )

    private fun approvalJson(
        id: String,
        operationType: String = ApprovalOperationTypes.EXCESS_DISCOUNT,
        decision: String = ApprovalDecisions.PENDING,
        branchId: String = "branch-1",
        branchCode: String = "S1",
        branchName: String = "Main Shop",
        requester: String = "Ramesh",
        requestedValue: String = "450.00",
        baselineValue: String = "200.00",
        reason: String = "Regular customer discount",
        metadataJson: String? = """{"invoiceNo":"INV-101","discountPct":"15"}""",
        rowVersion: Int = 7,
        decisionComment: String? = null,
    ): String {
        val meta = if (metadataJson == null) "null" else "\"${metadataJson.replace("\"", "\\\"")}\""
        val note = if (decisionComment == null) "null" else "\"$decisionComment\""
        return """
            {
              "id": "$id",
              "tenantId": "t-1",
              "branchId": "$branchId",
              "branchCode": "$branchCode",
              "branchName": "$branchName",
              "operationType": "$operationType",
              "entityType": "Sale",
              "entityId": "sale-1",
              "requesterUserId": "u-worker",
              "requesterDisplayName": "$requester",
              "requesterDeviceId": "dev-w-1",
              "requestedAt": "2026-12-24T06:00:00Z",
              "requestedValue": $requestedValue,
              "baselineValue": $baselineValue,
              "requestReason": "$reason",
              "metadataJson": $meta,
              "decision": "$decision",
              "approverUserId": null,
              "approverDisplayName": null,
              "approverDeviceId": null,
              "decidedAt": null,
              "decisionComment": $note,
              "rowVersion": $rowVersion
            }
        """.trimIndent()
    }

    private fun pagedJson(items: List<String>, totalCount: Int = items.size, page: Int = 1, pageSize: Int = 30): String =
        """{"items":[${items.joinToString(",")}],"totalCount":$totalCount,"page":$page,"pageSize":$pageSize}"""

    private fun sampleDto(
        id: String = "app-1",
        decision: String = ApprovalDecisions.PENDING,
        operationType: String = ApprovalOperationTypes.EXCESS_DISCOUNT,
        rowVersion: Int = 7,
    ) = ApprovalRequestDto(
        id = id,
        tenantId = "t-1",
        branchId = "branch-1",
        branchCode = "S1",
        branchName = "Main Shop",
        operationType = operationType,
        entityType = "Sale",
        entityId = "sale-1",
        requesterUserId = "u-worker",
        requesterDisplayName = "Ramesh",
        requesterDeviceId = "dev-w-1",
        requestedAt = OffsetDateTime.parse("2026-12-24T06:00:00Z"),
        requestedValue = BigDecimal("450.00"),
        baselineValue = BigDecimal("200.00"),
        requestReason = "Regular customer discount",
        metadataJson = """{"invoiceNo":"INV-101","discountPct":"15"}""",
        decision = decision,
        rowVersion = rowVersion,
    )

    @Test
    fun moduleCatalog_wiresApprovalsRouteAsOwnerOnly() {
        val approvals = ModuleCatalog.all.first { it.id == ModuleId.APPROVALS }
        assertEquals(AppRoutes.APPROVALS, approvals.route)
        assertTrue(approvals.ownerOnly)
        assertTrue(approvals.isAvailable)
        assertNull(approvals.waveBadgeRes)
        assertTrue(ModuleCatalog.isVisibleTo(approvals, sampleSession(isOwner = true)))
        assertFalse(ModuleCatalog.isVisibleTo(approvals, sampleSession(isOwner = false)))
    }

    @Test
    fun approvalsRepository_forwardsFiltersSendsRowVersionAndParsesProblemErrors() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))

        // List with filters
        server.enqueue(MockResponse().setResponseCode(200).setBody(pagedJson(listOf(approvalJson("a-1")), totalCount = 4)))
        val listRes = approvalsRepo.listRequests(
            decision = ApprovalDecisions.PENDING,
            operationType = ApprovalOperationTypes.EXCESS_DISCOUNT,
            branchId = "branch-1",
            page = 2,
            pageSize = 20,
        )
        assertTrue(listRes is AppResult.Success)
        assertEquals(4, (listRes as AppResult.Success).value.totalCount)
        val listReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("GET", listReq.method)
        assertEquals("Pending", listReq.requestUrl?.queryParameter("decision"))
        assertEquals("ExcessDiscount", listReq.requestUrl?.queryParameter("operationType"))
        assertEquals("branch-1", listReq.requestUrl?.queryParameter("branchId"))
        assertEquals("2", listReq.requestUrl?.queryParameter("page"))
        assertEquals("20", listReq.requestUrl?.queryParameter("pageSize"))

        // Pending count lightweight query
        server.enqueue(MockResponse().setResponseCode(200).setBody(pagedJson(emptyList(), totalCount = 9, page = 1, pageSize = 1)))
        val countRes = approvalsRepo.getPendingCount()
        assertTrue(countRes is AppResult.Success)
        assertEquals(9, (countRes as AppResult.Success).value)
        val countReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("Pending", countReq.requestUrl?.queryParameter("decision"))
        assertEquals("1", countReq.requestUrl?.queryParameter("pageSize"))

        // Approve sends comment, isOffline=false, and expectedRowVersion
        server.enqueue(MockResponse().setResponseCode(200).setBody(approvalJson("a-1", decision = "Approved", decisionComment = "OK")))
        val approveRes = approvalsRepo.approve("a-1", comment = "  OK  ", expectedRowVersion = 12)
        assertTrue(approveRes is AppResult.Success)
        val approveReq = server.takeRequest(5, TimeUnit.SECONDS)!!
        assertEquals("POST", approveReq.method)
        assertEquals("/api/approvals/a-1/approve", approveReq.path)
        val approveBody = approveReq.body.readUtf8()
        assertTrue(approveBody.contains("\"comment\":\"OK\""))
        assertTrue(approveBody.contains("\"isOffline\":false"))
        assertTrue(approveBody.contains("\"expectedRowVersion\":12"))

        // Reject parses RFC 7807 ProblemDetails error
        server.enqueue(
            MockResponse()
                .setResponseCode(409)
                .setHeader("X-Correlation-ID", "corr-app-409")
                .setBody("""{"code":"approval_stale_state","title":"Request was already modified.","correlationId":"corr-app-409"}"""),
        )
        val rejectRes = approvalsRepo.reject("a-1", comment = "Too high", expectedRowVersion = 12)
        assertTrue(rejectRes is AppResult.Failure)
        val err = (rejectRes as AppResult.Failure).error
        assertEquals(409, err.httpStatus)
        assertEquals("approval_stale_state", err.code)
        assertEquals("corr-app-409", err.correlationId)
    }

    @Test
    fun approvalsViewModel_loadsFiltersApprovesAndRefreshesPendingCount() = runBlocking {
        val requests = CopyOnWriteArrayList<RecordedRequest>()
        val pendingCount = AtomicInteger(2)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                requests += request
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    path == "/api/approvals" && request.method == "GET" -> {
                        val decision = request.requestUrl?.queryParameter("decision")
                        val page = request.requestUrl?.queryParameter("page")?.toIntOrNull() ?: 1
                        val pageSize = request.requestUrl?.queryParameter("pageSize")?.toIntOrNull() ?: 30
                        if (pageSize == 1 && decision == "Pending") {
                            MockResponse().setResponseCode(200).setBody(pagedJson(emptyList(), totalCount = pendingCount.get(), page = 1, pageSize = 1))
                        } else if (decision == "Approved") {
                            MockResponse().setResponseCode(200).setBody(pagedJson(listOf(approvalJson("a-ok", decision = "Approved")), totalCount = 1))
                        } else if (decision == "Pending" && page == 2) {
                            MockResponse().setResponseCode(200).setBody(pagedJson(listOf(approvalJson("a-2")), totalCount = 2, page = 2))
                        } else if (decision == "Pending" && pendingCount.get() == 1) {
                            MockResponse().setResponseCode(200).setBody(pagedJson(listOf(approvalJson("a-2")), totalCount = 1))
                        } else {
                            MockResponse().setResponseCode(200).setBody(pagedJson(listOf(approvalJson("a-1")), totalCount = 2))
                        }
                    }
                    path == "/api/approvals/a-1" && request.method == "GET" -> {
                        MockResponse().setResponseCode(200).setBody(approvalJson("a-1", reason = "Updated detail reason"))
                    }
                    path == "/api/approvals/a-1/approve" && request.method == "POST" -> {
                        pendingCount.set(1)
                        MockResponse().setResponseCode(200).setBody(approvalJson("a-1", decision = "Approved", decisionComment = "Approved note"))
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        db.branchDao().replaceAllWithSync(
            listOf(
                BranchEntity(
                    id = "branch-1",
                    code = "S1",
                    name = "Main Shop",
                    address = null,
                    phone = null,
                    locationType = "Shop",
                    maintainsCashBalance = true,
                    holdsInventory = true,
                    isActive = true,
                    lastSyncedAtEpochMs = 0L,
                ),
            ),
            0L,
            db.syncMetadataDao(),
        )
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val vm = track(ApprovalsViewModel(authRepo, approvalsRepo))
        withTimeout(5_000) {
            vm.uiState.first { it.items.size == 1 && !it.isLoading }
        }

        assertEquals(1, vm.uiState.value.items.size)
        assertEquals(2, vm.uiState.value.pendingCount)
        assertTrue(vm.uiState.value.hasMore)

        // Load page 2 merges items
        vm.loadMore()
        withTimeout(5_000) {
            vm.uiState.first { it.items.map { row -> row.id } == listOf("a-1", "a-2") && !it.isLoadingMore }
        }

        // Open detail refreshes from server
        vm.openDetail(vm.uiState.value.items.first())
        withTimeout(5_000) {
            vm.uiState.first { it.selectedDetail?.requestReason == "Updated detail reason" }
        }
        assertEquals("Updated detail reason", vm.uiState.value.selectedDetail?.requestReason)

        // Approve closes detail, emits event, refreshes list & pending badge count
        vm.approve(vm.uiState.value.selectedDetail!!, "Approved note")
        val event = withTimeout(5_000) { vm.events.first() }
        assertEquals(ApprovalEvent.APPROVED, event)
        withTimeout(5_000) {
            vm.uiState.first { it.selectedDetail == null && it.pendingCount == 1 && it.items.map { row -> row.id } == listOf("a-2") }
        }
        val approveReq = requests.first { it.requestUrl?.encodedPath == "/api/approvals/a-1/approve" }
        assertTrue(approveReq.body.readUtf8().contains("\"expectedRowVersion\":7"))

        // Switch filter tab to Approved keeps pendingCount refreshed
        vm.selectFilter(ApprovalFilterTab.APPROVED)
        withTimeout(5_000) {
            vm.uiState.first { it.selectedFilter == ApprovalFilterTab.APPROVED && it.items.map { row -> row.id } == listOf("a-ok") }
        }
        assertEquals(1, vm.uiState.value.pendingCount)

        // Branch scoping & operation type filtering pass query params
        vm.setBranchScoped(true)
        vm.selectOperationType(ApprovalOperationTypes.EXPENSE_THRESHOLD)
        withTimeout(5_000) {
            vm.uiState.first { it.branchScoped && it.selectedOperationType == ApprovalOperationTypes.EXPENSE_THRESHOLD && !it.isLoading }
        }
        withTimeout(5_000) {
            kotlinx.coroutines.yield()
            while (requests.none {
                    it.requestUrl?.encodedPath == "/api/approvals" &&
                        it.requestUrl?.queryParameter("branchId") == "branch-1" &&
                        it.requestUrl?.queryParameter("operationType") == "ExpenseThreshold"
                }
            ) {
                kotlinx.coroutines.delay(25)
            }
        }
        val matchedFiltered = requests.first {
            it.requestUrl?.encodedPath == "/api/approvals" &&
                it.requestUrl?.queryParameter("pageSize") != "1" &&
                it.requestUrl?.queryParameter("branchId") == "branch-1" &&
                it.requestUrl?.queryParameter("operationType") == "ExpenseThreshold"
        }
        assertEquals("branch-1", matchedFiltered.requestUrl?.queryParameter("branchId"))
        assertEquals("ExpenseThreshold", matchedFiltered.requestUrl?.queryParameter("operationType"))
    }

    @Test
    fun approvalsViewModel_preventsDuplicateSubmit_andRefreshesOnStaleConflict() = runBlocking {
        val approveStarted = CountDownLatch(1)
        val approveRelease = CountDownLatch(1)
        val approveHits = AtomicInteger(0)
        val rejectHits = AtomicInteger(0)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    path == "/api/approvals" && request.method == "GET" ->
                        MockResponse().setResponseCode(200).setBody(pagedJson(listOf(approvalJson("a-1")), totalCount = 1))
                    path == "/api/approvals/a-1/approve" && request.method == "POST" -> {
                        approveHits.incrementAndGet()
                        approveStarted.countDown()
                        approveRelease.await(5, TimeUnit.SECONDS)
                        MockResponse().setResponseCode(200).setBody(approvalJson("a-1", decision = "Approved"))
                    }
                    path == "/api/approvals/a-1/reject" && request.method == "POST" -> {
                        rejectHits.incrementAndGet()
                        MockResponse()
                            .setResponseCode(409)
                            .setHeader("X-Correlation-ID", "corr-conflict-1")
                            .setBody("""{"code":"approval_stale_state","title":"Already decided","correlationId":"corr-conflict-1"}""")
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val vm = track(ApprovalsViewModel(authRepo, approvalsRepo))
        withTimeout(5_000) {
            vm.uiState.first { it.items.size == 1 && !it.isLoading }
        }
        val item = vm.uiState.value.items.first()

        // Fire two approve calls while first is in flight
        vm.approve(item, "First")
        assertTrue(approveStarted.await(5, TimeUnit.SECONDS))
        vm.approve(item, "Duplicate")
        assertEquals(1, approveHits.get())
        approveRelease.countDown()
        withTimeout(5_000) {
            vm.uiState.first { !it.isSubmitting }
        }

        // Stale conflict on reject surfaces RFC 7807 error with correlationId
        vm.reject(item, "Too late")
        withTimeout(5_000) {
            vm.uiState.first { it.actionError?.code == "approval_stale_state" }
        }
        assertEquals(1, rejectHits.get())
        assertEquals("corr-conflict-1", vm.uiState.value.actionError?.correlationId)
    }

    @Test
    fun approvalsViewModel_blocksWorkerAndClearsStateOnDemotionOrLogout() = runBlocking {
        sessionVault.saveNewSession(sampleSession(isOwner = false))
        val vm = track(ApprovalsViewModel(authRepo, approvalsRepo))
        kotlinx.coroutines.delay(50)

        assertFalse(vm.uiState.value.isOwner)
        assertEquals(0, server.requestCount)
        vm.refresh()
        vm.approve(sampleDto("a-1"), "hack")
        vm.reject(sampleDto("a-1"), "hack")
        kotlinx.coroutines.delay(50)
        assertEquals(0, server.requestCount)

        // Switching to owner loads approvals; signing out clears them immediately
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return if (path == "/api/approvals" && request.method == "GET") {
                    MockResponse().setResponseCode(200).setBody(pagedJson(listOf(approvalJson("a-owner")), totalCount = 1))
                } else {
                    MockResponse().setResponseCode(404)
                }
            }
        }
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        withTimeout(5_000) {
            vm.uiState.first { it.items.map { row -> row.id } == listOf("a-owner") }
        }

        sessionVault.clearSession()
        withTimeout(5_000) {
            vm.uiState.first { it.items.isEmpty() && it.pendingCount == 0 && !it.isOwner }
        }
        Unit
    }

    @Test
    fun approvalsScreen_ownerFlowsErrorBannerAndWorkerBlock() {
        var state by mutableStateOf(
            ApprovalsUiState(
                session = sampleSession(isOwner = false),
                items = listOf(sampleDto("a-1")),
                pendingCount = 3,
            ),
        )
        var approvedWith: Pair<String?, String?>? = null
        var rejectedId: String? = null

        composeRule.setContent {
            MuhaasibTheme {
                ApprovalsScreen(
                    state = state,
                    onSelectFilter = { state = state.copy(selectedFilter = it) },
                    onSelectOperationType = {},
                    onSetBranchScoped = {},
                    onRefresh = {},
                    onLoadMore = {},
                    onOpenDetail = { state = state.copy(selectedDetail = it) },
                    onCloseDetail = { state = state.copy(selectedDetail = null) },
                    onApprove = { item, note -> approvedWith = item.id to note },
                    onReject = { item, _ -> rejectedId = item.id },
                    onDismissError = {},
                    onDismissActionError = {},
                )
            }
        }

        // Worker sees blocked state and never sees request cards
        composeRule.onNodeWithText("Owner Access Required").assertIsDisplayed()
        assertEquals(0, composeRule.onAllNodesWithText("Excess Discount").fetchSemanticsNodes().size)

        // Owner sees list, badge, RFC 7807 error banner with Copy details, and one-tap actions
        composeRule.runOnIdle {
            state = state.copy(
                session = sampleSession(isOwner = true),
                error = ApiError(
                    code = "approval_stale_state",
                    message = "Already decided by another device.",
                    correlationId = "corr-ui-1",
                ),
            )
        }
        composeRule.waitForIdle()
        // Title lives in the single root TopAppBar; screen header shows pending badge & summary only.
        composeRule.onNodeWithText("Approvals Inbox").assertDoesNotExist()
        composeRule.onNodeWithText("3").assertIsDisplayed()
        composeRule.onNodeWithText("3 pending request(s)").assertIsDisplayed()
        composeRule.onNodeWithText("Copy details").assertIsDisplayed()
        composeRule.onNodeWithText("Excess Discount").assertIsDisplayed()

        // One-tap reject on card
        composeRule.onNodeWithText("Reject").performClick()
        assertEquals("a-1", rejectedId)

        // Open detail dialog, verify metadata, enter optional note, and approve
        composeRule.onNodeWithText("Excess Discount").performClick()
        composeRule.waitUntil(5_000) {
            composeRule.onAllNodesWithText("invoiceNo: INV-101").fetchSemanticsNodes().isNotEmpty()
        }
        composeRule.onNodeWithText("invoiceNo: INV-101").performScrollTo().assertIsDisplayed()
        composeRule.onNode(hasText("Owner Note (optional)") and hasAnyAncestor(isDialog())).performScrollTo().performTextInput("Approved for VIP")
        composeRule.onNode(hasText("Approve") and hasAnyAncestor(isDialog())).performClick()
        assertEquals("a-1" to "Approved for VIP", approvedWith)
    }

    @Test
    fun moreModulesScreen_displaysPendingBadgeForOwnerOnly() {
        var session by mutableStateOf(sampleSession(isOwner = false))

        composeRule.setContent {
            MuhaasibTheme {
                MoreModulesScreen(
                    session = session,
                    moduleBadges = mapOf(ModuleId.APPROVALS to 5),
                    onOpenRoute = {},
                )
            }
        }

        assertEquals(0, composeRule.onAllNodesWithText("Approvals").fetchSemanticsNodes().size)
        assertEquals(0, composeRule.onAllNodesWithText("5").fetchSemanticsNodes().size)

        composeRule.runOnIdle { session = sampleSession(isOwner = true) }
        composeRule.waitForIdle()
        composeRule.onNode(hasScrollAction()).performScrollToNode(hasText("Approvals"))
        composeRule.onNodeWithText("Approvals").assertIsDisplayed()
        composeRule.onNodeWithText("5").assertIsDisplayed()
    }

    @Test
    fun parseMetadataEntries_handlesValidArrayMalformedAndBlank() {
        assertEquals(
            listOf("invoiceNo" to "INV-1", "tags" to "a, b"),
            parseMetadataEntries("""{"invoiceNo":"INV-1","tags":["a","b"]}"""),
        )
        assertTrue(parseMetadataEntries("{not-json").isEmpty())
        assertTrue(parseMetadataEntries(null).isEmpty())
        assertTrue(parseMetadataEntries("   ").isEmpty())
    }

    @Test
    fun parsePriceSuggestionTerms_andLocaleTimestampFormatting() {
        assertEquals(
            PriceSuggestionTerms(
                sellPrice = BigDecimal("120.50"),
                wholesalePrice = BigDecimal("110.00"),
                minimumSellingPrice = BigDecimal("105.00"),
            ),
            parsePriceSuggestionTerms("""{"SellPrice":120.50,"WholesalePrice":110.00,"MinimumSellingPrice":"105.00"}"""),
        )
        assertEquals(
            PriceSuggestionTerms(
                sellPrice = BigDecimal("99.00"),
                wholesalePrice = null,
                minimumSellingPrice = null,
            ),
            parsePriceSuggestionTerms("""{"sellPrice":99.00,"wholesalePrice":null,"minimumSellingPrice":null}"""),
        )
        assertNull(parsePriceSuggestionTerms("{malformed"))
        assertNull(parsePriceSuggestionTerms("""{"unrelated":"value"}"""))

        val ts = OffsetDateTime.parse("2026-03-01T12:00:00Z")
        val enFmt = DateTimeFormatter.ofPattern("dd MMM yyyy", Locale.ENGLISH)
        val deFmt = DateTimeFormatter.ofPattern("dd MMM yyyy", Locale.GERMAN)
        val enOut = formatApprovalTimestamp(ts, enFmt).orEmpty()
        val deOut = formatApprovalTimestamp(ts, deFmt).orEmpty()
        assertTrue("Expected English month 'Mar' in '$enOut'", enOut.contains("Mar"))
        assertTrue("Expected German month 'März' or 'Mär' in '$deOut'", deOut.contains("Mär"))
    }

    @Test
    fun approvalsViewModel_invalidatesPaginationOnFilterAndBranchChange_andReloadsDetailOnConflict() = runBlocking {
        val requests = CopyOnWriteArrayList<RecordedRequest>()
        val failApprovedPage1 = java.util.concurrent.atomic.AtomicBoolean(true)
        val pendingCount = AtomicInteger(5)
        val staleDetailReturned = java.util.concurrent.atomic.AtomicBoolean(false)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                requests += request
                val path = request.requestUrl?.encodedPath.orEmpty()
                val decision = request.requestUrl?.queryParameter("decision")
                val branchId = request.requestUrl?.queryParameter("branchId")
                val pageSize = request.requestUrl?.queryParameter("pageSize")?.toIntOrNull() ?: 30
                return when {
                    path == "/api/approvals" && request.method == "GET" && pageSize == 1 && decision == "Pending" -> {
                        MockResponse().setResponseCode(200).setBody(pagedJson(emptyList(), totalCount = pendingCount.get(), page = 1, pageSize = 1))
                    }
                    path == "/api/approvals" && request.method == "GET" && decision == "Approved" -> {
                        if (failApprovedPage1.get()) {
                            MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Boom"}""")
                        } else {
                            MockResponse().setResponseCode(200).setBody(pagedJson(listOf(approvalJson("app-ok", decision = "Approved")), totalCount = 1))
                        }
                    }
                    path == "/api/approvals" && request.method == "GET" && branchId == "branch-2" -> {
                        MockResponse().setResponseCode(200).setBody(pagedJson(listOf(approvalJson("b2-1", branchId = "branch-2", branchCode = "S2")), totalCount = 1))
                    }
                    path == "/api/approvals" && request.method == "GET" -> {
                        MockResponse().setResponseCode(200).setBody(pagedJson(listOf(approvalJson("b1-1", branchId = "branch-1")), totalCount = 2))
                    }
                    path == "/api/approvals/b1-1/approve" && request.method == "POST" -> {
                        MockResponse()
                            .setResponseCode(409)
                            .setHeader("X-Correlation-ID", "corr-stale-detail")
                            .setBody("""{"code":"approval_stale_state","title":"Already decided","correlationId":"corr-stale-detail"}""")
                    }
                    path == "/api/approvals/b1-1" && request.method == "GET" -> {
                        val decisionText = if (staleDetailReturned.get()) "Approved" else "Pending"
                        val rv = if (staleDetailReturned.get()) 99 else 7
                        MockResponse().setResponseCode(200).setBody(approvalJson("b1-1", decision = decisionText, rowVersion = rv))
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        db.branchDao().replaceAllWithSync(
            listOf(
                BranchEntity("branch-1", "S1", "Shop 1", null, null, "Shop", true, true, true, 0L),
                BranchEntity("branch-2", "S2", "Shop 2", null, null, "Shop", true, true, true, 0L),
            ),
            0L,
            db.syncMetadataDao(),
        )
        sessionVault.saveNewSession(sampleSession(isOwner = true, activeBranchId = "branch-1"))
        val vm = track(ApprovalsViewModel(authRepo, approvalsRepo))
        withTimeout(5_000) {
            vm.uiState.first { it.items.map { r -> r.id } == listOf("b1-1") && !it.isLoading }
        }

        // 1. Switch to Approved when page 1 fails: incompatible Pending items cleared,
        //    loadMore() refused, AND owner-wide pending badge refreshes independently.
        pendingCount.set(7)
        vm.selectFilter(ApprovalFilterTab.APPROVED)
        withTimeout(5_000) {
            vm.uiState.first { !it.isLoading && it.error?.code == "server_error" && it.pendingCount == 7 }
        }
        assertTrue(vm.uiState.value.items.isEmpty())
        val reqsBeforeLoadMore = requests.size
        vm.loadMore()
        kotlinx.coroutines.delay(50)
        assertEquals(reqsBeforeLoadMore, requests.size)

        // Retry Approved succeeds
        failApprovedPage1.set(false)
        vm.refresh()
        withTimeout(5_000) {
            vm.uiState.first { it.items.map { r -> r.id } == listOf("app-ok") && !it.isLoading }
        }

        // 2. Branch change while branchScoped=true invalidates branch-1 items and reloads branch-2 page 1
        vm.selectFilter(ApprovalFilterTab.PENDING)
        vm.setBranchScoped(true)
        withTimeout(5_000) {
            vm.uiState.first { it.branchScoped && it.items.map { r -> r.id } == listOf("b1-1") && !it.isLoading }
        }
        sessionVault.updateActiveBranch("branch-2")
        withTimeout(5_000) {
            vm.uiState.first { it.items.map { r -> r.id } == listOf("b2-1") && !it.isLoading }
        }

        // 3. Stale conflict reloads open detail with latest server state while preserving actionError
        vm.openDetail(sampleDto("b1-1", decision = ApprovalDecisions.PENDING, rowVersion = 7))
        withTimeout(5_000) {
            vm.uiState.first { it.selectedDetail?.id == "b1-1" && !it.isLoadingDetail }
        }
        staleDetailReturned.set(true)
        vm.approve(vm.uiState.value.selectedDetail!!, "Retry")
        withTimeout(5_000) {
            vm.uiState.first {
                it.actionError?.code == "approval_stale_state" &&
                    it.selectedDetail?.decision == ApprovalDecisions.APPROVED &&
                    it.selectedDetail?.rowVersion == 99
            }
        }
        assertEquals("corr-stale-detail", vm.uiState.value.actionError?.correlationId)
        Unit
    }

    @Test
    fun approvalsViewModel_ordersConcurrentPendingCountWriters() = runBlocking {
        val oldCountStarted = CountDownLatch(1)
        val oldCountRelease = CountDownLatch(1)
        val firstCountReq = java.util.concurrent.atomic.AtomicBoolean(true)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                val pageSize = request.requestUrl?.queryParameter("pageSize")?.toIntOrNull() ?: 30
                return when {
                    path == "/api/approvals" && request.method == "GET" && pageSize == 1 -> {
                        if (firstCountReq.compareAndSet(true, false)) {
                            oldCountStarted.countDown()
                            oldCountRelease.await(5, TimeUnit.SECONDS)
                            MockResponse().setResponseCode(200).setBody(pagedJson(emptyList(), totalCount = 99, page = 1, pageSize = 1))
                        } else {
                            MockResponse().setResponseCode(200).setBody(pagedJson(emptyList(), totalCount = 3, page = 1, pageSize = 1))
                        }
                    }
                    path == "/api/approvals" && request.method == "GET" -> {
                        MockResponse().setResponseCode(200).setBody(pagedJson(listOf(approvalJson("a-1")), totalCount = 1))
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val vm = track(ApprovalsViewModel(authRepo, approvalsRepo))
        withTimeout(5_000) {
            vm.uiState.first { !it.isLoading && it.pendingCount == 1 }
        }

        // Launch older slow count fetch (would return 99), then trigger newer unfiltered refresh (returns 1)
        vm.refreshPendingCount()
        assertTrue(oldCountStarted.await(5, TimeUnit.SECONDS))
        vm.refresh()
        withTimeout(5_000) {
            vm.uiState.first { !it.isLoading && it.pendingCount == 1 }
        }
        oldCountRelease.countDown()
        kotlinx.coroutines.delay(100)
        // Older count=99 MUST NOT overwrite newer count=1
        assertEquals(1, vm.uiState.value.pendingCount)
        assertFalse(vm.uiState.value.pendingCountStale)
    }

    @Test
    fun approvalsScreen_priceSuggestionShowsAllTiersAndRequiresReview() {
        val priceDto = sampleDto(
            id = "ps-1",
            operationType = ApprovalOperationTypes.PRICE_SUGGESTION,
        ).copy(
            entityType = "ProductVariant",
            entityId = "var-42",
            metadataJson = """{"SellPrice":150.00,"WholesalePrice":130.00,"MinimumSellingPrice":120.00}""",
        )
        var openedId: String? = null

        composeRule.setContent {
            MuhaasibTheme {
                ApprovalsScreen(
                    state = ApprovalsUiState(
                        session = sampleSession(isOwner = true),
                        items = listOf(priceDto),
                        pendingCount = 1,
                    ),
                    onSelectFilter = {},
                    onSelectOperationType = {},
                    onSetBranchScoped = {},
                    onRefresh = {},
                    onLoadMore = {},
                    onOpenDetail = { openedId = it.id },
                    onCloseDetail = {},
                    onApprove = { _, _ -> error("Direct one-tap approve must not be offered for PriceSuggestion") },
                    onReject = { _, _ -> },
                    onDismissError = {},
                    onDismissActionError = {},
                )
            }
        }

        composeRule.onNodeWithText("Target: ProductVariant • var-42").assertIsDisplayed()
        composeRule.onNodeWithText("Sell: ₹150.00").assertIsDisplayed()
        composeRule.onNodeWithText("Wholesale: ₹130.00").assertIsDisplayed()
        composeRule.onNodeWithText("MSP: ₹120.00").assertIsDisplayed()
        assertEquals(0, composeRule.onAllNodesWithText("Approve").fetchSemanticsNodes().size)
        composeRule.onNodeWithText("Review").performClick()
        assertEquals("ps-1", openedId)
    }

    @Test
    fun approvalsViewModel_blocksDecisionsDuringDelayedAndFailedDetailReload_andAllowsRetry() = runBlocking {
        val reloadStarted = CountDownLatch(1)
        val reloadRelease = CountDownLatch(1)
        val approveHits = AtomicInteger(0)
        val rejectHits = AtomicInteger(0)
        val detailMode = AtomicInteger(0) // 0=ok Pending, 1=delayed 500, 2=ok Approved

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    path == "/api/approvals" && request.method == "GET" ->
                        MockResponse().setResponseCode(200).setBody(pagedJson(listOf(approvalJson("d-1")), totalCount = 1))
                    path == "/api/approvals/d-1/approve" && request.method == "POST" -> {
                        approveHits.incrementAndGet()
                        MockResponse()
                            .setResponseCode(409)
                            .setHeader("X-Correlation-ID", "corr-delay-1")
                            .setBody("""{"code":"approval_stale_state","title":"Already decided","correlationId":"corr-delay-1"}""")
                    }
                    path == "/api/approvals/d-1/reject" && request.method == "POST" -> {
                        rejectHits.incrementAndGet()
                        MockResponse().setResponseCode(409).setBody("""{"code":"approval_stale_state","title":"Already decided"}""")
                    }
                    path == "/api/approvals/d-1" && request.method == "GET" -> when (detailMode.get()) {
                        0 -> MockResponse().setResponseCode(200).setBody(approvalJson("d-1", decision = "Pending", rowVersion = 7))
                        1 -> {
                            reloadStarted.countDown()
                            reloadRelease.await(5, TimeUnit.SECONDS)
                            MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Temporary error"}""")
                        }
                        else -> MockResponse().setResponseCode(200).setBody(approvalJson("d-1", decision = "Approved", rowVersion = 42))
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val vm = track(ApprovalsViewModel(authRepo, approvalsRepo))
        withTimeout(5_000) {
            vm.uiState.first { it.items.map { r -> r.id } == listOf("d-1") && !it.isLoading }
        }
        vm.openDetail(vm.uiState.value.items.first())
        withTimeout(5_000) {
            vm.uiState.first { it.selectedDetail?.id == "d-1" && !it.isLoadingDetail }
        }

        // Trigger stale conflict whose detail reload is delayed and then fails
        detailMode.set(1)
        vm.approve(vm.uiState.value.selectedDetail!!, "Attempt 1")
        assertTrue(reloadStarted.await(5, TimeUnit.SECONDS))
        withTimeout(5_000) {
            vm.uiState.first { it.isLoadingDetail && it.detailReloadRequired }
        }
        // Decisions blocked while reload is in flight
        vm.approve(vm.uiState.value.selectedDetail!!, "Stale during load")
        assertEquals(1, approveHits.get())

        // Release failing reload -> actions STAY blocked, actionError preserved
        reloadRelease.countDown()
        withTimeout(5_000) {
            vm.uiState.first { !it.isLoadingDetail && it.detailReloadRequired }
        }
        assertEquals("approval_stale_state", vm.uiState.value.actionError?.code)
        vm.reject(vm.uiState.value.selectedDetail!!, "Stale after fail")
        kotlinx.coroutines.delay(50)
        assertEquals(0, rejectHits.get())
        assertEquals(1, approveHits.get())

        // Retry succeeds -> detail refreshed to Approved / rowVersion=42 and reload flag cleared
        detailMode.set(2)
        vm.retrySelectedDetailReload()
        withTimeout(5_000) {
            vm.uiState.first { !it.isLoadingDetail && !it.detailReloadRequired }
        }
        assertEquals(ApprovalDecisions.APPROVED, vm.uiState.value.selectedDetail?.decision)
        assertEquals(42, vm.uiState.value.selectedDetail?.rowVersion)
        assertEquals("corr-delay-1", vm.uiState.value.actionError?.correlationId)
    }

    @Test
    fun approvalsScreen_disablesDialogActionsWhenDetailReloadRequired() {
        var retried = false
        composeRule.setContent {
            MuhaasibTheme {
                ApprovalsScreen(
                    state = ApprovalsUiState(
                        session = sampleSession(isOwner = true),
                        items = listOf(sampleDto("d-1")),
                        selectedDetail = sampleDto("d-1"),
                        detailReloadRequired = true,
                        actionError = ApiError(
                            code = "approval_stale_state",
                            message = "Already decided",
                            correlationId = "corr-btn-1",
                        ),
                    ),
                    onSelectFilter = {},
                    onSelectOperationType = {},
                    onSetBranchScoped = {},
                    onRefresh = {},
                    onLoadMore = {},
                    onOpenDetail = {},
                    onCloseDetail = {},
                    onRetryDetailReload = { retried = true },
                    onApprove = { _, _ -> error("Must not invoke approve while reload required") },
                    onReject = { _, _ -> error("Must not invoke reject while reload required") },
                    onDismissError = {},
                    onDismissActionError = {},
                )
            }
        }

        composeRule.onNode(hasText("Approve") and hasAnyAncestor(isDialog())).assertIsNotEnabled()
        composeRule.onNode(hasText("Reject") and hasAnyAncestor(isDialog())).assertIsNotEnabled()
        composeRule.onNode(hasText("Retry") and hasAnyAncestor(isDialog())).performClick()
        assertTrue(retried)
    }

    @Test
    fun approvalsViewModel_refreshWithExplicitBranchOverride_neverReadsLaggingUiStateBranch() = runBlocking {
        val seenBranchParams = CopyOnWriteArrayList<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                val branchId = request.requestUrl?.queryParameter("branchId")
                val pageSize = request.requestUrl?.queryParameter("pageSize")?.toIntOrNull() ?: 30
                if (path == "/api/approvals" && request.method == "GET" && pageSize != 1) {
                    seenBranchParams += (branchId ?: "<none>")
                    val id = if (branchId == null) "item-unscoped" else "item-$branchId"
                    return MockResponse().setResponseCode(200).setBody(
                        pagedJson(listOf(approvalJson(id, branchId = branchId ?: "branch-a")), totalCount = 1),
                    )
                }
                return MockResponse().setResponseCode(200).setBody(pagedJson(emptyList(), totalCount = 0))
            }
        }

        db.branchDao().replaceAllWithSync(
            listOf(
                BranchEntity("branch-a", "SA", "Shop A", null, null, "Shop", true, true, true, 0L),
                BranchEntity("branch-b", "SB", "Shop B", null, null, "Shop", true, true, true, 0L),
            ),
            0L,
            db.syncMetadataDao(),
        )
        sessionVault.saveNewSession(sampleSession(isOwner = true, activeBranchId = "branch-a"))
        val vm = track(ApprovalsViewModel(authRepo, approvalsRepo))
        // Wait for init's combine collector to finish its initial unscoped load before switching filters
        withTimeout(5_000) {
            vm.uiState.first {
                !it.isLoading &&
                    it.activeBranch?.id == "branch-a" &&
                    it.items.map { r -> r.id } == listOf("item-unscoped")
            }
        }
        vm.setBranchScoped(true)
        withTimeout(5_000) {
            vm.uiState.first { it.items.map { r -> r.id } == listOf("item-branch-a") }
        }

        // Explicitly pass branch-b while uiState.value.activeBranch is still branch-a
        assertEquals("branch-a", vm.uiState.value.activeBranch?.id)
        vm.refreshWithObservedBranch("branch-b")
        withTimeout(5_000) {
            vm.uiState.first { it.items.map { r -> r.id } == listOf("item-branch-b") }
        }
        assertTrue(seenBranchParams.contains("branch-b"))

        // Explicitly pass null (cleared active branch) while uiState.value.activeBranch is still branch-a
        assertEquals("branch-a", vm.uiState.value.activeBranch?.id)
        vm.refreshWithObservedBranch(null)
        withTimeout(5_000) {
            vm.uiState.first { it.items.map { r -> r.id } == listOf("item-unscoped") }
        }
        assertEquals("<none>", seenBranchParams.last())
    }
}
