package com.muhaasib.app

import android.content.Context
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.lifecycle.viewModelScope
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.api.generated.models.WasooliAssignmentDto
import com.muhaasib.app.api.generated.models.WasooliDepositDto
import com.muhaasib.app.api.generated.models.WasooliWorkerReportDto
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
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.data.repository.WasooliAssignmentStatuses
import com.muhaasib.app.data.repository.WasooliDepositStatuses
import com.muhaasib.app.data.repository.WasooliPaymentModes
import com.muhaasib.app.data.repository.WasooliRepository
import com.muhaasib.app.ui.navigation.AppRoutes
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.navigation.ModuleCatalog
import com.muhaasib.app.ui.navigation.ModuleId
import com.muhaasib.app.ui.theme.MuhaasibTheme
import com.muhaasib.app.ui.wasooli.VerifyDepositDraft
import com.muhaasib.app.ui.wasooli.WasooliEvent
import com.muhaasib.app.ui.wasooli.WasooliScreen
import com.muhaasib.app.ui.wasooli.WasooliTab
import com.muhaasib.app.ui.wasooli.WasooliUiState
import com.muhaasib.app.ui.wasooli.WasooliViewModel
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.async
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.UnconfinedTestDispatcher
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
import java.util.UUID
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.atomic.AtomicInteger

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34])
class WasooliRepositoryAndViewModelTests {

    @get:Rule
    val composeRule = createComposeRule()

    private val testDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var db: MuhaasibDatabase
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var authRepo: AuthRepository
    private lateinit var customerRepo: CustomerRepository
    private lateinit var wasooliRepo: WasooliRepository
    private val createdViewModels = mutableListOf<WasooliViewModel>()

    private fun track(vm: WasooliViewModel): WasooliViewModel = vm.also { createdViewModels += it }

    private val shopA = BranchEntity(
        id = "shop-a",
        code = "SA",
        name = "Main Shop",
        address = "MG Road",
        phone = "9800000000",
        locationType = "Shop",
        maintainsCashBalance = true,
        holdsInventory = true,
        isActive = true,
        lastSyncedAtEpochMs = 1L,
    )

    private val shopB = shopA.copy(id = "shop-b", code = "SB", name = "West Shop")
    private val godown = shopA.copy(
        id = "godown-1",
        code = "GD1",
        name = "Central Godown",
        locationType = "Godown",
        maintainsCashBalance = false,
    )

    private fun sampleAssignmentJson(
        id: String = "assign-1",
        workerId: String = "worker-1",
        workerName: String = "Raju Collector",
        customerId: String = "cust-1",
        customerName: String = "Ramesh Traders",
        branchId: String? = "shop-a",
        status: String = WasooliAssignmentStatuses.ACTIVE,
        target: String = "1500.00",
        collected: String = "500.00",
        remaining: String = "1000.00",
    ): String = """
        {
          "id": "$id",
          "workerUserId": "$workerId",
          "workerDisplayName": "$workerName",
          "customerId": "$customerId",
          "customerName": "$customerName",
          "customerPhone": "9800000001",
          "customerAddress": "MG Road, Shop 12",
          "branchId": ${branchId?.let { "\"$it\"" } ?: "null"},
          "branchName": ${branchId?.let { "\"Main Shop\"" } ?: "null"},
          "consolidatedOutstandingBalance": 4000.00,
          "branchOutstandingBalance": 2500.00,
          "targetAmount": $target,
          "collectedAgainstAssignment": $collected,
          "remainingTargetAmount": $remaining,
          "dueDate": "2026-12-30",
          "notes": "Morning visit",
          "status": "$status",
          "assignedByUserId": "owner-1",
          "assignedByDisplayName": "Owner",
          "createdAt": "2026-12-20T10:00:00Z",
          "updatedAt": "2026-12-20T10:00:00Z",
          "rowVersion": 1,
          "recentPayments": []
        }
    """.trimIndent()

    private fun sampleCollectionJson(id: String = "col-1"): String = """
        {
          "collectionId": "$id",
          "customerAccountPaymentId": "pay-1",
          "assignmentId": "assign-1",
          "customerId": "cust-1",
          "customerName": "Ramesh Traders",
          "branchId": "shop-a",
          "branchName": "Main Shop",
          "workerUserId": "worker-1",
          "workerDisplayName": "Raju Collector",
          "enteredByUserId": "worker-1",
          "enteredByDisplayName": "Raju Collector",
          "source": "WorkerDeclared",
          "amount": 1500.00,
          "paymentMode": "Cash",
          "affectsWorkerCashInHand": true,
          "collectionDate": "2026-12-24",
          "createdAt": "2026-12-24T09:00:00Z",
          "workerCashInHandAfter": 1500.00,
          "customerConsolidatedBalanceAfter": 2500.00
        }
    """.trimIndent()

    private fun sampleDepositJson(
        id: String = "dep-1",
        branchId: String = "shop-a",
        status: String = WasooliDepositStatuses.PENDING_VERIFICATION,
        declared: String = "1500.00",
        verified: String? = null,
        discrepancy: String? = null,
    ): String = """
        {
          "id": "$id",
          "workerUserId": "worker-1",
          "workerDisplayName": "Raju Collector",
          "branchId": "$branchId",
          "branchName": "Main Shop",
          "declaredDepositAmount": $declared,
          "verifiedAmount": ${verified ?: "null"},
          "discrepancyAmount": ${discrepancy ?: "null"},
          "source": "WorkerSubmitted",
          "status": "$status",
          "depositDate": "2026-12-24",
          "submittedByUserId": "worker-1",
          "submittedByDisplayName": "Raju Collector",
          "submittedAt": "2026-12-24T10:00:00Z",
          "rowVersion": 2,
          "workerCashInHandAfter": 1500.00
        }
    """.trimIndent()

    private fun sampleLedgerJson(
        workerId: String = "worker-1",
        cashInHand: String = "1500.00",
        pending: String = "500.00",
        available: String = "1000.00",
    ): String = """
        {
          "workerUserId": "$workerId",
          "workerDisplayName": "Raju Collector",
          "currentCashInHand": $cashInHand,
          "pendingDepositAmount": $pending,
          "availableToDeposit": $available,
          "entries": [
            {
              "id": 1,
              "workerUserId": "$workerId",
              "branchId": "shop-a",
              "branchName": "Main Shop",
              "entryType": "CollectionDeclared",
              "debit": 1500.00,
              "credit": 0.00,
              "runningBalance": 1500.00,
              "entryDate": "2026-12-24",
              "refId": "col-1",
              "recordedByUserId": "$workerId",
              "recordedByDisplayName": "Raju Collector",
              "createdAt": "2026-12-24T09:00:00Z"
            }
          ]
        }
    """.trimIndent()

    private fun sampleReportJson(): String = """
        {
          "collectionBasisLabel": "Recorded / Declared Collections",
          "disclaimer": "Amounts reflect recorded/declared collections only. Software cannot detect undeclared physical cash.",
          "totalDeclaredCashCollected": 1500.00,
          "totalOwnerDirectCashCollected": 0.00,
          "totalNonCashCollected": 200.00,
          "totalRecordedCollected": 1700.00,
          "totalVerifiedCashDeposited": 1000.00,
          "totalPendingDepositAmount": 0.00,
          "totalRejectedDepositAmount": 0.00,
          "totalDepositShortfallDiscrepancy": 500.00,
          "totalCashInHandAsOfNow": 500.00,
          "workers": [
            {
              "workerUserId": "worker-1",
              "workerDisplayName": "Raju Collector",
              "declaredCashCollected": 1500.00,
              "ownerDirectCashCollected": 0.00,
              "totalCashCollected": 1500.00,
              "nonCashCollected": 200.00,
              "totalRecordedCollected": 1700.00,
              "verifiedCashDeposited": 1000.00,
              "pendingDepositAmount": 0.00,
              "rejectedDepositAmount": 0.00,
              "depositShortfallDiscrepancy": 500.00,
              "cashInHandAsOfNow": 500.00,
              "cashInHandDeltaInRange": 500.00,
              "activeAssignmentCount": 1,
              "completedAssignmentCount": 0,
              "totalTargetAmount": 1500.00,
              "totalCollectedAgainstAssignments": 1500.00
            }
          ]
        }
    """.trimIndent()

    private fun jsonResponse(body: String, code: Int = 200): MockResponse =
        MockResponse().setResponseCode(code).setHeader("Content-Type", "application/json").setBody(body)

    private fun saveSession(
        userId: String,
        displayName: String,
        isOwner: Boolean,
        allBranches: Boolean,
        branchIds: List<String>,
        permissions: List<String>,
    ) {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok",
                refreshToken = "ref",
                expiresAt = "2099-01-01T00:00:00Z",
                userId = userId,
                displayName = displayName,
                tenantId = "t-1",
                allBranches = allBranches,
                branchIds = branchIds,
                permissions = permissions,
                isOwner = isOwner,
                deviceId = "dev-1",
                activeBranchId = branchIds.firstOrNull(),
                serverBaseUrl = server.url("/").toString().trimEnd('/'),
            ),
        )
    }

    @Before
    fun setUp() {
        Dispatchers.setMain(testDispatcher)
        server = MockWebServer()
        server.start()

        val context = ApplicationProvider.getApplicationContext<Context>()
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()

        runBlocking {
            db.branchDao().replaceAllWithSync(listOf(shopA, shopB, godown), 1_700_000_000_000L, db.syncMetadataDao())
        }

        val vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val bus = SessionEventBus()
        val headers = MuhaasibHeadersInterceptor(sessionVault, deviceProvider)
        val auth = TokenAuthenticator(sessionVault, deviceProvider, bus)
        apiProvider = MuhaasibApiProvider(sessionVault, headers, auth)
        val cacheCoordinator = SessionCacheCoordinator()
        val clock = FakeClockProvider()
        authRepo = AuthRepository(apiProvider, sessionVault, deviceProvider, db.branchDao(), db.syncMetadataDao(), db, clock, cacheCoordinator, testDispatcher)
        customerRepo = CustomerRepository(apiProvider, db.customerDao(), db.syncMetadataDao(), clock, cacheCoordinator, testDispatcher)
        wasooliRepo = WasooliRepository(apiProvider, testDispatcher)
    }

    @After
    fun tearDown() {
        createdViewModels.forEach { it.viewModelScope.cancel() }
        createdViewModels.clear()
        db.close()
        server.shutdown()
        Dispatchers.resetMain()
    }

    @Test
    fun moduleCatalog_exposesWasooliForOwnerAndPermittedWorkersOnly() {
        val wasooliItem = ModuleCatalog.all.first { it.id == ModuleId.WASOOLI }
        assertEquals(AppRoutes.WASOOLI, wasooliItem.route)
        assertNull(wasooliItem.waveBadgeRes)

        val owner = StoredSession("a", "r", "", "u1", "Owner", "t1", true, emptyList(), emptyList(), true, "d1", "https://x")
        val collector = owner.copy(isOwner = false, permissions = listOf(BackendPermissions.WASOOLI_COLLECT))
        val manager = owner.copy(isOwner = false, permissions = listOf(BackendPermissions.WASOOLI_MANAGE))
        val cashier = owner.copy(isOwner = false, permissions = listOf(BackendPermissions.POS_CHECKOUT))

        assertTrue(ModuleCatalog.isVisibleTo(wasooliItem, owner))
        assertTrue(ModuleCatalog.isVisibleTo(wasooliItem, collector))
        assertTrue(ModuleCatalog.isVisibleTo(wasooliItem, manager))
        assertFalse(ModuleCatalog.isVisibleTo(wasooliItem, cashier))
    }

    @Test
    fun workerRole_cannotManageOrCallWorkersEndpoint_andSeesOwnData() = runBlocking {
        val paths = CopyOnWriteArrayList<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                paths += request.path.orEmpty()
                return when {
                    request.path?.startsWith("/api/wasooli/assignments") == true ->
                        jsonResponse("""{"items":[${sampleAssignmentJson()}],"totalCount":1,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/collections") == true ->
                        jsonResponse("""{"items":[${sampleCollectionJson()}],"totalCount":1,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/deposits") == true ->
                        jsonResponse("""{"items":[${sampleDepositJson()}],"totalCount":1,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/cash-ledger") == true ->
                        jsonResponse(sampleLedgerJson())
                    request.path?.startsWith("/api/wasooli/reports/workers") == true ->
                        jsonResponse(sampleReportJson())
                    request.path?.startsWith("/api/customers") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    else -> jsonResponse("{}", 404)
                }
            }
        }

        saveSession("worker-1", "Raju", isOwner = false, allBranches = false, branchIds = listOf("shop-a"), permissions = listOf(BackendPermissions.WASOOLI_COLLECT))
        val vm = track(WasooliViewModel(authRepo, wasooliRepo, customerRepo))
        val state = withTimeout(5_000) {
            vm.uiState.first {
                it.canCollect &&
                    it.assignments.size == 1 &&
                    it.collections.size == 1 &&
                    it.deposits.size == 1 &&
                    it.cashLedger != null &&
                    it.workerReport != null
            }
        }

        assertFalse(state.isOwner)
        assertFalse(state.canManage)
        assertTrue(state.canCollect)
        assertEquals(1, state.assignments.size)
        assertEquals(1, state.collections.size)
        assertEquals(1, state.deposits.size)
        assertNotNull(state.cashLedger)
        assertNotNull(state.workerReport)
        assertFalse(paths.any { it.startsWith("/api/wasooli/workers") })
    }

    @Test
    fun branchScopedManager_canOnlyManageDepositsInAccessibleBranch() = runBlocking {
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when {
                request.path?.startsWith("/api/wasooli/workers") == true ->
                    jsonResponse("""[{"id":"worker-1","displayName":"Raju Collector","isActive":true}]""")
                request.path?.startsWith("/api/wasooli/assignments") == true ->
                    jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                request.path?.startsWith("/api/wasooli/collections") == true ->
                    jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                request.path?.startsWith("/api/wasooli/deposits") == true ->
                    jsonResponse("""{"items":[${sampleDepositJson("dep-a", "shop-a")},${sampleDepositJson("dep-b", "shop-b")}],"totalCount":2,"page":1,"pageSize":50}""")
                request.path?.startsWith("/api/wasooli/cash-ledger") == true ->
                    jsonResponse(sampleLedgerJson())
                request.path?.startsWith("/api/wasooli/reports/workers") == true ->
                    jsonResponse(sampleReportJson())
                request.path?.startsWith("/api/customers") == true ->
                    jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                else -> jsonResponse("{}", 404)
            }
        }

        saveSession("mgr-1", "Shop A Mgr", isOwner = false, allBranches = false, branchIds = listOf("shop-a"), permissions = listOf(BackendPermissions.WASOOLI_MANAGE))
        val vm = track(WasooliViewModel(authRepo, wasooliRepo, customerRepo))
        val state = withTimeout(5_000) {
            vm.uiState.first { it.canManage && it.workers.size == 1 && it.deposits.size == 2 }
        }

        assertTrue(state.canManage)
        assertFalse(state.isOwner)
        assertTrue(state.canManageDepositBranch("shop-a"))
        assertFalse(state.canManageDepositBranch("shop-b"))
        assertEquals(1, state.workers.size)
    }

    @Test
    fun recordCollection_locksIdempotencyKeyOn500_andReusesSameKeyOnRetry() = runBlocking {
        val attempts = AtomicInteger(0)
        val keys = CopyOnWriteArrayList<String>()

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (request.method == "POST" && request.path == "/api/wasooli/collections") {
                    keys += request.getHeader("Idempotency-Key").orEmpty()
                    return if (attempts.incrementAndGet() == 1) {
                        jsonResponse("""{"code":"server_error","title":"Temporary error"}""", 500)
                    } else {
                        jsonResponse(sampleCollectionJson(), 201)
                    }
                }
                return when {
                    request.path?.startsWith("/api/wasooli/assignments") == true ->
                        jsonResponse("""{"items":[${sampleAssignmentJson()}],"totalCount":1,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/collections") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/deposits") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/cash-ledger") == true ->
                        jsonResponse(sampleLedgerJson())
                    request.path?.startsWith("/api/wasooli/reports/workers") == true ->
                        jsonResponse(sampleReportJson())
                    request.path?.startsWith("/api/customers") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    else -> jsonResponse("{}", 404)
                }
            }
        }

        saveSession("worker-1", "Raju", isOwner = false, allBranches = false, branchIds = listOf("shop-a"), permissions = listOf(BackendPermissions.WASOOLI_COLLECT))
        val vm = track(WasooliViewModel(authRepo, wasooliRepo, customerRepo))
        val loaded = withTimeout(5_000) {
            vm.uiState.first { it.canCollect && it.assignments.size == 1 && !it.isLoadingAssignments }
        }
        val eventDeferred = async(start = CoroutineStart.UNDISPATCHED) { vm.events.first() }

        vm.openRecordCollectionDialog(loaded.assignments.first())
        vm.updateRecordCollectionDraft { it.copy(amountText = "500", paymentMode = WasooliPaymentModes.CASH) }
        vm.submitRecordCollection()

        val afterFail = withTimeout(5_000) {
            vm.uiState.first { !it.isSubmitting && it.pendingRecordCollectionDraft != null }
        }
        assertNotNull(afterFail.pendingRecordCollectionDraft)
        assertTrue(afterFail.recordCollectionDraft!!.isLockedForRetry)
        assertEquals(1, keys.size)

        vm.submitRecordCollection()
        val afterRetry = withTimeout(5_000) {
            vm.uiState.first { !it.isSubmitting && it.pendingRecordCollectionDraft == null && it.recordCollectionDraft == null }
        }
        assertNull(afterRetry.pendingRecordCollectionDraft)
        assertNull(afterRetry.recordCollectionDraft)
        assertEquals(2, keys.size)
        assertEquals(keys[0], keys[1])
        assertEquals(WasooliEvent.COLLECTION_RECORDED, withTimeout(5_000) { eventDeferred.await() })
    }

    @Test
    fun ownerOnly_directEntry_succeedsAndWorkersAreBlocked() = runBlocking {
        val posted = AtomicInteger(0)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (request.method == "POST" && request.path == "/api/wasooli/collections/direct-entry") {
                    posted.incrementAndGet()
                    return jsonResponse(sampleCollectionJson("col-direct"), 201)
                }
                return when {
                    request.path?.startsWith("/api/wasooli/workers") == true ->
                        jsonResponse("""[{"id":"worker-1","displayName":"Raju Collector","isActive":true}]""")
                    request.path?.startsWith("/api/wasooli/assignments") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/collections") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/deposits") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/cash-ledger") == true ->
                        jsonResponse(sampleLedgerJson())
                    request.path?.startsWith("/api/wasooli/reports/workers") == true ->
                        jsonResponse(sampleReportJson())
                    request.path?.startsWith("/api/customers") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    else -> jsonResponse("{}", 404)
                }
            }
        }

        // Manager without isOwner cannot open or submit direct owner entry
        saveSession("mgr-1", "Mgr", isOwner = false, allBranches = true, branchIds = listOf("shop-a"), permissions = listOf(BackendPermissions.WASOOLI_MANAGE))
        val mgrVm = track(WasooliViewModel(authRepo, wasooliRepo, customerRepo))
        withTimeout(5_000) { mgrVm.uiState.first { it.canManage && it.workers.size == 1 } }
        mgrVm.openDirectOwnerCollectionDialog()
        assertNull(mgrVm.uiState.value.directOwnerCollectionDraft)

        // Owner can open and submit direct owner entry
        saveSession("owner-1", "Owner", isOwner = true, allBranches = true, branchIds = listOf("shop-a"), permissions = emptyList())
        val ownerVm = track(WasooliViewModel(authRepo, wasooliRepo, customerRepo))
        withTimeout(5_000) { ownerVm.uiState.first { it.isOwner && it.workers.size == 1 && it.branches.size == 3 } }
        val eventDeferred = async(start = CoroutineStart.UNDISPATCHED) { ownerVm.events.first() }

        ownerVm.openDirectOwnerCollectionDialog()
        ownerVm.updateDirectOwnerCollectionDraft {
            it.copy(workerUserId = "worker-1", customerId = "cust-1", branchId = "shop-a", amountText = "1000", depositImmediately = true)
        }
        ownerVm.submitDirectOwnerCollection()
        withTimeout(5_000) {
            ownerVm.uiState.first { !it.isSubmitting && it.directOwnerCollectionDraft == null }
        }
        assertEquals(1, posted.get())
        assertEquals(WasooliEvent.DIRECT_COLLECTION_RECORDED, withTimeout(5_000) { eventDeferred.await() })
    }

    @Test
    fun submitDeposit_rejectsGodownBranchAndInsufficientAvailableCash() = runBlocking {
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when {
                request.path?.startsWith("/api/wasooli/assignments") == true ->
                    jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                request.path?.startsWith("/api/wasooli/collections") == true ->
                    jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                request.path?.startsWith("/api/wasooli/deposits") == true ->
                    jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                request.path?.startsWith("/api/wasooli/cash-ledger") == true ->
                    jsonResponse(sampleLedgerJson(cashInHand = "1500.00", pending = "500.00", available = "1000.00"))
                request.path?.startsWith("/api/wasooli/reports/workers") == true ->
                    jsonResponse(sampleReportJson())
                request.path?.startsWith("/api/customers") == true ->
                    jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                else -> jsonResponse("{}", 404)
            }
        }

        saveSession("worker-1", "Raju", isOwner = false, allBranches = false, branchIds = listOf("shop-a", "godown-1"), permissions = listOf(BackendPermissions.WASOOLI_COLLECT))
        val vm = track(WasooliViewModel(authRepo, wasooliRepo, customerRepo))
        withTimeout(5_000) {
            vm.uiState.first { it.canCollect && it.branches.size == 3 && it.cashLedger != null }
        }

        vm.openSubmitDepositDialog()
        withTimeout(5_000) { vm.uiState.first { it.submitDepositLedger != null } }
        vm.updateSubmitDepositDraft { it.copy(branchId = "godown-1", declaredAmountText = "500") }
        vm.submitDeposit()
        assertEquals("non_shop_location_not_allowed", vm.uiState.value.submitDepositDraft?.lastError?.code)

        vm.updateSubmitDepositDraft { it.copy(branchId = "shop-a", declaredAmountText = "1200") }
        vm.submitDeposit()
        assertEquals("insufficient_worker_cash_in_hand", vm.uiState.value.submitDepositDraft?.lastError?.code)
    }

    @Test
    fun repository_sendsIdempotencyAndBranchHeadersOnVerifyAndReject() = runTest {
        val captured = CopyOnWriteArrayList<RecordedRequest>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                captured += request
                return jsonResponse(sampleDepositJson(status = WasooliDepositStatuses.VERIFIED, verified = "1000.00", discrepancy = "500.00"))
            }
        }

        saveSession("owner-1", "Owner", isOwner = true, allBranches = true, branchIds = listOf("shop-a"), permissions = emptyList())
        val key = UUID.randomUUID()
        val res = wasooliRepo.verifyDeposit(
            id = "dep-1",
            verifiedAmount = BigDecimal("1000.00"),
            branchId = "shop-b",
            notes = "Short by 500",
            expectedRowVersion = 2,
            idempotencyKey = key,
        )

        assertTrue(res is AppResult.Success)
        val req = captured.single()
        assertEquals("/api/wasooli/deposits/dep-1/verify", req.path)
        assertEquals(key.toString(), req.getHeader("Idempotency-Key"))
        assertEquals("shop-b", req.getHeader("X-Branch-Id"))
    }

    @Test
    fun composeUi_showsRoleGatedControls_disclaimer_shortfallPreview_andCopyErrorDetails() {
        val sampleAssignment = WasooliAssignmentDto(
            id = "a-1",
            workerUserId = "w-1",
            workerDisplayName = "Raju",
            customerId = "c-1",
            customerName = "Ramesh Traders",
            customerPhone = "9800000001",
            customerAddress = "MG Road",
            consolidatedOutstandingBalance = BigDecimal("4000.00"),
            targetAmount = BigDecimal("1500.00"),
            collectedAgainstAssignment = BigDecimal("500.00"),
            remainingTargetAmount = BigDecimal("1000.00"),
            status = WasooliAssignmentStatuses.ACTIVE,
        )
        val sampleReport = WasooliWorkerReportDto(
            collectionBasisLabel = "Recorded / Declared Collections",
            disclaimer = "Amounts reflect recorded/declared collections only. Software cannot detect undeclared physical cash.",
            totalRecordedCollected = BigDecimal("1700.00"),
            totalVerifiedCashDeposited = BigDecimal("1000.00"),
            totalDepositShortfallDiscrepancy = BigDecimal("500.00"),
        )
        val workerState = WasooliUiState(
            activeTab = WasooliTab.CASH_AND_REPORT,
            canCollect = true,
            canManage = false,
            isOwner = false,
            assignments = listOf(sampleAssignment),
            assignmentsTotalCount = 1,
            workerReport = sampleReport,
            actionError = ApiError(code = "boom", message = "Sync failed", correlationId = "corr-123"),
            verifyDepositDraft = VerifyDepositDraft(
                depositId = "dep-1",
                workerDisplayName = "Raju",
                branchId = "shop-a",
                declaredAmount = BigDecimal("1500.00"),
                rowVersion = 1,
                verifiedAmountText = "1000",
            ),
        )

        composeRule.setContent {
            MuhaasibTheme {
                WasooliScreen(
                    state = workerState,
                    onSelectTab = {},
                    onSetBranchScoped = {},
                    onSetWorkerFilter = {},
                    onSetLedgerWorker = {},
                    onSetAssignmentStatusFilter = {},
                    onSetCollectionSourceFilter = {},
                    onSetDepositStatusFilter = {},
                    onRefreshAll = {},
                    onSyncCustomers = {},
                    onLoadMoreAssignments = {},
                    onLoadMoreCollections = {},
                    onLoadMoreDeposits = {},
                    onOpenAssignmentDetail = {},
                    onCloseAssignmentDetail = {},
                    onOpenCreateAssignment = {},
                    onUpdateCreateAssignmentDraft = {},
                    onDismissCreateAssignment = {},
                    onDiscardCreateAssignmentRetry = {},
                    onSubmitCreateAssignment = {},
                    onOpenEditAssignment = {},
                    onUpdateEditAssignmentDraft = {},
                    onDismissEditAssignment = {},
                    onSubmitEditAssignment = {},
                    onMarkAssignmentCompleted = {},
                    onOpenCancelAssignment = {},
                    onUpdateCancelAssignmentReason = {},
                    onDismissCancelAssignment = {},
                    onSubmitCancelAssignment = {},
                    onOpenRecordCollection = {},
                    onUpdateRecordCollectionDraft = {},
                    onDismissRecordCollection = {},
                    onDiscardRecordCollectionRetry = {},
                    onSubmitRecordCollection = {},
                    onOpenDirectOwnerCollection = {},
                    onUpdateDirectOwnerCollectionDraft = {},
                    onDismissDirectOwnerCollection = {},
                    onDiscardDirectOwnerCollectionRetry = {},
                    onSubmitDirectOwnerCollection = {},
                    onOpenSubmitDeposit = {},
                    onUpdateSubmitDepositDraft = {},
                    onDismissSubmitDeposit = {},
                    onDiscardSubmitDepositRetry = {},
                    onSubmitDeposit = {},
                    onOpenVerifyDeposit = {},
                    onUpdateVerifyDepositDraft = {},
                    onDismissVerifyDeposit = {},
                    onDiscardVerifyDepositRetry = {},
                    onSubmitVerifyDeposit = {},
                    onOpenRejectDeposit = {},
                    onUpdateRejectDepositReason = {},
                    onDismissRejectDeposit = {},
                    onDiscardRejectDepositRetry = {},
                    onSubmitRejectDeposit = {},
                    onDismissAssignmentsError = {},
                    onDismissAssignmentDetailError = {},
                    onDismissCollectionsError = {},
                    onDismissDepositsError = {},
                    onDismissLedgerError = {},
                    onDismissReportError = {},
                    onDismissActionError = {},
                )
            }
        }

        composeRule.onNodeWithText("Recorded / Declared Collections").assertIsDisplayed()
        composeRule.onNodeWithText("Amounts reflect recorded/declared collections only. Software cannot detect undeclared physical cash.").assertIsDisplayed()
        composeRule.onNodeWithText("Sync failed").assertIsDisplayed()
        composeRule.onNodeWithText("Copy details").assertIsDisplayed()
        composeRule.onNodeWithText("Shortfall of ₹500.00 will stay in worker cash-in-hand.").assertIsDisplayed()
    }

    @Test
    fun lockedDepositRetry_skipsAvailableCashCheck_andReusesIdempotencyKey() = runBlocking {
        val attempts = AtomicInteger(0)
        val keys = CopyOnWriteArrayList<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (request.method == "POST" && request.path == "/api/wasooli/deposits") {
                    keys += request.getHeader("Idempotency-Key").orEmpty()
                    return if (attempts.incrementAndGet() == 1) {
                        jsonResponse("""{"code":"server_error","title":"Timeout"}""", 500)
                    } else {
                        jsonResponse(sampleDepositJson(), 201)
                    }
                }
                return when {
                    request.path?.startsWith("/api/wasooli/assignments") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/collections") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/deposits") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/cash-ledger") == true -> {
                        val avail = if (attempts.get() == 0) "1000.00" else "0.00"
                        jsonResponse(sampleLedgerJson(cashInHand = "1000.00", pending = if (attempts.get() == 0) "0.00" else "1000.00", available = avail))
                    }
                    request.path?.startsWith("/api/wasooli/reports/workers") == true ->
                        jsonResponse(sampleReportJson())
                    request.path?.startsWith("/api/customers") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    else -> jsonResponse("{}", 404)
                }
            }
        }

        saveSession("worker-1", "Raju", isOwner = false, allBranches = false, branchIds = listOf("shop-a"), permissions = listOf(BackendPermissions.WASOOLI_COLLECT))
        val vm = track(WasooliViewModel(authRepo, wasooliRepo, customerRepo))
        withTimeout(5_000) { vm.uiState.first { it.canCollect && it.branches.size == 3 && it.cashLedger != null } }

        vm.openSubmitDepositDialog()
        withTimeout(5_000) { vm.uiState.first { it.submitDepositLedger != null } }
        vm.updateSubmitDepositDraft { it.copy(branchId = "shop-a", declaredAmountText = "1000") }
        vm.submitDeposit()
        withTimeout(5_000) { vm.uiState.first { !it.isSubmitting && it.pendingSubmitDepositDraft != null } }
        assertTrue(vm.uiState.value.submitDepositDraft!!.isLockedForRetry)

        // Reopen after refresh where ledger now shows available = 0.00
        vm.dismissSubmitDepositDialog()
        vm.openSubmitDepositDialog()
        withTimeout(5_000) { vm.uiState.first { it.submitDepositLedger?.availableToDeposit?.compareTo(BigDecimal.ZERO) == 0 } }

        vm.submitDeposit()
        withTimeout(5_000) { vm.uiState.first { !it.isSubmitting && it.pendingSubmitDepositDraft == null } }
        assertEquals(2, keys.size)
        assertEquals(keys[0], keys[1])
    }

    @Test
    fun createAssignments_pinsOriginalHeaderBranchOnRetry_andExposesWorkersError() = runBlocking {
        val branchHeaders = CopyOnWriteArrayList<String>()
        val keys = CopyOnWriteArrayList<String>()
        val attempts = AtomicInteger(0)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (request.method == "POST" && request.path == "/api/wasooli/assignments") {
                    branchHeaders += request.getHeader("X-Branch-Id").orEmpty()
                    keys += request.getHeader("Idempotency-Key").orEmpty()
                    return if (attempts.incrementAndGet() == 1) {
                        jsonResponse("""{"code":"server_error","title":"Lost response"}""", 500)
                    } else {
                        jsonResponse("[${sampleAssignmentJson()}]", 201)
                    }
                }
                if (request.path?.startsWith("/api/wasooli/workers") == true) {
                    return jsonResponse("""{"code":"workers_unavailable","title":"Failed to load workers"}""", 500)
                }
                return when {
                    request.path?.startsWith("/api/wasooli/assignments") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/collections") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/deposits") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/cash-ledger") == true ->
                        jsonResponse(sampleLedgerJson())
                    request.path?.startsWith("/api/wasooli/reports/workers") == true ->
                        jsonResponse(sampleReportJson())
                    request.path?.startsWith("/api/customers") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    else -> jsonResponse("{}", 404)
                }
            }
        }

        saveSession("owner-1", "Owner", isOwner = true, allBranches = true, branchIds = listOf("shop-a", "shop-b"), permissions = emptyList())
        val vm = track(WasooliViewModel(authRepo, wasooliRepo, customerRepo))
        withTimeout(5_000) { vm.uiState.first { it.isOwner && it.workersError != null } }
        assertEquals("workers_unavailable", vm.uiState.value.workersError?.code)

        vm.openCreateAssignmentDialog()
        vm.updateCreateAssignmentDraft { it.copy(workerUserId = "worker-1", customerId = "cust-1", branchId = null) }
        vm.submitCreateAssignment()
        withTimeout(5_000) { vm.uiState.first { !it.isSubmitting && it.pendingCreateAssignmentDraft != null } }

        // Simulate branch switch to shop-b before retry
        sessionVault.updateActiveBranch("shop-b")
        withTimeout(5_000) { vm.uiState.first { it.activeBranchId == "shop-b" } }

        vm.submitCreateAssignment()
        withTimeout(5_000) { vm.uiState.first { !it.isSubmitting && it.pendingCreateAssignmentDraft == null } }
        assertEquals(listOf("shop-a", "shop-a"), branchHeaders)
        assertEquals(keys[0], keys[1])
    }

    @Test
    fun switchingWorkers_invalidatesStaleLedger_reloadsDepositLedger_andGuardsForeignAssignmentCollect() = runBlocking {
        val ledgerRequests = CopyOnWriteArrayList<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (request.path?.startsWith("/api/wasooli/cash-ledger") == true) {
                    val workerId = request.requestUrl?.queryParameter("workerUserId") ?: "self"
                    ledgerRequests += workerId
                    return if (workerId == "worker-2") {
                        jsonResponse("""{"code":"ledger_error","title":"Ledger unavailable"}""", 500)
                    } else {
                        jsonResponse(sampleLedgerJson(workerId = workerId))
                    }
                }
                return when {
                    request.path?.startsWith("/api/wasooli/workers") == true ->
                        jsonResponse("""[{"id":"worker-1","displayName":"Raju","isActive":true},{"id":"worker-2","displayName":"Imran","isActive":true}]""")
                    request.path?.startsWith("/api/wasooli/assignments") == true ->
                        jsonResponse("""{"items":[${sampleAssignmentJson(workerId = "worker-2")}],"totalCount":1,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/collections") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/deposits") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.path?.startsWith("/api/wasooli/reports/workers") == true ->
                        jsonResponse(sampleReportJson())
                    request.path?.startsWith("/api/customers") == true ->
                        jsonResponse("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    else -> jsonResponse("{}", 404)
                }
            }
        }

        saveSession("owner-1", "Owner", isOwner = true, allBranches = true, branchIds = listOf("shop-a"), permissions = emptyList())
        val vm = track(WasooliViewModel(authRepo, wasooliRepo, customerRepo))
        withTimeout(5_000) { vm.uiState.first { it.isOwner && it.workers.size == 2 && it.assignments.size == 1 } }

        // Manager/Owner cannot open normal collection dialog for another worker's assignment
        vm.openRecordCollectionDialog(vm.uiState.value.assignments.first())
        assertNull(vm.uiState.value.recordCollectionDraft)

        // Load worker-1 ledger, then switch to worker-2 (which fails): stale worker-1 ledger must be cleared
        vm.setLedgerWorker("worker-1")
        withTimeout(5_000) { vm.uiState.first { it.cashLedger?.workerUserId == "worker-1" } }
        vm.setLedgerWorker("worker-2")
        withTimeout(5_000) { vm.uiState.first { !it.isLoadingLedger && it.ledgerError != null } }
        assertNull(vm.uiState.value.cashLedger)

        // Changing worker inside SubmitDepositDialog reloads submitDepositLedger for that worker
        vm.openSubmitDepositDialog()
        vm.updateSubmitDepositDraft { it.copy(workerUserId = "worker-1") }
        withTimeout(5_000) { vm.uiState.first { it.submitDepositLedger?.workerUserId == "worker-1" } }
        vm.updateSubmitDepositDraft { it.copy(workerUserId = "worker-2") }
        withTimeout(5_000) { vm.uiState.first { !it.isLoadingSubmitDepositLedger && it.submitDepositLedgerError != null } }
        assertNull(vm.uiState.value.submitDepositLedger)
    }

    @Test
    fun hindiDiscardAndCancelLabelsAreDistinct() {
        val baseContext = ApplicationProvider.getApplicationContext<Context>()
        val config = android.content.res.Configuration(baseContext.resources.configuration)
        config.setLocale(java.util.Locale("hi"))
        val hiContext = baseContext.createConfigurationContext(config)
        val cancel = hiContext.getString(R.string.action_cancel)
        val discard = hiContext.getString(R.string.wasooli_action_discard)
        assertTrue("Expected Hindi Discard ($discard) != Cancel ($cancel)", discard != cancel)
    }
}
