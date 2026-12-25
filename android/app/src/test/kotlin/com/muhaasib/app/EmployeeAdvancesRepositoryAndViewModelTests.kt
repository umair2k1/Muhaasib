package com.muhaasib.app

import android.content.Context
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.hasScrollAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.compose.ui.test.performScrollToNode
import androidx.lifecycle.viewModelScope
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.api.generated.models.CancelEmployeeAdvanceBody
import com.muhaasib.app.api.generated.models.CreateEmployeeAdvanceBody
import com.muhaasib.app.api.generated.models.DisburseEmployeeAdvanceBody
import com.muhaasib.app.api.generated.models.EmployeeAdvanceDetailDto
import com.muhaasib.app.api.generated.models.EmployeeAdvanceDto
import com.muhaasib.app.api.generated.models.EmployeeAdvanceLedgerEntryDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.RecordEmployeeAdvanceRepaymentBody
import com.muhaasib.app.api.generated.models.ReverseEmployeeAdvanceEntryBody
import com.muhaasib.app.api.generated.models.WasooliWorkerOptionDto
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
import com.muhaasib.app.data.repository.EmployeeAdvanceLedgerEntryTypes
import com.muhaasib.app.data.repository.EmployeeAdvanceStatuses
import com.muhaasib.app.data.repository.EmployeeAdvanceTypes
import com.muhaasib.app.data.repository.EmployeeAdvancesRepository
import com.muhaasib.app.data.repository.ExpensePaymentModes
import com.muhaasib.app.data.repository.ExpensesRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.data.repository.WasooliRepository
import com.muhaasib.app.ui.employeeadvances.EmployeeAdvancesEvent
import com.muhaasib.app.ui.employeeadvances.EmployeeAdvancesScreen
import com.muhaasib.app.ui.employeeadvances.EmployeeAdvancesTab
import com.muhaasib.app.ui.employeeadvances.EmployeeAdvancesUiState
import com.muhaasib.app.ui.employeeadvances.EmployeeAdvancesViewModel
import com.muhaasib.app.ui.navigation.AppRoutes
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.navigation.ModuleCatalog
import com.muhaasib.app.ui.navigation.ModuleId
import com.muhaasib.app.ui.theme.MuhaasibTheme
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.async
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import kotlinx.coroutines.withContext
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
import java.time.Instant
import java.time.ZoneId
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.atomic.AtomicInteger

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class EmployeeAdvancesRepositoryAndViewModelTests {

    @get:Rule
    val composeRule = createComposeRule()

    private val testDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var vault: InMemoryKeyValueVault
    private lateinit var db: MuhaasibDatabase
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var authRepo: AuthRepository
    private lateinit var advancesRepo: EmployeeAdvancesRepository
    private lateinit var wasooliRepo: WasooliRepository
    private lateinit var cashRepo: CashRepository
    private lateinit var expensesRepo: ExpensesRepository
    private lateinit var clock: FakeClockProvider
    private val activeVms = mutableListOf<EmployeeAdvancesViewModel>()

    private val branchShopId = "11111111-1111-1111-1111-111111111111"
    private val branchGodownId = "11111111-1111-1111-1111-111111111112"
    private val empAId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"
    private val empBId = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"
    private val advApprovedId = "22222222-2222-2222-2222-222222222222"
    private val advDisbursedId = "33333333-3333-3333-3333-333333333333"
    private val entryDisbId = "44444444-4444-4444-4444-444444444444"
    private val entryRepayId = "55555555-5555-5555-5555-555555555555"
    private val cashAcctId = "66666666-6666-6666-6666-666666666666"
    private val bankAcctId = "77777777-7777-7777-7777-777777777777"
    private val expenseId = "88888888-8888-8888-8888-888888888888"

    @Before
    fun setUp() {
        Dispatchers.setMain(testDispatcher)
        server = MockWebServer()
        server.start()
        val vault = InMemoryKeyValueVault()
        this.vault = vault
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val bus = SessionEventBus()
        val cacheCoord = SessionCacheCoordinator()
        clock = FakeClockProvider(Instant.parse("2026-12-25T08:00:00Z").toEpochMilli())
        apiProvider = MuhaasibApiProvider(
            sessionVault = sessionVault,
            headersInterceptor = MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            tokenAuthenticator = TokenAuthenticator(sessionVault, deviceProvider, bus),
        )
        val context = ApplicationProvider.getApplicationContext<Context>()
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .setQueryExecutor(Runnable::run)
            .setTransactionExecutor(Runnable::run)
            .build()
        authRepo = AuthRepository(
            apiProvider,
            sessionVault,
            deviceProvider,
            db.branchDao(),
            db.syncMetadataDao(),
            db,
            clock,
            cacheCoord,
        )
        advancesRepo = EmployeeAdvancesRepository(apiProvider, testDispatcher)
        wasooliRepo = WasooliRepository(apiProvider, testDispatcher)
        cashRepo = CashRepository(apiProvider, testDispatcher)
        expensesRepo = ExpensesRepository(apiProvider, testDispatcher)

        runBlocking {
            db.branchDao().insertAll(
                listOf(
                    BranchEntity(
                        id = branchShopId,
                        code = "SHP1",
                        name = "Main Shop",
                        address = null,
                        phone = null,
                        locationType = "Shop",
                        maintainsCashBalance = true,
                        holdsInventory = true,
                        isActive = true,
                        lastSyncedAtEpochMs = clock.nowEpochMs(),
                    ),
                    BranchEntity(
                        id = branchGodownId,
                        code = "GDN1",
                        name = "Central Godown",
                        address = null,
                        phone = null,
                        locationType = "Godown",
                        maintainsCashBalance = false,
                        holdsInventory = true,
                        isActive = true,
                        lastSyncedAtEpochMs = clock.nowEpochMs(),
                    ),
                ),
            )
        }
    }

    @After
    fun tearDown() {
        activeVms.forEach { it.viewModelScope.cancel() }
        activeVms.clear()
        testDispatcher.scheduler.advanceUntilIdle()
        db.close()
        server.shutdown()
        Dispatchers.resetMain()
    }

    private fun sampleSession(isOwner: Boolean = true, permissions: List<String> = emptyList()) = StoredSession(
        accessToken = "tok-1",
        refreshToken = "t1.r",
        expiresAt = "2026-12-26T12:00:00Z",
        userId = if (isOwner) "u-owner" else "u-worker",
        displayName = if (isOwner) "Owner" else "Worker",
        tenantId = "t-1",
        allBranches = isOwner,
        branchIds = listOf(branchShopId),
        permissions = permissions,
        isOwner = isOwner,
        deviceId = "dev-1",
        activeBranchId = branchShopId,
    )

    private suspend fun awaitUntil(
        timeoutMs: Long = 5_000L,
        predicate: () -> Boolean,
    ) {
        // Wait on real wall clock for Room/OkHttp background threads; fail with diagnostic message if timed out.
        withContext(Dispatchers.Default) {
            withTimeout(timeoutMs) {
                while (!predicate()) {
                    delay(15)
                }
            }
        }
    }

    private fun createVm(): EmployeeAdvancesViewModel {
        val vm = EmployeeAdvancesViewModel(
            authRepository = authRepo,
            advancesRepository = advancesRepo,
            wasooliRepository = wasooliRepo,
            cashRepository = cashRepo,
            expensesRepository = expensesRepo,
            clockProvider = clock,
            keyValueVault = vault,
            zoneId = ZoneId.of("Asia/Kolkata"),
        )
        activeVms.add(vm)
        return vm
    }

    private fun advanceJson(
        id: String,
        empId: String = empAId,
        empName: String = "Tariq Khan",
        type: String = EmployeeAdvanceTypes.SALARY_ADVANCE,
        status: String = EmployeeAdvanceStatuses.APPROVED,
        principal: String = "5000.00",
        disbursed: String = "0.00",
        repaid: String = "0.00",
        deducted: String = "0.00",
        outstanding: String = "0.00",
        advanceDate: String = "2026-12-20",
        disbursementDate: String? = null,
        rowVersion: Int = 1,
    ): String = """
        {
          "id": "$id",
          "employeeUserId": "$empId",
          "employeeName": "$empName",
          "branchId": "$branchShopId",
          "branchName": "Main Shop",
          "advanceType": "$type",
          "principalAmount": $principal,
          "totalDisbursed": $disbursed,
          "totalRepaid": $repaid,
          "totalSalaryDeducted": $deducted,
          "outstandingBalance": $outstanding,
          "advanceDate": "$advanceDate",
          "status": "$status",
          "notes": "Urgent",
          "createdByUserId": "u-owner",
          "createdByName": "Owner",
          "createdAt": "2026-12-20T06:00:00Z",
          "approvedByUserId": "u-owner",
          "approvedByName": "Owner",
          "approvedAt": "2026-12-20T06:00:00Z",
          ${if (disbursementDate != null) """"disbursementDate": "$disbursementDate", "disbursedAt": "2026-12-21T06:00:00Z", "disbursedByName": "Owner", "disbursementPaymentMode": "Cash",""" else ""}
          "updatedAt": "2026-12-20T06:00:00Z",
          "rowVersion": $rowVersion
        }
    """.trimIndent()

    private fun detailJson(
        advanceJsonStr: String,
        entriesJson: String = "[]",
    ): String = """{"advance": $advanceJsonStr, "entries": $entriesJson}"""

    private fun defaultDispatcher(
        requests: CopyOnWriteArrayList<RecordedRequest> = CopyOnWriteArrayList(),
        listBody: () -> String = {
            """{"items":[${advanceJson(advApprovedId)},${advanceJson(advDisbursedId, empId = empBId, empName = "Bilal Ahmed", type = EmployeeAdvanceTypes.EMPLOYEE_LOAN, status = EmployeeAdvanceStatuses.DISBURSED, principal = "10000.00", disbursed = "10000.00", repaid = "2000.00", deducted = "1000.00", outstanding = "7000.00", disbursementDate = "2026-12-21", rowVersion = 3)}],"totalCount":2,"page":1,"pageSize":50}"""
        },
        workersBody: () -> String = {
            """[{"id":"$empAId","displayName":"Tariq Khan","isActive":true},{"id":"$empBId","displayName":"Bilal Ahmed","isActive":true}]"""
        },
        accountsBody: () -> String = {
            """[{"id":"$cashAcctId","code":"CASH-SHP1","name":"Main Shop Cash","accountType":"${CashAccountTypes.SHOP_CASH}","branchId":"$branchShopId","isActive":true},{"id":"$bankAcctId","code":"BANK-1","name":"HDFC Current","accountType":"${CashAccountTypes.BANK}","branchId":null,"isActive":true}]"""
        },
        expensesBody: () -> String = {
            """{"items":[{"id":"$expenseId","branchId":"$branchShopId","description":"December Salary","amount":25000.00,"category":"Salary","expenseDate":"2026-12-25","paymentMode":"BankTransfer"}],"totalCount":1,"page":1,"pageSize":50}"""
        },
        overrideHandler: ((RecordedRequest) -> MockResponse?)? = null,
    ): Dispatcher = object : Dispatcher() {
        override fun dispatch(request: RecordedRequest): MockResponse {
            requests.add(request)
            overrideHandler?.invoke(request)?.let { return it }
            val path = request.requestUrl?.encodedPath.orEmpty()
            return when {
                request.method == "GET" && path == "/api/employee-advances" ->
                    MockResponse().setResponseCode(200).setBody(listBody())
                request.method == "GET" && path == "/api/employee-advances/$advDisbursedId" ->
                    MockResponse().setResponseCode(200).setBody(
                        detailJson(
                            advanceJson(
                                advDisbursedId,
                                empId = empBId,
                                empName = "Bilal Ahmed",
                                type = EmployeeAdvanceTypes.EMPLOYEE_LOAN,
                                status = EmployeeAdvanceStatuses.DISBURSED,
                                principal = "10000.00",
                                disbursed = "10000.00",
                                repaid = "2000.00",
                                deducted = "1000.00",
                                outstanding = "7000.00",
                                disbursementDate = "2026-12-21",
                                rowVersion = 3,
                            ),
                            """[
                              {"id":"$entryDisbId","advanceId":"$advDisbursedId","employeeUserId":"$empBId","branchId":"$branchShopId","branchName":"Main Shop","entryType":"Disbursement","debit":10000.00,"credit":0.00,"entryDate":"2026-12-21","paymentMode":"Cash","isReversed":false,"recordedByUserId":"u-owner","recordedByName":"Owner","createdAt":"2026-12-21T06:00:00Z"},
                              {"id":"$entryRepayId","advanceId":"$advDisbursedId","employeeUserId":"$empBId","branchId":"$branchShopId","branchName":"Main Shop","entryType":"Repayment","debit":0.00,"credit":2000.00,"entryDate":"2026-12-23","paymentMode":"Cash","isReversed":false,"recordedByUserId":"u-owner","recordedByName":"Owner","createdAt":"2026-12-23T06:00:00Z"}
                            ]""",
                        ),
                    )
                request.method == "GET" && path == "/api/wasooli/workers" ->
                    MockResponse().setResponseCode(200).setBody(workersBody())
                request.method == "GET" && path == "/api/cash/accounts" ->
                    MockResponse().setResponseCode(200).setBody(accountsBody())
                request.method == "GET" && path == "/api/expenses" ->
                    MockResponse().setResponseCode(200).setBody(expensesBody())
                else -> MockResponse().setResponseCode(404).setBody("""{"code":"not_found","message":"no stub for $path"}""")
            }
        }
    }

    @Test
    fun moduleCatalog_exposesEmployeeAdvancesRouteToOwnerOnly() {
        val item = ModuleCatalog.all.first { it.id == ModuleId.EMPLOYEE_ADVANCES }
        assertEquals(AppRoutes.EMPLOYEE_ADVANCES, item.route)
        assertTrue(item.ownerOnly)
        assertNull(item.waveBadgeRes)
        assertTrue(ModuleCatalog.isVisibleTo(item, sampleSession(isOwner = true)))
        assertFalse(
            ModuleCatalog.isVisibleTo(
                item,
                sampleSession(isOwner = false, permissions = listOf(BackendPermissions.EXPENSES_MANAGE, BackendPermissions.USERS_MANAGE)),
            ),
        )
    }

    @Test
    fun repository_callsAllSevenGeneratedEndpointsWithHeadersAndBodies() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val requests = CopyOnWriteArrayList<RecordedRequest>()
        server.dispatcher = defaultDispatcher(
            requests = requests,
            overrideHandler = { req ->
                val path = req.requestUrl?.encodedPath.orEmpty()
                when {
                    req.method == "POST" && path == "/api/employee-advances" ->
                        MockResponse().setResponseCode(201).setBody(advanceJson(advApprovedId))
                    req.method == "POST" && path == "/api/employee-advances/$advApprovedId/disburse" ->
                        MockResponse().setResponseCode(200).setBody(detailJson(advanceJson(advApprovedId, status = EmployeeAdvanceStatuses.DISBURSED, disbursed = "5000.00", outstanding = "5000.00", disbursementDate = "2026-12-25")))
                    req.method == "POST" && path == "/api/employee-advances/$advDisbursedId/repayments" ->
                        MockResponse().setResponseCode(200).setBody(detailJson(advanceJson(advDisbursedId, status = EmployeeAdvanceStatuses.DISBURSED, disbursed = "10000.00", repaid = "3000.00", outstanding = "7000.00")))
                    req.method == "POST" && path == "/api/employee-advances/$advDisbursedId/entries/$entryRepayId/reverse" ->
                        MockResponse().setResponseCode(200).setBody(detailJson(advanceJson(advDisbursedId, status = EmployeeAdvanceStatuses.DISBURSED, disbursed = "10000.00", repaid = "0.00", outstanding = "10000.00")))
                    req.method == "POST" && path == "/api/employee-advances/$advApprovedId/cancel" ->
                        MockResponse().setResponseCode(200).setBody(advanceJson(advApprovedId, status = EmployeeAdvanceStatuses.CANCELLED))
                    else -> null
                }
            },
        )

        // 1. List
        val listRes = advancesRepo.listAdvances(employeeUserId = empAId, branchId = branchShopId, advanceType = "SalaryAdvance", status = "Approved", page = 1, pageSize = 25)
        assertTrue(listRes is AppResult.Success)
        // 2. GetById
        val detailRes = advancesRepo.getAdvanceById(advDisbursedId)
        assertTrue(detailRes is AppResult.Success)
        assertEquals(2, (detailRes as AppResult.Success).value.propertyEntries?.size)
        // 3. Create
        val createRes = advancesRepo.createAdvance(
            CreateEmployeeAdvanceBody(empAId, "SalaryAdvance", BigDecimal("5000.00"), "2026-12-25", branchShopId, "Urgent"),
            idempotencyKey = "idem-create-1",
        )
        assertTrue(createRes is AppResult.Success)
        // 4. Disburse
        val disbRes = advancesRepo.disburseAdvance(
            advApprovedId,
            DisburseEmployeeAdvanceBody("Cash", "2026-12-25", branchShopId, cashAcctId, "REF-1", "Paid cash", 1),
            idempotencyKey = "idem-disb-1",
        )
        assertTrue(disbRes is AppResult.Success)
        // 5. Repay
        val repayRes = advancesRepo.recordRepayment(
            advDisbursedId,
            RecordEmployeeAdvanceRepaymentBody("SalaryDeduction", BigDecimal("1000.00"), "2026-12-25", null, branchShopId, null, expenseId, "SAL-DEC", "Deducted", 3),
            idempotencyKey = "idem-repay-1",
        )
        assertTrue(repayRes is AppResult.Success)
        // 6. Reverse
        val revRes = advancesRepo.reverseEntry(
            advDisbursedId,
            entryRepayId,
            ReverseEmployeeAdvanceEntryBody("Entered wrong amount", "2026-12-25", 3),
            idempotencyKey = "idem-rev-1",
        )
        assertTrue(revRes is AppResult.Success)
        // 7. Cancel
        val cancelRes = advancesRepo.cancelAdvance(
            advApprovedId,
            CancelEmployeeAdvanceBody("Not required", 1),
            idempotencyKey = "idem-cancel-1",
        )
        assertTrue(cancelRes is AppResult.Success)

        val listReq = requests[0]
        assertEquals("GET", listReq.method)
        assertEquals(empAId, listReq.requestUrl?.queryParameter("employeeUserId"))
        assertEquals(branchShopId, listReq.requestUrl?.queryParameter("branchId"))
        assertEquals("SalaryAdvance", listReq.requestUrl?.queryParameter("advanceType"))
        assertEquals("Approved", listReq.requestUrl?.queryParameter("status"))
        assertEquals(branchShopId, listReq.getHeader("X-Branch-Id"))

        assertEquals("idem-create-1", requests[2].getHeader("Idempotency-Key"))
        assertEquals("idem-disb-1", requests[3].getHeader("Idempotency-Key"))
        assertEquals("idem-repay-1", requests[4].getHeader("Idempotency-Key"))
        assertTrue(requests[4].body.readUtf8().contains(expenseId))
        assertEquals("idem-rev-1", requests[5].getHeader("Idempotency-Key"))
        assertEquals("idem-cancel-1", requests[6].getHeader("Idempotency-Key"))
    }

    @Test
    fun repository_propagatesForbiddenErrorWithCorrelationId() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = false))
        server.enqueue(
            MockResponse()
                .setResponseCode(403)
                .addHeader("X-Correlation-Id", "corr-adv-403")
                .setBody("""{"code":"forbidden","title":"Forbidden","detail":"Owner access required."}"""),
        )
        val res = advancesRepo.listAdvances()
        assertTrue(res is AppResult.Failure)
        val err = (res as AppResult.Failure).error
        assertEquals(403, err.httpStatus)
        assertEquals("forbidden", err.code)
        assertEquals("corr-adv-403", err.correlationId)
    }

    @Test
    fun viewModel_nonOwnerDoesNotCallBackendEndpoints() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = false))
        val requests = CopyOnWriteArrayList<RecordedRequest>()
        server.dispatcher = defaultDispatcher(requests = requests)

        val vm = createVm()
        testDispatcher.scheduler.advanceUntilIdle()

        assertFalse(vm.uiState.value.isOwner)
        assertTrue(requests.isEmpty())
    }

    @Test
    fun viewModel_ownerLoadsListWorkersAccountsAndComputesEmployeeSummaries() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        server.dispatcher = defaultDispatcher()

        val vm = createVm()
        awaitUntil {
            val s = vm.uiState.value
            s.isOwner && !s.isLoadingList && !s.isLoadingWorkers && !s.isLoadingAccounts &&
                s.advances.size == 2 && s.workers.size == 2 && s.paymentAccounts.size == 2
        }

        val state = vm.uiState.value
        assertTrue(state.isOwner)
        assertEquals(2, state.advances.size)
        assertEquals(2, state.workers.size)
        assertEquals(2, state.paymentAccounts.size)
        assertEquals(BigDecimal("5000.00"), state.totals.totalAwaitingDisbursement)
        assertEquals(BigDecimal("10000.00"), state.totals.totalDisbursed)
        assertEquals(BigDecimal("7000.00"), state.totals.totalOutstanding)

        // Sorted by outstanding descending
        assertEquals(2, state.employeeSummaries.size)
        assertEquals(empBId, state.employeeSummaries[0].employeeUserId)
        assertEquals(BigDecimal("7000.00"), state.employeeSummaries[0].totalOutstanding)
        assertEquals(empAId, state.employeeSummaries[1].employeeUserId)
    }

    @Test
    fun viewModel_createLocksOnAmbiguousFailure_reusesIdempotencyKey_andDiscardUnlocks() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val attempts = AtomicInteger(0)
        val createKeys = CopyOnWriteArrayList<String?>()
        server.dispatcher = defaultDispatcher(
            overrideHandler = { req ->
                if (req.method == "POST" && req.requestUrl?.encodedPath == "/api/employee-advances") {
                    createKeys.add(req.getHeader("Idempotency-Key"))
                    if (attempts.incrementAndGet() == 1) {
                        MockResponse().setResponseCode(500).setBody("""{"code":"server_error","detail":"Temporary outage"}""")
                    } else {
                        MockResponse().setResponseCode(201).setBody(advanceJson(advApprovedId))
                    }
                } else {
                    null
                }
            },
        )

        val vm = createVm()
        awaitUntil { vm.uiState.value.workers.isNotEmpty() && vm.uiState.value.advances.isNotEmpty() }

        val eventDeferred = async(start = CoroutineStart.UNDISPATCHED) { vm.events.first() }

        vm.openCreateDialog()
        // Validation rejects zero/negative/scientific/bad date before network call
        vm.updateCreateDraft { it.copy(principalAmountText = "0") }
        vm.submitCreateAdvance()
        assertEquals("invalid_advance_amount", vm.uiState.value.createDraft?.lastError?.code)
        vm.updateCreateDraft { it.copy(principalAmountText = "1e3") }
        vm.submitCreateAdvance()
        assertEquals("invalid_advance_amount", vm.uiState.value.createDraft?.lastError?.code)
        vm.updateCreateDraft { it.copy(principalAmountText = "2500.50", advanceDateText = "bad-date") }
        vm.submitCreateAdvance()
        assertEquals("invalid_advance_date", vm.uiState.value.createDraft?.lastError?.code)

        // First submit hits 500 -> locked for retry
        vm.updateCreateDraft { it.copy(advanceDateText = "2026-12-25", notes = "Medical") }
        vm.submitCreateAdvance()
        awaitUntil { !vm.uiState.value.isSubmittingAction && vm.uiState.value.createDraft?.lastError != null }
        assertTrue(vm.uiState.value.createDraft?.isLockedForRetry == true)
        assertEquals(1, createKeys.size)
        assertNotNull(createKeys[0])

        // Locked draft ignores edits and dismiss
        vm.updateCreateDraft { it.copy(principalAmountText = "9999") }
        assertEquals("2500.50", vm.uiState.value.createDraft?.principalAmountText)
        vm.dismissCreateDialog()
        assertNotNull(vm.uiState.value.createDraft)

        // Retry reuses the exact same Idempotency-Key and succeeds
        vm.submitCreateAdvance()
        awaitUntil { !vm.uiState.value.isSubmittingAction && vm.uiState.value.createDraft == null }
        assertEquals(2, createKeys.size)
        assertEquals(createKeys[0], createKeys[1])
        assertNull(vm.uiState.value.createDraft)
        assertEquals(EmployeeAdvancesEvent.ADVANCE_CREATED, withTimeout(2000) { eventDeferred.await() })

        // Discard unlocks a locked draft cleanly
        vm.openCreateDialog()
        vm.updateCreateDraft { it.copy(principalAmountText = "100.00", isLockedForRetry = true, idempotencyKey = "old-key") }
        vm.discardCreateRetry()
        assertNull(vm.uiState.value.createDraft)
    }

    @Test
    fun viewModel_disburseClearsIncompatibleAccount_andValidatesDateBeforeAdvance() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val bodies = CopyOnWriteArrayList<String>()
        server.dispatcher = defaultDispatcher(
            overrideHandler = { req ->
                if (req.method == "POST" && req.requestUrl?.encodedPath == "/api/employee-advances/$advApprovedId/disburse") {
                    bodies.add(req.body.readUtf8())
                    MockResponse().setResponseCode(200).setBody(
                        detailJson(advanceJson(advApprovedId, status = EmployeeAdvanceStatuses.DISBURSED, disbursed = "5000.00", outstanding = "5000.00", disbursementDate = "2026-12-25", rowVersion = 2)),
                    )
                } else {
                    null
                }
            },
        )

        val vm = createVm()
        awaitUntil { vm.uiState.value.advances.isNotEmpty() && vm.uiState.value.paymentAccounts.isNotEmpty() }

        val approved = vm.uiState.value.advances.first { it.id == advApprovedId }
        vm.openDisburseDialog(approved)
        // Pick ShopCash account, then switch to BankTransfer -> incompatible account cleared automatically
        vm.updateDisburseDraft { it.copy(paymentAccountId = cashAcctId) }
        assertEquals(cashAcctId, vm.uiState.value.disburseDraft?.paymentAccountId)
        vm.updateDisburseDraft { it.copy(paymentMode = ExpensePaymentModes.BANK_TRANSFER) }
        assertNull(vm.uiState.value.disburseDraft?.paymentAccountId)

        // Date earlier than advanceDate (2026-12-20) rejected client-side
        vm.updateDisburseDraft { it.copy(disbursementDateText = "2026-12-19", paymentAccountId = bankAcctId) }
        vm.submitDisburseAdvance()
        assertEquals("disbursement_date_before_advance_date", vm.uiState.value.disburseDraft?.lastError?.code)
        assertTrue(bodies.isEmpty())

        // Valid submit succeeds and passes expectedRowVersion
        vm.updateDisburseDraft { it.copy(disbursementDateText = "2026-12-25", reference = "UTR-123") }
        vm.submitDisburseAdvance()
        awaitUntil { !vm.uiState.value.isSubmittingAction && vm.uiState.value.disburseDraft == null }
        assertNull(vm.uiState.value.disburseDraft)
        assertEquals(1, bodies.size)
        assertTrue(bodies[0].contains(""""paymentAccountId":"$bankAcctId""""))
        assertTrue(bodies[0].contains(""""expectedRowVersion":1"""))
    }

    @Test
    fun viewModel_repaymentValidatesOutstandingAndSalaryDeductionMode() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val bodies = CopyOnWriteArrayList<String>()
        server.dispatcher = defaultDispatcher(
            overrideHandler = { req ->
                if (req.method == "POST" && req.requestUrl?.encodedPath == "/api/employee-advances/$advDisbursedId/repayments") {
                    bodies.add(req.body.readUtf8())
                    MockResponse().setResponseCode(200).setBody(
                        detailJson(advanceJson(advDisbursedId, status = EmployeeAdvanceStatuses.DISBURSED, disbursed = "10000.00", repaid = "2000.00", deducted = "2500.00", outstanding = "5500.00", disbursementDate = "2026-12-21", rowVersion = 4)),
                    )
                } else {
                    null
                }
            },
        )

        val vm = createVm()
        awaitUntil { vm.uiState.value.advances.isNotEmpty() && vm.uiState.value.paymentAccounts.isNotEmpty() }

        val disbursed = vm.uiState.value.advances.first { it.id == advDisbursedId }
        vm.openRepaymentDialog(disbursed)
        awaitUntil { vm.uiState.value.recentExpenses.isNotEmpty() }
        assertEquals(1, vm.uiState.value.recentExpenses.size)

        // Exceeds outstanding (7000)
        vm.updateRepaymentDraft { it.copy(amountText = "7500") }
        vm.submitRepayment()
        assertEquals("repayment_exceeds_outstanding", vm.uiState.value.repaymentDraft?.lastError?.code)

        // Date before disbursementDate (2026-12-21)
        vm.updateRepaymentDraft { it.copy(amountText = "1500", entryDateText = "2026-12-20") }
        vm.submitRepayment()
        assertEquals("repayment_date_before_disbursement", vm.uiState.value.repaymentDraft?.lastError?.code)

        // Switch to SalaryDeduction -> clears paymentAccountId and accepts linkedExpenseId
        vm.updateRepaymentDraft { it.copy(paymentAccountId = cashAcctId, entryDateText = "2026-12-25") }
        vm.updateRepaymentDraft { it.copy(entryType = EmployeeAdvanceLedgerEntryTypes.SALARY_DEDUCTION, linkedExpenseId = expenseId) }
        assertNull(vm.uiState.value.repaymentDraft?.paymentAccountId)
        assertEquals(expenseId, vm.uiState.value.repaymentDraft?.linkedExpenseId)

        vm.submitRepayment()
        awaitUntil { !vm.uiState.value.isSubmittingAction && vm.uiState.value.repaymentDraft == null }
        assertNull(vm.uiState.value.repaymentDraft)
        assertEquals(1, bodies.size)
        assertTrue(bodies[0].contains(""""entryType":"SalaryDeduction""""))
        assertTrue(bodies[0].contains(""""linkedExpenseId":"$expenseId""""))
        assertFalse(bodies[0].contains(""""paymentMode":"Cash""""))
    }

    @Test
    fun viewModel_reverseAndCancelEnforceReasonsAndStaleStateRefresh() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val detailLoads = AtomicInteger(0)
        server.dispatcher = defaultDispatcher(
            overrideHandler = { req ->
                val path = req.requestUrl?.encodedPath.orEmpty()
                when {
                    req.method == "GET" && path == "/api/employee-advances/$advDisbursedId" -> {
                        detailLoads.incrementAndGet()
                        null
                    }
                    req.method == "POST" && path == "/api/employee-advances/$advDisbursedId/entries/$entryRepayId/reverse" ->
                        MockResponse().setResponseCode(409).setBody("""{"code":"employee_advance_stale_state","detail":"Modified concurrently"}""")
                    req.method == "POST" && path == "/api/employee-advances/$advApprovedId/cancel" ->
                        MockResponse().setResponseCode(200).setBody(advanceJson(advApprovedId, status = EmployeeAdvanceStatuses.CANCELLED))
                    else -> null
                }
            },
        )

        val vm = createVm()
        awaitUntil { vm.uiState.value.advances.isNotEmpty() }

        vm.openAdvanceDetail(advDisbursedId)
        awaitUntil { vm.uiState.value.selectedDetail != null }
        val detail = vm.uiState.value.selectedDetail!!
        val repayEntry = detail.propertyEntries!!.first { it.id == entryRepayId }
        val beforeLoads = detailLoads.get()

        // Blank reason blocked client-side
        vm.openReverseEntryDialog(detail.advance!!, repayEntry)
        vm.submitReverseEntry()
        assertEquals("reversal_reason_required", vm.uiState.value.reverseDraft?.lastError?.code)

        // 409 stale_state on first attempt (definitively not committed) closes stale draft, surfaces actionError, and reloads detail
        vm.updateReverseDraft { it.copy(reason = "Duplicate entry") }
        vm.submitReverseEntry()
        awaitUntil { !vm.uiState.value.isSubmittingAction && vm.uiState.value.reverseDraft == null && detailLoads.get() > beforeLoads }
        assertNull(vm.uiState.value.reverseDraft)
        assertEquals("employee_advance_stale_state", vm.uiState.value.actionError?.code)
        assertTrue(detailLoads.get() > beforeLoads)

        // Cancel approved advance enforces reason
        val approved = vm.uiState.value.advances.first { it.id == advApprovedId }
        vm.openCancelDialog(approved)
        vm.submitCancelAdvance()
        assertEquals("cancel_reason_required", vm.uiState.value.cancelDraft?.lastError?.code)
        vm.updateCancelDraft { it.copy(reason = "Duplicate request") }
        vm.submitCancelAdvance()
        awaitUntil { !vm.uiState.value.isSubmittingAction && vm.uiState.value.cancelDraft == null }
        assertNull(vm.uiState.value.cancelDraft)
    }

    @Test
    fun screen_rendersOwnerOnlyFallback_forWorkers() {
        composeRule.setContent {
            MuhaasibTheme {
                EmployeeAdvancesScreen(
                    state = EmployeeAdvancesUiState(isOwner = false),
                    onSelectTab = {}, onRefreshAll = {}, onSetBranchScoped = {},
                    onSetEmployeeFilter = {}, onFilterByEmployeeAndShowAdvances = {},
                    onSetTypeFilter = {}, onSetStatusFilter = {}, onLoadMore = {},
                    onRetryWorkers = {}, onOpenAdvanceDetail = {}, onCloseAdvanceDetail = {},
                    onReloadDetail = {}, onOpenCreateDialog = {}, onUpdateCreateDraft = {},
                    onDismissCreateDialog = {}, onDiscardCreateRetry = {}, onSubmitCreateAdvance = {},
                    onOpenDisburseDialog = {}, onUpdateDisburseDraft = {}, onDismissDisburseDialog = {},
                    onDiscardDisburseRetry = {}, onSubmitDisburseAdvance = {}, onOpenRepaymentDialog = {},
                    onUpdateRepaymentDraft = {}, onDismissRepaymentDialog = {}, onDiscardRepaymentRetry = {},
                    onSubmitRepayment = {}, onOpenReverseEntryDialog = { _, _ -> }, onUpdateReverseDraft = {},
                    onDismissReverseDialog = {}, onDiscardReverseRetry = {}, onSubmitReverseEntry = {},
                    onOpenCancelDialog = {}, onUpdateCancelDraft = {}, onDismissCancelDialog = {},
                    onDiscardCancelRetry = {}, onSubmitCancelAdvance = {}, onDismissListError = {},
                    onDismissWorkersError = {}, onDismissDetailError = {}, onDismissActionError = {},
                )
            }
        }
        composeRule.onNodeWithText("Owner access required").assertIsDisplayed()
    }

    @Test
    fun screen_rendersAdvancesSummaryErrorCopyDetailsAndDetailLedgerGuards() {
        val sampleAdvance = EmployeeAdvanceDto(
            id = advDisbursedId,
            employeeUserId = empBId,
            employeeName = "Bilal Ahmed",
            branchId = branchShopId,
            branchName = "Main Shop",
            advanceType = EmployeeAdvanceTypes.EMPLOYEE_LOAN,
            principalAmount = BigDecimal("10000.00"),
            totalDisbursed = BigDecimal("10000.00"),
            totalRepaid = BigDecimal("2000.00"),
            totalSalaryDeducted = BigDecimal.ZERO,
            outstandingBalance = BigDecimal("8000.00"),
            advanceDate = "2026-12-20",
            disbursementDate = "2026-12-21",
            status = EmployeeAdvanceStatuses.DISBURSED,
            rowVersion = 2,
        )
        val disbEntry = EmployeeAdvanceLedgerEntryDto(
            id = entryDisbId,
            advanceId = advDisbursedId,
            entryType = EmployeeAdvanceLedgerEntryTypes.DISBURSEMENT,
            debit = BigDecimal("10000.00"),
            credit = BigDecimal.ZERO,
            entryDate = "2026-12-21",
            isReversed = false,
            recordedByName = "Owner",
        )
        val reversedRepayEntry = EmployeeAdvanceLedgerEntryDto(
            id = entryRepayId,
            advanceId = advDisbursedId,
            entryType = EmployeeAdvanceLedgerEntryTypes.REPAYMENT,
            debit = BigDecimal.ZERO,
            credit = BigDecimal("2000.00"),
            entryDate = "2026-12-22",
            isReversed = true,
            recordedByName = "Owner",
        )

        var currentState = EmployeeAdvancesUiState(
            isOwner = true,
            advances = listOf(sampleAdvance),
            totalCount = 1,
            workers = listOf(WasooliWorkerOptionDto(empBId, "Bilal Ahmed", true)),
            listError = ApiError(code = "server_error", message = "Temporary list failure", correlationId = "corr-adv-1"),
            selectedAdvanceId = advDisbursedId,
            selectedDetail = EmployeeAdvanceDetailDto(
                advance = sampleAdvance,
                propertyEntries = listOf(disbEntry, reversedRepayEntry),
            ),
        )

        composeRule.setContent {
            MuhaasibTheme {
                EmployeeAdvancesScreen(
                    state = currentState,
                    onSelectTab = {}, onRefreshAll = {}, onSetBranchScoped = {},
                    onSetEmployeeFilter = {}, onFilterByEmployeeAndShowAdvances = {},
                    onSetTypeFilter = {}, onSetStatusFilter = {}, onLoadMore = {},
                    onRetryWorkers = {}, onOpenAdvanceDetail = {}, onCloseAdvanceDetail = {},
                    onReloadDetail = {}, onOpenCreateDialog = {}, onUpdateCreateDraft = {},
                    onDismissCreateDialog = {}, onDiscardCreateRetry = {}, onSubmitCreateAdvance = {},
                    onOpenDisburseDialog = {}, onUpdateDisburseDraft = {}, onDismissDisburseDialog = {},
                    onDiscardDisburseRetry = {}, onSubmitDisburseAdvance = {}, onOpenRepaymentDialog = {},
                    onUpdateRepaymentDraft = {}, onDismissRepaymentDialog = {}, onDiscardRepaymentRetry = {},
                    onSubmitRepayment = {}, onOpenReverseEntryDialog = { _, _ -> }, onUpdateReverseDraft = {},
                    onDismissReverseDialog = {}, onDiscardReverseRetry = {}, onSubmitReverseEntry = {},
                    onOpenCancelDialog = {}, onUpdateCancelDraft = {}, onDismissCancelDialog = {},
                    onDiscardCancelRetry = {}, onSubmitCancelAdvance = {}, onDismissListError = {},
                    onDismissWorkersError = {}, onDismissDetailError = {}, onDismissActionError = {},
                )
            }
        }

        // Copy error details button exists per #64
        composeRule.onNodeWithText("Copy details").assertIsDisplayed()
        // Disbursement reversal disabled when net repayments exist, and reversed entry shows badge without Reverse button
        composeRule.onNodeWithText("Reverse repayments/deductions before reversing the disbursement.")
            .performScrollTo()
            .assertIsDisplayed()
        composeRule.onNodeWithText("Reverse")
            .performScrollTo()
            .assertIsNotEnabled()
        composeRule.onNodeWithText("Reversed")
            .performScrollTo()
            .assertIsDisplayed()
        assertEquals(1, composeRule.onAllNodesWithText("Reverse").fetchSemanticsNodes().size)
    }

    @Test
    fun screen_byEmployeeTab_displaysGroupedSummary() {
        val sampleAdvance = EmployeeAdvanceDto(
            id = advDisbursedId,
            employeeUserId = empBId,
            employeeName = "Bilal Ahmed",
            advanceType = EmployeeAdvanceTypes.EMPLOYEE_LOAN,
            principalAmount = BigDecimal("10000.00"),
            totalDisbursed = BigDecimal("10000.00"),
            totalRepaid = BigDecimal("2000.00"),
            totalSalaryDeducted = BigDecimal("1000.00"),
            outstandingBalance = BigDecimal("7000.00"),
            status = EmployeeAdvanceStatuses.DISBURSED,
        )
        var pickedEmp: String? = null
        composeRule.setContent {
            MuhaasibTheme {
                EmployeeAdvancesScreen(
                    state = EmployeeAdvancesUiState(
                        isOwner = true,
                        selectedTab = EmployeeAdvancesTab.BY_EMPLOYEE,
                        advances = listOf(sampleAdvance),
                        totalCount = 1,
                    ),
                    onSelectTab = {}, onRefreshAll = {}, onSetBranchScoped = {},
                    onSetEmployeeFilter = {}, onFilterByEmployeeAndShowAdvances = { pickedEmp = it },
                    onSetTypeFilter = {}, onSetStatusFilter = {}, onLoadMore = {},
                    onRetryWorkers = {}, onOpenAdvanceDetail = {}, onCloseAdvanceDetail = {},
                    onReloadDetail = {}, onOpenCreateDialog = {}, onUpdateCreateDraft = {},
                    onDismissCreateDialog = {}, onDiscardCreateRetry = {}, onSubmitCreateAdvance = {},
                    onOpenDisburseDialog = {}, onUpdateDisburseDraft = {}, onDismissDisburseDialog = {},
                    onDiscardDisburseRetry = {}, onSubmitDisburseAdvance = {}, onOpenRepaymentDialog = {},
                    onUpdateRepaymentDraft = {}, onDismissRepaymentDialog = {}, onDiscardRepaymentRetry = {},
                    onSubmitRepayment = {}, onOpenReverseEntryDialog = { _, _ -> }, onUpdateReverseDraft = {},
                    onDismissReverseDialog = {}, onDiscardReverseRetry = {}, onSubmitReverseEntry = {},
                    onOpenCancelDialog = {}, onUpdateCancelDraft = {}, onDismissCancelDialog = {},
                    onDiscardCancelRetry = {}, onSubmitCancelAdvance = {}, onDismissListError = {},
                    onDismissWorkersError = {}, onDismissDetailError = {}, onDismissActionError = {},
                )
            }
        }

        composeRule.onNodeWithText("Employees (1)").assertIsDisplayed()
        composeRule.onNodeWithText("Bilal Ahmed").performClick()
        assertEquals(empBId, pickedEmp)
    }

    @Test
    fun viewModel_persistsUnresolvedCreateAcrossProcessDeath_keepsLockOn403And2xxEmpty_andPinsBranchHeader() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val createAttempt = AtomicInteger(0)
        val seenKeys = CopyOnWriteArrayList<String?>()
        val seenBranches = CopyOnWriteArrayList<String?>()
        server.dispatcher = defaultDispatcher(
            overrideHandler = { req ->
                if (req.method == "POST" && req.requestUrl?.encodedPath == "/api/employee-advances") {
                    seenKeys.add(req.getHeader("Idempotency-Key"))
                    seenBranches.add(req.getHeader("X-Branch-Id"))
                    when (createAttempt.incrementAndGet()) {
                        1 -> MockResponse().setResponseCode(200).setBody("") // 2xx empty body -> ambiguous!
                        2 -> MockResponse().setResponseCode(403).setBody("""{"code":"forbidden","detail":"Temporarily denied"}""")
                        3 -> MockResponse().setResponseCode(409).setBody("""{"code":"idempotency_in_progress","detail":"Still processing"}""")
                        else -> MockResponse().setResponseCode(201).setBody(advanceJson(advApprovedId))
                    }
                } else {
                    null
                }
            },
        )

        val vm1 = createVm()
        awaitUntil { vm1.uiState.value.workers.isNotEmpty() }

        vm1.openCreateDialog()
        vm1.updateCreateDraft { it.copy(principalAmountText = "1234.50", advanceDateText = "2026-12-25", branchId = branchShopId) }
        vm1.submitCreateAdvance()
        // Attempt 1: 2xx empty body must lock the draft and persist it!
        awaitUntil { !vm1.uiState.value.isSubmittingAction && vm1.uiState.value.createDraft?.lastError != null }
        assertTrue(vm1.uiState.value.createDraft?.isLockedForRetry == true)
        val firstKey = seenKeys[0]
        assertEquals(branchShopId, seenBranches[0])

        // Simulate process death by constructing a fresh ViewModel sharing the same KeyValueVault
        // and changing active branch to Central Godown.
        sessionVault.updateActiveBranch(branchGodownId)
        val vm2 = createVm()
        awaitUntil { vm2.uiState.value.createDraft != null }
        val restored = vm2.uiState.value.createDraft!!
        assertTrue(restored.isLockedForRetry)
        assertTrue(restored.restoredFromDisk)
        assertEquals(firstKey, restored.idempotencyKey)
        assertEquals("1234.50", restored.principalAmountText)
        assertEquals(branchShopId, restored.headerBranchId)

        // Attempt 2: 403 on a locked retry must keep retry lock
        vm2.submitCreateAdvance()
        awaitUntil { !vm2.uiState.value.isSubmittingAction && vm2.uiState.value.createDraft?.lastError?.code == "forbidden" }
        assertTrue(vm2.uiState.value.createDraft?.isLockedForRetry == true)
        assertEquals(firstKey, seenKeys[1])
        assertEquals(branchShopId, seenBranches[1])

        // Attempt 3: idempotency_in_progress must keep retry lock
        vm2.submitCreateAdvance()
        awaitUntil { !vm2.uiState.value.isSubmittingAction && vm2.uiState.value.createDraft?.lastError?.code == "idempotency_in_progress" }
        assertTrue(vm2.uiState.value.createDraft?.isLockedForRetry == true)
        assertEquals(firstKey, seenKeys[2])
        assertEquals(branchShopId, seenBranches[2])

        // Attempt 4: succeeds with same key & pinned branch, clears persisted draft
        vm2.submitCreateAdvance()
        awaitUntil { !vm2.uiState.value.isSubmittingAction && vm2.uiState.value.createDraft == null }
        assertEquals(firstKey, seenKeys[3])
        assertEquals(branchShopId, seenBranches[3])

        val vm3 = createVm()
        awaitUntil { vm3.uiState.value.advances.isNotEmpty() }
        assertNull(vm3.uiState.value.createDraft)
    }

    @Test
    fun viewModel_clearsRowsOnFilterFailure_surfacesAccountAndExpenseErrors_andGuardsDetailSeq() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val failFilteredList = AtomicInteger(0)
        val slowDetailGate = java.util.concurrent.CountDownLatch(1)
        val detailRequestCount = AtomicInteger(0)

        server.dispatcher = defaultDispatcher(
            overrideHandler = { req ->
                val path = req.requestUrl?.encodedPath.orEmpty()
                when {
                    req.method == "GET" && path == "/api/employee-advances" && req.requestUrl?.queryParameter("employeeUserId") == empAId -> {
                        failFilteredList.incrementAndGet()
                        MockResponse().setResponseCode(500).setBody("""{"code":"server_error","detail":"Filter failed"}""")
                    }
                    req.method == "GET" && path == "/api/cash/accounts" ->
                        MockResponse().setResponseCode(500).setBody("""{"code":"accounts_failed","detail":"Accounts unavailable"}""")
                    req.method == "GET" && path == "/api/expenses" ->
                        MockResponse().setResponseCode(500).setBody("""{"code":"expenses_failed","detail":"Expenses unavailable"}""")
                    req.method == "GET" && path == "/api/employee-advances/$advDisbursedId" -> {
                        detailRequestCount.incrementAndGet()
                        slowDetailGate.await()
                        null // fall through to old rowVersion=3 payload
                    }
                    req.method == "POST" && path == "/api/employee-advances/$advDisbursedId/repayments" ->
                        MockResponse().setResponseCode(200).setBody(
                            detailJson(advanceJson(advDisbursedId, status = EmployeeAdvanceStatuses.DISBURSED, disbursed = "10000.00", repaid = "3000.00", deducted = "1000.00", outstanding = "6000.00", disbursementDate = "2026-12-21", rowVersion = 9)),
                        )
                    else -> null
                }
            },
        )

        val vm = createVm()
        try {
            awaitUntil { vm.uiState.value.advances.size == 2 && vm.uiState.value.accountsError != null }
            assertEquals("accounts_failed", vm.uiState.value.accountsError?.code)

            // Start a slow detail GET while we open repayment
            val disbursed = vm.uiState.value.advances.first { it.id == advDisbursedId }
            vm.openAdvanceDetail(advDisbursedId)
            awaitUntil { detailRequestCount.get() == 1 }

            vm.openRepaymentDialog(disbursed)
            awaitUntil { vm.uiState.value.expensesError != null }
            assertEquals("expenses_failed", vm.uiState.value.expensesError?.code)

            // Mutation finishes BEFORE slow detail GET returns -> installs rowVersion=9 and advances detailSeq
            vm.updateRepaymentDraft { it.copy(amountText = "1000.00") }
            vm.submitRepayment()
            awaitUntil { !vm.uiState.value.isSubmittingAction && vm.uiState.value.repaymentDraft == null }
            assertEquals(9, vm.uiState.value.selectedDetail?.advance?.rowVersion)

            // Release stale detail GET (rowVersion=3); it must NOT overwrite rowVersion=9!
            slowDetailGate.countDown()
            kotlinx.coroutines.delay(50)
            assertEquals(9, vm.uiState.value.selectedDetail?.advance?.rowVersion)
            assertFalse(vm.uiState.value.isLoadingDetail)

            // Changing employee filter clears prior rows immediately even when filtered request fails
            vm.setEmployeeFilter(empAId)
            try {
                awaitUntil { failFilteredList.get() >= 1 && !vm.uiState.value.isLoadingList && vm.uiState.value.listError != null }
            } catch (e: kotlinx.coroutines.TimeoutCancellationException) {
                throw AssertionError(
                    "Timed out waiting for filtered failure: failFilteredList=${failFilteredList.get()} " +
                        "isLoadingList=${vm.uiState.value.isLoadingList} listError=${vm.uiState.value.listError} " +
                        "advances=${vm.uiState.value.advances.size} empFilter=${vm.uiState.value.employeeFilterId}",
                    e,
                )
            }
            assertTrue(vm.uiState.value.advances.isEmpty())
            assertEquals(0, vm.uiState.value.totalCount)

            // Clearing filters restores all rows
            vm.clearFilters()
            awaitUntil { !vm.uiState.value.isLoadingList && vm.uiState.value.advances.size == 2 }
            assertFalse(vm.uiState.value.hasActiveFilters)
        } finally {
            slowDetailGate.countDown()
        }
    }

    @Test
    fun screen_byEmployeeTab_showsActiveFiltersAndClearAction() {
        var cleared = false
        composeRule.setContent {
            MuhaasibTheme {
                EmployeeAdvancesScreen(
                    state = EmployeeAdvancesUiState(
                        isOwner = true,
                        selectedTab = EmployeeAdvancesTab.BY_EMPLOYEE,
                        employeeFilterId = empBId,
                        statusFilter = EmployeeAdvanceStatuses.DISBURSED,
                        workers = listOf(WasooliWorkerOptionDto(empBId, "Bilal Ahmed", true)),
                        advances = emptyList(),
                        totalCount = 0,
                    ),
                    onSelectTab = {}, onRefreshAll = {}, onSetBranchScoped = {},
                    onSetEmployeeFilter = {}, onFilterByEmployeeAndShowAdvances = {},
                    onSetTypeFilter = {}, onSetStatusFilter = {}, onClearFilters = { cleared = true },
                    onLoadMore = {}, onRetryWorkers = {}, onOpenAdvanceDetail = {}, onCloseAdvanceDetail = {},
                    onReloadDetail = {}, onOpenCreateDialog = {}, onUpdateCreateDraft = {},
                    onDismissCreateDialog = {}, onDiscardCreateRetry = {}, onSubmitCreateAdvance = {},
                    onOpenDisburseDialog = {}, onUpdateDisburseDraft = {}, onDismissDisburseDialog = {},
                    onDiscardDisburseRetry = {}, onSubmitDisburseAdvance = {}, onOpenRepaymentDialog = {},
                    onUpdateRepaymentDraft = {}, onDismissRepaymentDialog = {}, onDiscardRepaymentRetry = {},
                    onSubmitRepayment = {}, onOpenReverseEntryDialog = { _, _ -> }, onUpdateReverseDraft = {},
                    onDismissReverseDialog = {}, onDiscardReverseRetry = {}, onSubmitReverseEntry = {},
                    onOpenCancelDialog = {}, onUpdateCancelDraft = {}, onDismissCancelDialog = {},
                    onDiscardCancelRetry = {}, onSubmitCancelAdvance = {}, onDismissListError = {},
                    onDismissWorkersError = {}, onDismissDetailError = {}, onDismissActionError = {},
                )
            }
        }
        composeRule.onNodeWithText("Active filters").assertIsDisplayed()
        composeRule.onNodeWithText("Bilal Ahmed").assertIsDisplayed()
        composeRule.onNodeWithText("Clear filters").performClick()
        assertTrue(cleared)
    }
}
