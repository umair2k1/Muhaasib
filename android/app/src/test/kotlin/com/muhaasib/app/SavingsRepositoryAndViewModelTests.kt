package com.muhaasib.app

import android.content.Context
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.lifecycle.viewModelScope
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.CustomerSavingsAccountDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.RecordSavingsBonusBody
import com.muhaasib.app.api.generated.models.RecordSavingsDepositBody
import com.muhaasib.app.api.generated.models.RecordSavingsGiftBody
import com.muhaasib.app.api.generated.models.RecordSavingsWithdrawalBody
import com.muhaasib.app.api.generated.models.SavingsSchemePolicyDto
import com.muhaasib.app.api.generated.models.SettleSavingsAgainstUdhaarBody
import com.muhaasib.app.api.generated.models.TransferCustomerSavingsBody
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
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.repository.ApprovalDecisions
import com.muhaasib.app.data.repository.ApprovalOperationTypes
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CashRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.SavingsAccountStatuses
import com.muhaasib.app.data.repository.SavingsGiftTypes
import com.muhaasib.app.data.repository.SavingsPaymentModes
import com.muhaasib.app.data.repository.SavingsRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.ui.navigation.AppRoutes
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.navigation.ModuleCatalog
import com.muhaasib.app.ui.navigation.ModuleId
import com.muhaasib.app.ui.savings.SavingsEvent
import com.muhaasib.app.ui.savings.SavingsScreen
import com.muhaasib.app.ui.savings.SavingsUiState
import com.muhaasib.app.ui.savings.SavingsViewModel
import com.muhaasib.app.ui.theme.MuhaasibTheme
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.async
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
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
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.atomic.AtomicInteger

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34])
class SavingsRepositoryAndViewModelTests {

    @get:Rule
    val composeRule = createComposeRule()

    private val testDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var db: MuhaasibDatabase
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var authRepo: AuthRepository
    private lateinit var customerRepo: CustomerRepository
    private lateinit var cashRepo: CashRepository
    private lateinit var savingsRepo: SavingsRepository
    private val activeVms = mutableListOf<SavingsViewModel>()

    private val branchId = "11111111-1111-1111-1111-111111111111"
    private val custAId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"
    private val custBId = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"
    private val accountAId = "22222222-2222-2222-2222-222222222222"
    private val accountBId = "33333333-3333-3333-3333-333333333333"
    private val approvalId = "44444444-4444-4444-4444-444444444444"
    private val productId = "55555555-5555-5555-5555-555555555555"

    @Before
    fun setUp() {
        Dispatchers.setMain(testDispatcher)
        server = MockWebServer()
        server.start()
        val vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val bus = SessionEventBus()
        val cacheCoord = SessionCacheCoordinator()
        val clock = FakeClockProvider()
        apiProvider = MuhaasibApiProvider(
            sessionVault = sessionVault,
            headersInterceptor = MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            tokenAuthenticator = TokenAuthenticator(sessionVault, deviceProvider, bus),
        )
        val context = ApplicationProvider.getApplicationContext<Context>()
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        authRepo = AuthRepository(
            apiProvider, sessionVault, deviceProvider,
            db.branchDao(), db.syncMetadataDao(), db, clock, cacheCoord, testDispatcher,
        )
        customerRepo = CustomerRepository(
            apiProvider, db.customerDao(), db.syncMetadataDao(), clock, cacheCoord, testDispatcher,
        )
        cashRepo = CashRepository(apiProvider, testDispatcher)
        savingsRepo = SavingsRepository(apiProvider, testDispatcher)

        runBlocking {
            db.branchDao().replaceAllWithSync(
                listOf(
                    BranchEntity(
                        id = branchId,
                        code = "SH01",
                        name = "Main Shop",
                        address = "Market",
                        phone = "9876543210",
                        locationType = "Shop",
                        maintainsCashBalance = true,
                        holdsInventory = true,
                        isActive = true,
                        lastSyncedAtEpochMs = 1L,
                    ),
                ),
                1L,
                db.syncMetadataDao(),
            )
            db.customerDao().replaceAllWithSync(
                listOf(
                    CustomerCacheEntity(custAId, "Amina", "9000000001", BigDecimal("2000.00"), BigDecimal("500.00"), 1L),
                    CustomerCacheEntity(custBId, "Bilal", "9000000002", BigDecimal("1000.00"), BigDecimal.ZERO, 1L),
                ),
                1L,
                db.syncMetadataDao(),
            )
        }
    }

    @After
    fun tearDown() {
        activeVms.forEach { it.viewModelScope.cancel() }
        activeVms.clear()
        db.close()
        server.shutdown()
        Dispatchers.resetMain()
    }

    private fun seedSession(isOwner: Boolean = true, permissions: List<String> = listOf(BackendPermissions.POS_CHECKOUT)) {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-123",
                refreshToken = "ref-123",
                expiresAt = "2099-01-01T00:00:00Z",
                userId = "user-1",
                displayName = if (isOwner) "Owner" else "Worker",
                tenantId = "tenant-1",
                allBranches = isOwner,
                branchIds = listOf(branchId),
                permissions = permissions,
                isOwner = isOwner,
                deviceId = "dev-1",
                activeBranchId = branchId,
                serverBaseUrl = server.url("/").toString(),
            ),
        )
    }

    private fun createViewModel(): SavingsViewModel =
        SavingsViewModel(savingsRepo, customerRepo, cashRepo, authRepo).also { activeVms.add(it) }

    private fun accountJson(id: String = accountAId, customerId: String = custAId, name: String = "Amina", balance: String = "1000.00", udhaar: String = "500.00", status: String = "Active") =
        """{"id":"$id","customerId":"$customerId","customerName":"$name","customerPhone":"9000000001","status":"$status","balance":$balance,"udhaarBalance":$udhaar,"rowVersion":1}"""

    private fun summaryJson(customerId: String = custAId, name: String = "Amina", balance: String = "1000.00", udhaar: String = "500.00", status: String = "Active", pct: String = "5.00", stack: Boolean = false) =
        """{"accountId":"$accountAId","customerId":"$customerId","customerName":"$name","status":"$status","reconciliation":{"deposits":$balance,"bonuses":0,"transfersIn":0,"redemptionReversals":0,"redemptions":0,"withdrawals":0,"transfersOut":0,"udhaarSettlements":0,"balance":$balance,"isReconciled":true},"udhaarBalance":$udhaar,"giftCount":1,"totalGiftValue":150.00,"policy":{"benefitDiscountPercent":$pct,"allowDiscountStacking":$stack}}"""

    private fun policyJson(pct: String = "5.00", stack: Boolean = false) =
        """{"benefitDiscountPercent":$pct,"allowDiscountStacking":$stack}"""

    @Test
    fun moduleCatalog_savingsRouteIsWiredForPosCheckoutAndOwner() {
        val savingsItem = ModuleCatalog.all.first { it.id == ModuleId.SAVINGS }
        assertEquals(AppRoutes.SAVINGS, savingsItem.route)
        assertNull(savingsItem.waveBadgeRes)

        seedSession(isOwner = false, permissions = listOf(BackendPermissions.POS_CHECKOUT))
        val workerIds = ModuleCatalog.visibleModules(authRepo.session.value).map { it.id }
        assertTrue(ModuleId.SAVINGS in workerIds)
    }

    @Test
    fun repository_callsAllFifteenGeneratedSavingsEndpointsWithExpectedContracts() = runTest {
        seedSession(isOwner = true)
        val recorded = CopyOnWriteArrayList<RecordedRequest>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                recorded.add(request)
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    path == "/api/savings/accounts" && request.method == "GET" ->
                        MockResponse().setResponseCode(200).setBody("[${accountJson()}]")
                    path == "/api/savings/customers/$custAId" && request.method == "GET" ->
                        MockResponse().setResponseCode(200).setBody(summaryJson())
                    path == "/api/savings/customers/$custAId/ledger" && request.method == "GET" ->
                        MockResponse().setResponseCode(200).setBody("""[{"id":"l1","savingsAccountId":"$accountAId","customerId":"$custAId","entryType":"Deposit","debit":0,"credit":1000.00,"runningBalance":1000.00,"entryDate":"2026-12-25","paymentMode":"Cash"}]""")
                    path == "/api/savings/enroll" && request.method == "POST" ->
                        MockResponse().setResponseCode(200).setBody(accountJson())
                    path == "/api/savings/customers/$custAId/close" && request.method == "POST" ->
                        MockResponse().setResponseCode(200).setBody(accountJson(status = "Closed", balance = "0.00"))
                    path == "/api/savings/deposits" && request.method == "POST" ->
                        MockResponse().setResponseCode(201).setBody("""{"account":${accountJson(balance = "1500.00")},"entries":[]}""")
                    path == "/api/savings/bonuses" && request.method == "POST" ->
                        MockResponse().setResponseCode(201).setBody("""{"account":${accountJson(balance = "1600.00")},"entries":[]}""")
                    path == "/api/savings/withdrawals" && request.method == "POST" ->
                        MockResponse().setResponseCode(201).setBody("""{"account":${accountJson(balance = "1400.00")},"entries":[]}""")
                    path == "/api/savings/transfers" && request.method == "POST" ->
                        MockResponse().setResponseCode(201).setBody("""{"transferGroupId":"tg1","fromAccount":${accountJson(balance = "1200.00")},"toAccount":${accountJson(id = accountBId, customerId = custBId, name = "Bilal", balance = "200.00")},"entries":[]}""")
                    path == "/api/savings/settle-udhaar" && request.method == "POST" ->
                        MockResponse().setResponseCode(201).setBody("""{"account":${accountJson(balance = "1000.00", udhaar = "300.00")},"entry":{"id":"e1","entryType":"UdhaarSettlement","debit":200.00,"credit":0,"runningBalance":1000.00,"entryDate":"2026-12-25"},"udhaarBalanceBefore":500.00,"udhaarBalanceAfter":300.00}""")
                    path == "/api/savings/gifts" && request.method == "GET" ->
                        MockResponse().setResponseCode(200).setBody("""[{"id":"g1","customerId":"$custAId","customerName":"Amina","giftType":"SpecialOccasion","itemDescription":"Sweet Box","quantity":1,"estimatedValue":150.00,"stockDeducted":false,"givenDate":"2026-12-25"}]""")
                    path == "/api/savings/gifts" && request.method == "POST" ->
                        MockResponse().setResponseCode(201).setBody("""{"id":"g2","customerId":"$custAId","customerName":"Amina","giftType":"SpecialOccasion","itemDescription":"Mug","quantity":1,"estimatedValue":120.00,"stockDeducted":false,"givenDate":"2026-12-25"}""")
                    path == "/api/savings/settings" && request.method == "GET" ->
                        MockResponse().setResponseCode(200).setBody(policyJson())
                    path == "/api/savings/settings" && request.method == "PUT" ->
                        MockResponse().setResponseCode(200).setBody(policyJson("7.50", true))
                    path == "/api/savings/products/$productId/special-price" && request.method == "PUT" ->
                        MockResponse().setResponseCode(200).setBody("""{"productId":"$productId","savingsSpecialPrice":95.00}""")
                    else -> MockResponse().setResponseCode(404).setBody("""{"code":"not_found","message":"Unexpected $path"}""")
                }
            }
        }

        assertTrue(savingsRepo.getAccounts(SavingsAccountStatuses.ACTIVE, "Amina") is AppResult.Success)
        assertTrue(savingsRepo.getCustomerSummary(custAId) is AppResult.Success)
        assertTrue(savingsRepo.getCustomerLedger(custAId, "2026-12-01", "2026-12-31") is AppResult.Success)
        assertTrue(savingsRepo.enroll(custAId, idempotencyKey = "k-enroll") is AppResult.Success)
        assertTrue(savingsRepo.closeAccount(custAId, "done", idempotencyKey = "k-close") is AppResult.Success)
        assertTrue(savingsRepo.recordDeposit(RecordSavingsDepositBody(custAId, BigDecimal("500.00"), SavingsPaymentModes.CASH, branchId = branchId), idempotencyKey = "k-dep") is AppResult.Success)
        assertTrue(savingsRepo.recordBonus(RecordSavingsBonusBody(custAId, BigDecimal("100.00"), branchId = branchId), idempotencyKey = "k-bon") is AppResult.Success)
        assertTrue(savingsRepo.recordWithdrawal(RecordSavingsWithdrawalBody(custAId, BigDecimal("200.00"), SavingsPaymentModes.UPI, branchId = branchId), idempotencyKey = "k-wit") is AppResult.Success)
        assertTrue(savingsRepo.transfer(TransferCustomerSavingsBody(custAId, custBId, BigDecimal("200.00"), branchId = branchId), idempotencyKey = "k-tr") is AppResult.Success)
        assertTrue(savingsRepo.settleUdhaar(SettleSavingsAgainstUdhaarBody(custAId, BigDecimal("200.00"), branchId = branchId), idempotencyKey = "k-settle") is AppResult.Success)
        assertTrue(savingsRepo.getGifts(custAId) is AppResult.Success)
        assertTrue(savingsRepo.recordGift(RecordSavingsGiftBody(custAId, SavingsGiftTypes.SPECIAL_OCCASION, "Mug", BigDecimal("1"), BigDecimal("120.00"), branchId = branchId), idempotencyKey = "k-gift") is AppResult.Success)
        assertTrue(savingsRepo.getSettings() is AppResult.Success)
        val updatedPolicy = savingsRepo.updateSettings(BigDecimal("7.50"), true, idempotencyKey = "k-pol")
        assertTrue(updatedPolicy is AppResult.Success)
        assertEquals(BigDecimal("7.50"), (updatedPolicy as AppResult.Success).value.benefitDiscountPercent)
        assertTrue(savingsRepo.setProductSpecialPrice(productId, null, BigDecimal("95.00"), idempotencyKey = "k-sp") is AppResult.Success)

        assertEquals(15, recorded.size)
        val depositReq = recorded.first { it.requestUrl?.encodedPath == "/api/savings/deposits" }
        assertEquals("k-dep", depositReq.getHeader("Idempotency-Key"))
        assertEquals(branchId, depositReq.getHeader("X-Branch-Id"))
        val ledgerReq = recorded.first { it.requestUrl?.encodedPath == "/api/savings/customers/$custAId/ledger" }
        assertEquals("2026-12-01", ledgerReq.requestUrl?.queryParameter("fromDate"))
        assertEquals("2026-12-31", ledgerReq.requestUrl?.queryParameter("toDate"))
    }

    @Test
    fun viewModel_depositPreservesIdempotencyKeyAcrossIndeterminateFailure() = runBlocking {
        seedSession(isOwner = true)
        val depositKeys = CopyOnWriteArrayList<String?>()
        val depositAttempt = AtomicInteger(0)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    path == "/api/savings/accounts" -> MockResponse().setResponseCode(200).setBody("[${accountJson()}]")
                    path == "/api/savings/settings" -> MockResponse().setResponseCode(200).setBody(policyJson())
                    path == "/api/savings/gifts" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/cash/accounts" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/approvals" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    path == "/api/savings/customers/$custAId" -> MockResponse().setResponseCode(200).setBody(summaryJson())
                    path == "/api/savings/customers/$custAId/ledger" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/savings/deposits" -> {
                        depositKeys.add(request.getHeader("Idempotency-Key"))
                        if (depositAttempt.incrementAndGet() == 1) {
                            MockResponse().setResponseCode(503).setBody("""{"code":"unavailable","message":"Temporary outage"}""")
                        } else {
                            MockResponse().setResponseCode(201).setBody("""{"account":${accountJson(balance = "1250.00")},"entries":[]}""")
                        }
                    }
                    else -> MockResponse().setResponseCode(200).setBody("[]")
                }
            }
        }

        val vm = createViewModel()
        vm.openCustomerById(custAId, "Amina")
        val summary = withTimeout(5_000) {
            vm.uiState.first { it.selectedSummary != null && !it.isLoadingDetail }
        }.selectedSummary
        assertNotNull(summary)

        vm.openDepositDialog(summary!!)
        vm.updateDepositDraft { it.copy(amountText = "250.00", paymentMode = SavingsPaymentModes.CASH) }
        vm.submitDeposit()
        val afterFail = withTimeout(5_000) {
            vm.uiState.first { !it.isSubmittingAction && it.depositDraft?.isLockedForRetry == true }
        }
        assertTrue(afterFail.depositDraft?.isLockedForRetry == true)

        // Retry must reuse the exact same idempotency key.
        vm.submitDeposit()
        withTimeout(5_000) {
            vm.uiState.first { !it.isSubmittingAction && it.depositDraft == null }
        }
        assertNull(vm.uiState.value.depositDraft)
        assertEquals(2, depositKeys.size)
        assertNotNull(depositKeys[0])
        assertEquals(depositKeys[0], depositKeys[1])
    }

    @Test
    fun viewModel_workerRequestsTransferApprovalWithToCustomerMetadataAndExecutesApprovedRequest() = runBlocking {
        seedSession(isOwner = false, permissions = listOf(BackendPermissions.POS_CHECKOUT))
        val approvalBodies = CopyOnWriteArrayList<String>()
        val transferBodies = CopyOnWriteArrayList<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    path == "/api/savings/accounts" -> MockResponse().setResponseCode(200).setBody("[${accountJson()}]")
                    path == "/api/savings/settings" -> MockResponse().setResponseCode(200).setBody(policyJson())
                    path == "/api/savings/gifts" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/cash/accounts" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/savings/customers/$custAId" -> MockResponse().setResponseCode(200).setBody(summaryJson())
                    path == "/api/savings/customers/$custAId/ledger" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/approvals" && request.method == "GET" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    path == "/api/approvals" && request.method == "POST" -> {
                        approvalBodies.add(request.body.readUtf8())
                        MockResponse().setResponseCode(201).setBody("""{"id":"$approvalId","operationType":"SavingsTransfer","entityType":"CustomerSavingsAccount","entityId":"$accountAId","requestedValue":300.00,"decision":"Pending"}""")
                    }
                    path == "/api/savings/transfers" && request.method == "POST" -> {
                        transferBodies.add(request.body.readUtf8())
                        MockResponse().setResponseCode(201).setBody("""{"transferGroupId":"tg1","fromAccount":${accountJson(balance = "700.00")},"toAccount":${accountJson(id = accountBId, customerId = custBId, name = "Bilal", balance = "300.00")},"entries":[]}""")
                    }
                    else -> MockResponse().setResponseCode(200).setBody("[]")
                }
            }
        }

        val vm = createViewModel()
        vm.openCustomerById(custAId, "Amina")
        val summary = withTimeout(5_000) {
            vm.uiState.first { it.selectedSummary != null && !it.isLoadingDetail }
        }.selectedSummary!!

        // Non-owner requests transfer approval with destination customer metadata.
        val approvalEvent = async(start = CoroutineStart.UNDISPATCHED) { vm.events.first() }
        vm.openTransferDialog(summary)
        vm.updateTransferDraft { it.copy(toCustomerId = custBId, toCustomerName = "Bilal", amountText = "300.00") }
        vm.submitTransfer(requestApprovalOnly = true)
        assertEquals(SavingsEvent.APPROVAL_REQUESTED, withTimeout(5_000) { approvalEvent.await() })
        withTimeout(5_000) {
            vm.uiState.first { !it.isSubmittingAction && it.transferDraft == null }
        }

        assertEquals(1, approvalBodies.size)
        assertTrue(approvalBodies[0].contains("SavingsTransfer"))
        assertTrue(approvalBodies[0].contains(custBId))

        // Executing an owner-approved request locks amount/destination and sends approvalRequestId.
        val transferEvent = async(start = CoroutineStart.UNDISPATCHED) { vm.events.first() }
        val approved = ApprovalRequestDto(
            id = approvalId,
            operationType = ApprovalOperationTypes.SAVINGS_TRANSFER,
            entityType = "CustomerSavingsAccount",
            entityId = accountAId,
            branchId = branchId,
            requestedValue = BigDecimal("300.00"),
            decision = ApprovalDecisions.APPROVED,
            metadataJson = """{"customerName":"Amina","toCustomerId":"$custBId","toCustomerName":"Bilal"}""",
        )
        vm.openExecuteApprovedRequest(approved)
        assertTrue(vm.uiState.value.transferDraft?.approvalLocked == true)
        vm.submitTransfer(requestApprovalOnly = false)
        assertEquals(SavingsEvent.TRANSFER_RECORDED, withTimeout(5_000) { transferEvent.await() })
        withTimeout(5_000) {
            vm.uiState.first { !it.isSubmittingAction && it.transferDraft == null }
        }

        assertEquals(1, transferBodies.size)
        assertTrue(transferBodies[0].contains(approvalId))
    }

    @Test
    fun viewModel_nonEnrolledDeepLinkShowsEnrollPromptAndEnforcesGiftValidation() = runBlocking {
        seedSession(isOwner = true)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    path == "/api/savings/accounts" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/savings/settings" -> MockResponse().setResponseCode(200).setBody(policyJson())
                    path == "/api/savings/gifts" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/cash/accounts" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/approvals" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    path == "/api/savings/customers/$custBId" -> MockResponse().setResponseCode(400).setBody("""{"code":"savings_account_not_found","message":"Not enrolled"}""")
                    path == "/api/products" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    else -> MockResponse().setResponseCode(200).setBody("[]")
                }
            }
        }

        val vm = createViewModel()
        vm.openCustomerById(custBId, "Bilal")
        withTimeout(5_000) {
            vm.uiState.first { it.selectedCustomerNotEnrolled && !it.isLoadingDetail }
        }
        assertTrue(vm.uiState.value.selectedCustomerNotEnrolled)
        assertNull(vm.uiState.value.detailError)

        // WithPurchase gift without Sale ID fails locally.
        vm.openGiftDialog(custBId, "Bilal")
        vm.updateGiftDraft {
            it.copy(
                giftType = SavingsGiftTypes.WITH_PURCHASE,
                itemDescription = "Free Kettle",
                quantityText = "1",
                estimatedValueText = "500.00",
                saleId = "",
            )
        }
        vm.submitGift()
        assertNotNull(vm.uiState.value.giftDraft?.lastError)
        assertTrue(vm.uiState.value.giftDraft?.lastError?.message.orEmpty().contains("Sale ID"))
    }

    @Test
    fun savingsScreen_displaysBenefitBannerSeparateBalancesAndCopyErrorDetails() {
        val state = SavingsUiState(
            isOwner = true,
            policy = SavingsSchemePolicyDto(
                benefitDiscountPercent = BigDecimal("5.00"),
                allowDiscountStacking = false,
            ),
            accounts = listOf(
                CustomerSavingsAccountDto(
                    id = accountAId,
                    customerId = custAId,
                    customerName = "Amina",
                    customerPhone = "9000000001",
                    status = SavingsAccountStatuses.ACTIVE,
                    balance = BigDecimal("1200.00"),
                    udhaarBalance = BigDecimal("500.00"),
                ),
            ),
            actionError = ApiError(code = "savings_owner_approval_required", message = "Approval needed", httpStatus = 400),
        )
        composeRule.setContent {
            MuhaasibTheme {
                SavingsScreen(
                    state = state,
                    onSelectTab = {},
                    onRefreshAll = {},
                    onSyncCustomers = {},
                    onStatusFilterChanged = {},
                    onSearchQueryChanged = {},
                    onApplySearch = {},
                    onOpenCustomerDetail = { _, _ -> },
                    onCloseCustomerDetail = {},
                    onUpdateLedgerDateFilter = { _, _ -> },
                    onApplyLedgerDateFilter = {},
                    onOpenEnrollDialog = {},
                    onUpdateEnrollCustomer = {},
                    onDismissEnrollDialog = {},
                    onSubmitEnroll = { _, _ -> },
                    onOpenCloseDialog = {},
                    onUpdateCloseReason = {},
                    onDismissCloseDialog = {},
                    onSubmitCloseAccount = {},
                    onOpenDepositDialog = {},
                    onUpdateDepositDraft = {},
                    onDismissDepositDialog = {},
                    onDiscardDepositRetry = {},
                    onSubmitDeposit = {},
                    onOpenBonusDialog = {},
                    onUpdateBonusDraft = {},
                    onDismissBonusDialog = {},
                    onDiscardBonusRetry = {},
                    onSubmitBonus = {},
                    onOpenWithdrawalDialog = {},
                    onUpdateWithdrawalDraft = {},
                    onDismissWithdrawalDialog = {},
                    onDiscardWithdrawalRetry = {},
                    onSubmitWithdrawal = {},
                    onOpenTransferDialog = {},
                    onUpdateTransferDraft = {},
                    onDismissTransferDialog = {},
                    onDiscardTransferRetry = {},
                    onSubmitTransfer = {},
                    onOpenUdhaarSettlementDialog = {},
                    onUpdateUdhaarSettlementDraft = {},
                    onDismissUdhaarSettlementDialog = {},
                    onDiscardUdhaarSettlementRetry = {},
                    onSubmitUdhaarSettlement = {},
                    onOpenGiftDialog = { _, _ -> },
                    onUpdateGiftDraft = {},
                    onDismissGiftDialog = {},
                    onDiscardGiftRetry = {},
                    onSubmitGift = {},
                    onSetGiftsCustomerFilter = {},
                    onSetApprovalDecisionFilter = {},
                    onSetApprovalOperationFilter = {},
                    onExecuteApprovedRequest = {},
                    onOpenPolicyDialog = {},
                    onUpdatePolicyDraft = {},
                    onDismissPolicyDialog = {},
                    onSubmitPolicy = {},
                    onLoadProducts = {},
                    onLoadVariantsForProduct = {},
                    onOpenSpecialPriceDialog = { _, _ -> },
                    onUpdateSpecialPriceText = {},
                    onDismissSpecialPriceDialog = {},
                    onSubmitSpecialPrice = {},
                    onDismissAccountsError = {},
                    onDismissDetailError = {},
                    onDismissGiftsError = {},
                    onDismissApprovalsError = {},
                    onDismissPolicyError = {},
                    onDismissProductsError = {},
                    onDismissActionError = {},
                )
            }
        }
        composeRule.onNodeWithText("5% Benefit Discount • Non-stackable").assertIsDisplayed()
        composeRule.onNodeWithText("Amina").assertIsDisplayed()
        composeRule.onNodeWithText("Savings Balance (Liability)").assertIsDisplayed()
        composeRule.onNodeWithText("Udhaar Balance (Separate)").assertIsDisplayed()
        composeRule.onNodeWithText("Copy details").assertIsDisplayed()
    }

    @Test
    fun viewModel_dismissPreservesUnresolvedDepositAttemptAndReopenRestoresKey() = runBlocking {
        seedSession(isOwner = true)
        val depositKeys = CopyOnWriteArrayList<String?>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    path == "/api/savings/accounts" -> MockResponse().setResponseCode(200).setBody("[${accountJson()}]")
                    path == "/api/savings/settings" -> MockResponse().setResponseCode(200).setBody(policyJson())
                    path == "/api/savings/gifts" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/cash/accounts" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/approvals" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                    path == "/api/savings/customers/$custAId" -> MockResponse().setResponseCode(200).setBody(summaryJson())
                    path == "/api/savings/customers/$custAId/ledger" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/savings/deposits" -> {
                        depositKeys.add(request.getHeader("Idempotency-Key"))
                        if (depositKeys.size == 1) {
                            MockResponse().setResponseCode(503).setBody("""{"code":"unavailable","message":"Lost response"}""")
                        } else {
                            MockResponse().setResponseCode(201).setBody("""{"account":${accountJson(balance = "1250.00")},"entries":[]}""")
                        }
                    }
                    else -> MockResponse().setResponseCode(200).setBody("[]")
                }
            }
        }

        val vm = createViewModel()
        vm.openCustomerById(custAId, "Amina")
        val summary = withTimeout(5_000) {
            vm.uiState.first { it.selectedSummary != null && !it.isLoadingDetail }
        }.selectedSummary!!

        vm.openDepositDialog(summary)
        vm.updateDepositDraft { it.copy(amountText = "250.00", paymentMode = SavingsPaymentModes.CASH) }
        val originalKey = vm.uiState.value.depositDraft!!.idempotencyKey
        vm.submitDeposit()
        withTimeout(5_000) {
            vm.uiState.first { !it.isSubmittingAction && it.depositDraft?.isLockedForRetry == true }
        }

        // Ordinary Cancel hides the dialog but keeps the pending attempt.
        vm.dismissDepositDialog()
        assertNull(vm.uiState.value.depositDraft)
        assertNotNull(vm.uiState.value.pendingDepositDraft)

        // Reopening restores the exact locked payload and key.
        vm.openDepositDialog(summary)
        assertEquals(originalKey, vm.uiState.value.depositDraft?.idempotencyKey)
        assertEquals("250.00", vm.uiState.value.depositDraft?.amountText)
        assertTrue(vm.uiState.value.depositDraft?.isLockedForRetry == true)

        vm.submitDeposit()
        withTimeout(5_000) {
            vm.uiState.first { !it.isSubmittingAction && it.depositDraft == null && it.pendingDepositDraft == null }
        }
        assertEquals(listOf(originalKey, originalKey), depositKeys)
    }

    @Test
    fun paymentAccountCompatibility_filtersByModeAndBranch() {
        val shopCashA = FinancialAccountDto(id = "a1", accountType = "ShopCash", branchId = branchId, isActive = true)
        val shopCashB = FinancialAccountDto(id = "a2", accountType = "ShopCash", branchId = "other-branch", isActive = true)
        val bank = FinancialAccountDto(id = "b1", accountType = "Bank", branchId = null, isActive = true)
        val upi = FinancialAccountDto(id = "u1", accountType = "Upi", branchId = branchId, isActive = true)

        assertTrue(SavingsViewModel.isPaymentAccountCompatible(shopCashA, SavingsPaymentModes.CASH, branchId))
        assertFalse(SavingsViewModel.isPaymentAccountCompatible(shopCashB, SavingsPaymentModes.CASH, branchId))
        assertFalse(SavingsViewModel.isPaymentAccountCompatible(bank, SavingsPaymentModes.CASH, branchId))
        assertTrue(SavingsViewModel.isPaymentAccountCompatible(upi, SavingsPaymentModes.UPI, branchId))
        assertTrue(SavingsViewModel.isPaymentAccountCompatible(bank, SavingsPaymentModes.UPI, branchId))
        assertTrue(SavingsViewModel.isPaymentAccountCompatible(bank, SavingsPaymentModes.BANK_TRANSFER, branchId))
        assertFalse(SavingsViewModel.isPaymentAccountCompatible(upi, SavingsPaymentModes.BANK_TRANSFER, branchId))
    }

    @Test
    fun viewModel_openExecuteApprovedRequestResolvesAccountOutsideFilteredAccounts() = runBlocking {
        seedSession(isOwner = false, permissions = listOf(BackendPermissions.POS_CHECKOUT))
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                val search = request.requestUrl?.queryParameter("search")
                return when {
                    path == "/api/savings/accounts" && !search.isNullOrBlank() ->
                        MockResponse().setResponseCode(200).setBody("[${accountJson()}]")
                    path == "/api/savings/accounts" ->
                        MockResponse().setResponseCode(200).setBody("[${accountJson()},${accountJson(id = accountBId, customerId = custBId, name = "Bilal", balance = "900.00", udhaar = "0.00")}]")
                    path == "/api/savings/settings" -> MockResponse().setResponseCode(200).setBody(policyJson())
                    path == "/api/savings/gifts" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/cash/accounts" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/approvals" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                    else -> MockResponse().setResponseCode(200).setBody("[]")
                }
            }
        }

        val vm = createViewModel()
        vm.setSearchQuery("Amina")
        vm.applySearch()
        withTimeout(5_000) {
            vm.uiState.first { !it.isLoadingAccounts && it.accounts.size == 1 && it.accounts.first().customerId == custAId }
        }

        val approvedForBilal = ApprovalRequestDto(
            id = approvalId,
            operationType = ApprovalOperationTypes.SAVINGS_WITHDRAWAL,
            entityType = "CustomerSavingsAccount",
            entityId = accountBId,
            branchId = branchId,
            requestedValue = BigDecimal("150.00"),
            decision = ApprovalDecisions.APPROVED,
            metadataJson = """{"customerName":"Bilal","paymentMode":"UPI"}""",
        )
        vm.openExecuteApprovedRequest(approvedForBilal)
        val draft = withTimeout(5_000) {
            vm.uiState.first { it.withdrawalDraft != null }
        }.withdrawalDraft!!
        assertEquals(custBId, draft.customerId)
        assertEquals("UPI", draft.paymentMode)
        assertTrue(draft.approvalLocked)
    }

    @Test
    fun viewModel_approvalsQueryEachSavingsOperationTypeIndependently() = runBlocking {
        seedSession(isOwner = true)
        val seenOpTypes = CopyOnWriteArrayList<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    path == "/api/savings/accounts" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/savings/settings" -> MockResponse().setResponseCode(200).setBody(policyJson())
                    path == "/api/savings/gifts" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/cash/accounts" -> MockResponse().setResponseCode(200).setBody("[]")
                    path == "/api/approvals" -> {
                        val op = request.requestUrl?.queryParameter("operationType").orEmpty()
                        seenOpTypes.add(op)
                        val body = if (op == ApprovalOperationTypes.SAVINGS_WITHDRAWAL) {
                            """{"items":[{"id":"w1","operationType":"SavingsWithdrawal","entityType":"CustomerSavingsAccount","entityId":"$accountAId","requestedValue":100.00,"decision":"Pending"}],"totalCount":1,"page":1,"pageSize":30}"""
                        } else {
                            """{"items":[],"totalCount":0,"page":1,"pageSize":30}"""
                        }
                        MockResponse().setResponseCode(200).setBody(body)
                    }
                    else -> MockResponse().setResponseCode(200).setBody("[]")
                }
            }
        }

        val vm = createViewModel()
        val state = withTimeout(5_000) {
            vm.uiState.first { !it.isLoadingApprovals && it.approvals.isNotEmpty() }
        }
        assertEquals(1, state.approvals.size)
        assertTrue(ApprovalOperationTypes.SAVINGS_WITHDRAWAL in seenOpTypes)
        assertTrue(ApprovalOperationTypes.SAVINGS_TRANSFER in seenOpTypes)
        assertTrue(ApprovalOperationTypes.SAVINGS_UDHAAR_SETTLEMENT in seenOpTypes)
    }
}
