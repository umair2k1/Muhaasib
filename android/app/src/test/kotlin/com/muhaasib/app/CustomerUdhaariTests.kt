package com.muhaasib.app

import android.content.Context
import android.net.ConnectivityManager
import androidx.lifecycle.viewModelScope
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ApiProblemParser
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.offline.OfflineSyncEngine
import com.muhaasib.app.data.offline.OfflineSyncScheduler
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CashAccountTypes
import com.muhaasib.app.data.repository.CashRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.CustomerUdhaariTypes
import com.muhaasib.app.data.repository.PendingPaymentCoordinator
import com.muhaasib.app.data.repository.PosAndSalesRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.data.repository.parseDuplicatePhoneMatches
import com.muhaasib.app.api.generated.models.CustomerUdhaariDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.ui.approvals.parseManualUdhaariTerms
import com.muhaasib.app.ui.customers.CustomersViewModel
import com.muhaasib.app.ui.customers.UdhaariFormState
import com.muhaasib.app.ui.customers.filterAccountsForUdhaariMode
import com.muhaasib.app.ui.customers.parseManualAllocationLines
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.setMain
import kotlinx.coroutines.withTimeout
import kotlinx.coroutines.withTimeoutOrNull
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Shadows
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowNetworkCapabilities
import java.math.BigDecimal
import java.util.UUID

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34])
class CustomerUdhaariTests {
    private val testDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var context: Context
    private lateinit var db: MuhaasibDatabase
    private lateinit var vm: CustomersViewModel

    private val tenantId = UUID.randomUUID().toString()
    private val branchId = UUID.randomUUID().toString()
    private val otherBranchId = UUID.randomUUID().toString()
    private val userId = UUID.randomUUID().toString()
    private val cashAcctId = UUID.randomUUID().toString()
    private val custId = UUID.randomUUID().toString()

    @Before
    fun setUp() {
        Dispatchers.setMain(testDispatcher)
        context = ApplicationProvider.getApplicationContext()
        server = MockWebServer()
        server.start()
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()

        val keyValueVault = InMemoryKeyValueVault()
        val vault = SessionVault(keyValueVault).apply {
            setServerBaseUrl(server.url("/").toString().trimEnd('/'))
            saveSession(
                StoredSession(
                    accessToken = "tok-123",
                    refreshToken = "ref-123",
                    expiresAt = "2099-01-01T00:00:00Z",
                    userId = userId,
                    displayName = "Worker",
                    tenantId = tenantId,
                    allBranches = true,
                    branchIds = listOf(branchId),
                    permissions = listOf("pos:checkout", "customers:udhaari:manage"),
                    isOwner = false,
                    deviceId = "dev-test",
                    activeBranchId = branchId,
                    serverBaseUrl = server.url("/").toString().trimEnd('/'),
                ),
            )
        }

        val clock = FakeClockProvider()
        val deviceProvider = DeviceIdentityProvider(vault)
        val bus = SessionEventBus()
        val cacheCoordinator = SessionCacheCoordinator()
        val apiProvider = MuhaasibApiProvider(
            sessionVault = vault,
            headersInterceptor = MuhaasibHeadersInterceptor(vault, deviceProvider),
            tokenAuthenticator = TokenAuthenticator(vault, deviceProvider, bus),
        )
        val authRepo = AuthRepository(apiProvider, vault, deviceProvider, db.branchDao(), db.syncMetadataDao(), db, clock, cacheCoordinator)
        val customerRepo = CustomerRepository(apiProvider, db.customerDao(), db.syncMetadataDao(), clock, cacheCoordinator, testDispatcher)
        val salesRepo = PosAndSalesRepository(apiProvider, db.saleDao(), db.syncMetadataDao(), clock, cacheCoordinator, testDispatcher)
        val cashRepo = CashRepository(apiProvider, testDispatcher)
        val networkMonitor = NetworkMonitor(context)
        val cm = context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
        cm.activeNetwork?.let { net ->
            val caps = ShadowNetworkCapabilities.newInstance()
            Shadows.shadowOf(caps).addCapability(android.net.NetworkCapabilities.NET_CAPABILITY_INTERNET)
            networkMonitor.networkCallback.onCapabilitiesChanged(net, caps)
        }
        val paymentCoordinator = PendingPaymentCoordinator(vault, clock, keyValueVault)
        val outboxRepo = OutboxRepository(
            db = db,
            outboxDao = db.outboxDao(),
            provisionalInventoryDao = db.provisionalInventoryDao(),
            queueLimitCacheDao = db.queueLimitCacheDao(),
            customerDao = db.customerDao(),
            saleDao = db.saleDao(),
            branchDao = db.branchDao(),
            apiProvider = apiProvider,
            deviceIdentityProvider = deviceProvider,
            networkMonitor = networkMonitor,
            clock = clock,
        )
        val syncEngine = OfflineSyncEngine(
            db = db,
            outboxDao = db.outboxDao(),
            provisionalInventoryDao = db.provisionalInventoryDao(),
            customerDao = db.customerDao(),
            saleDao = db.saleDao(),
            outboxRepository = outboxRepo,
            apiProvider = apiProvider,
            networkMonitor = networkMonitor,
            clock = clock,
        )
        val syncScheduler = OfflineSyncScheduler(context, networkMonitor, syncEngine)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path?.substringBefore('?')) {
                "/api/customers" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                "/api/cash/accounts" -> MockResponse().setResponseCode(200).setBody(
                    """[{"id":"$cashAcctId","name":"Shop A Cash","accountType":"ShopCash","branchId":"$branchId","isActive":true}]""",
                )
                else -> MockResponse().setResponseCode(404).setBody("""{"code":"not_found","title":"Not found"}""")
            }
        }

        vm = CustomersViewModel(authRepo, customerRepo, salesRepo, paymentCoordinator, networkMonitor, outboxRepo, syncScheduler, cashRepo)
        vm.viewModelScope.launch { vm.uiState.collect {} }
    }

    @After
    fun tearDown() {
        try {
            val job = vm.viewModelScope.coroutineContext[Job]
            job?.cancel()
            runBlocking {
                withTimeoutOrNull(2_000) {
                    job?.join()
                }
            }
            if (::db.isInitialized) {
                db.close()
            }
            if (::server.isInitialized) {
                server.shutdown()
            }
        } finally {
            Dispatchers.resetMain()
        }
    }

    @Test
    fun parseDuplicatePhoneMatches_preservesCardLikeUuidBeforeRedaction() {
        val cardLikeUuid = "a2bc9def-abcd-4abc-8123-123456789012"
        val err = ApiProblemParser.parseHttpError(
            statusCode = 409,
            rawBody = """{"code":"duplicate_customer_phone","title":"Match","matches":[{"customerId":"$cardLikeUuid","name":"Asha","phone":"9876543210","address":"Bazaar","outstandingBalance":1500.50}]}""",
        )
        assertTrue(err.rawBody.orEmpty().contains("[REDACTED_CARD]"))
        val matches = parseDuplicatePhoneMatches(err)
        assertEquals(1, matches.size)
        assertEquals(cardLikeUuid, matches[0].customerId)
        assertEquals("Asha", matches[0].name)
        assertEquals(BigDecimal("1500.50"), matches[0].outstandingBalance)
    }

    @Test
    fun parseManualAllocationLines_rejectsInvalidNonBlankAmountInsteadOfDropping() {
        val (validLines, validErr) = parseManualAllocationLines(mapOf("S:s1" to "100", "U:u1" to "  "))
        assertFalse(validErr)
        assertEquals(1, validLines!!.size)
        assertEquals(BigDecimal("100.00"), validLines[0].amount)

        val (invalidLines, invalidErr) = parseManualAllocationLines(mapOf("S:s1" to "100", "U:u1" to "1,000"))
        assertTrue(invalidErr)
        assertEquals(null, invalidLines)
    }

    @Test
    fun submitUdhaari_retainsLockedAttemptAndIdempotencyKeyAcrossDismissAndReopen() {
        val observedKeys = mutableListOf<String?>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path?.substringBefore('?')) {
                "/api/customers/udhaari" -> {
                    observedKeys += request.getHeader("Idempotency-Key")
                    if (observedKeys.size == 1) {
                        MockResponse().setResponseCode(500).setBody("""{"code":"internal_error","title":"Temp error"}""")
                    } else {
                        MockResponse().setResponseCode(202).setBody(
                            """{"status":"PENDING_APPROVAL","approvalRequestId":"11111111-2222-3333-4444-555555555555","message":"Queued."}""",
                        )
                    }
                }
                "/api/cash/accounts" -> MockResponse().setResponseCode(200).setBody("[]")
                else -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
            }
        }

        vm.openAddUdhaariDialog(customerId = custId, customerName = "Asha")
        val initialForm = runBlocking {
            withTimeout(5_000) { vm.uiState.first { it.udhaariForm != null }.udhaariForm!! }
        }
        vm.updateUdhaariForm(initialForm.copy(amountText = "500", notes = "Original loan"))
        vm.submitUdhaari()

        val locked = runBlocking {
            withTimeout(5_000) { vm.uiState.first { it.udhaariForm?.isLockedForRetry == true }.udhaariForm!! }
        }
        val originalKey = locked.idempotencyKey

        // Dismissing and reopening retains the exact unresolved attempt and key.
        vm.closeAddUdhaariDialog()
        vm.openAddUdhaariDialog(customerId = "other-id", customerName = "Other")
        val reopened = runBlocking {
            withTimeout(5_000) { vm.uiState.first { it.udhaariForm != null }.udhaariForm!! }
        }
        assertTrue(reopened.isLockedForRetry)
        assertEquals(originalKey, reopened.idempotencyKey)
        assertEquals("Original loan", reopened.notes)

        // Attempted edit while locked is ignored.
        vm.updateUdhaariForm(reopened.copy(notes = "Tampered loan"))
        vm.submitUdhaari()
        val msg = runBlocking {
            withTimeout(5_000) { vm.uiState.first { it.udhaariForm?.pendingApprovalMessage != null }.udhaariForm?.pendingApprovalMessage }
        }
        assertEquals("Queued.", msg)
        assertEquals(2, observedKeys.size)
        assertEquals(observedKeys[0], observedKeys[1])
    }

    @Test
    fun allocatePaymentFifo_retainsIdempotencyKeyAcrossAmbiguousRetry() {
        val paymentId = UUID.randomUUID().toString()
        val observedKeys = mutableListOf<String?>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when {
                request.path?.contains("/payments/$paymentId/allocate-fifo") == true -> {
                    observedKeys += request.getHeader("Idempotency-Key")
                    if (observedKeys.size == 1) {
                        MockResponse().setResponseCode(500).setBody("""{"code":"internal_error","title":"Temp"}""")
                    } else {
                        MockResponse().setResponseCode(200).setBody("""{"allocatedAmount":250.00}""")
                    }
                }
                else -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
            }
        }

        vm.allocatePaymentFifo(custId, paymentId)
        val firstAttemptDeadline = System.currentTimeMillis() + 5_000
        while (observedKeys.size < 1 && System.currentTimeMillis() < firstAttemptDeadline) Thread.sleep(10)
        Thread.sleep(50)
        vm.allocatePaymentFifo(custId, paymentId)
        val secondAttemptDeadline = System.currentTimeMillis() + 5_000
        while (observedKeys.size < 2 && System.currentTimeMillis() < secondAttemptDeadline) Thread.sleep(10)

        assertEquals(2, observedKeys.size)
        assertNotNull(observedKeys[0])
        assertEquals(observedKeys[0], observedKeys[1])
    }

    @Test
    fun filterAccountsForUdhaariMode_scopesCashToActiveBranch() {
        val accounts = listOf(
            FinancialAccountDto(id = "a1", name = "Shop A Cash", accountType = CashAccountTypes.SHOP_CASH, branchId = branchId, isActive = true),
            FinancialAccountDto(id = "a2", name = "Shop B Cash", accountType = CashAccountTypes.SHOP_CASH, branchId = otherBranchId, isActive = true),
            FinancialAccountDto(id = "b1", name = "HDFC Bank", accountType = CashAccountTypes.BANK, branchId = null, isActive = true),
            FinancialAccountDto(id = "u1", name = "Shop UPI", accountType = CashAccountTypes.UPI, branchId = null, isActive = true),
        )
        assertEquals(listOf("a1"), filterAccountsForUdhaariMode(accounts, "Cash", branchId).map { it.id })
        assertEquals(listOf("b1", "u1"), filterAccountsForUdhaariMode(accounts, "UPI", branchId).map { it.id })
        assertEquals(listOf("b1"), filterAccountsForUdhaariMode(accounts, "BankTransfer", branchId).map { it.id })
    }

    @Test
    fun submitUdhaari_validatesCashAccountAndDueDateAndNotes() {
        vm.openAddUdhaariDialog(customerId = custId, customerName = "Asha")
        vm.updateUdhaariForm(
            UdhaariFormState(
                isNewCustomer = false,
                selectedCustomerId = custId,
                selectedCustomerName = "Asha",
                udhaariType = CustomerUdhaariTypes.CASH_GIVEN,
                amountText = "500",
                entryDate = "2026-12-26",
                dueDate = "2026-12-20",
                notes = "Hand loan",
                paymentMode = "Cash",
                paymentAccountId = null,
            ),
        )
        vm.submitUdhaari()
        val firstErr = runBlocking {
            withTimeout(5_000) {
                vm.uiState.first { it.udhaariForm?.error != null }.udhaariForm!!
            }
        }
        assertEquals("validation_error", firstErr.error?.code)
        assertTrue(firstErr.error?.message.orEmpty().contains("Due date"))

        vm.updateUdhaariForm(firstErr.copy(dueDate = "2026-12-30", paymentAccountId = null, error = null))
        vm.submitUdhaari()
        val secondErr = runBlocking {
            withTimeout(5_000) {
                vm.uiState.first { it.udhaariForm?.error != null }.udhaariForm!!
            }
        }
        assertTrue(secondErr.error?.message.orEmpty().contains("payment account"))
    }

    @Test
    fun duplicatePhone_switchesToExistingCustomerOnOneTap() {
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path?.substringBefore('?')) {
                "/api/customers/udhaari" -> MockResponse().setResponseCode(409).setBody(
                    """{"code":"duplicate_customer_phone","title":"Customer exists","matches":[{"customerId":"$custId","name":"Asha Existing","phone":"9876543210","outstandingBalance":400.00}]}""",
                )
                "/api/cash/accounts" -> MockResponse().setResponseCode(200).setBody("[]")
                else -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
            }
        }

        vm.openAddUdhaariDialog()
        val initialForm = runBlocking {
            withTimeout(5_000) { vm.uiState.first { it.udhaariForm != null }.udhaariForm!! }
        }
        vm.updateUdhaariForm(
            initialForm.copy(
                isNewCustomer = true,
                newName = "Asha Dup",
                newPhone = "+91 98765-43210",
                amountText = "250",
                notes = "New credit",
            ),
        )
        vm.submitUdhaari()
        val afterFail = runBlocking {
            withTimeout(5_000) {
                vm.uiState.first { it.udhaariForm?.duplicateMatches?.isNotEmpty() == true }.udhaariForm!!
            }
        }
        assertEquals(1, afterFail.duplicateMatches.size)

        vm.useExistingCustomerForUdhaari(afterFail.duplicateMatches.first())
        val switched = runBlocking {
            withTimeout(5_000) {
                vm.uiState.first { it.udhaariForm?.isNewCustomer == false && it.udhaariForm?.selectedCustomerId == custId }.udhaariForm!!
            }
        }
        assertFalse(switched.isNewCustomer)
        assertEquals(custId, switched.selectedCustomerId)
        assertEquals("Asha Existing", switched.selectedCustomerName)
        assertTrue(switched.duplicateMatches.isEmpty())
    }

    @Test
    fun submitUdhaari_handlesPendingApproval202() {
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when (request.path?.substringBefore('?')) {
                "/api/customers/udhaari" -> MockResponse().setResponseCode(202).setBody(
                    """{"status":"PENDING_APPROVAL","approvalRequestId":"11111111-2222-3333-4444-555555555555","approvalOperationType":"ManualUdhaariThreshold","message":"Waiting for owner approval."}""",
                )
                "/api/cash/accounts" -> MockResponse().setResponseCode(200).setBody("[]")
                else -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
            }
        }

        vm.openAddUdhaariDialog(customerId = custId, customerName = "Asha")
        val initialForm = runBlocking {
            withTimeout(5_000) { vm.uiState.first { it.udhaariForm != null }.udhaariForm!! }
        }
        vm.updateUdhaariForm(initialForm.copy(amountText = "1500", notes = "High amount"))
        vm.submitUdhaari()
        val msg = runBlocking {
            withTimeout(5_000) {
                vm.uiState.first { it.udhaariForm?.pendingApprovalMessage != null }.udhaariForm?.pendingApprovalMessage
            }
        }
        assertEquals("Waiting for owner approval.", msg)
    }

    @Test
    fun reverseUdhaari_surfacesAllocatedPaymentsError() {
        val uId = UUID.randomUUID().toString()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when {
                request.path?.startsWith("/api/customers/udhaari/$uId/reverse") == true -> MockResponse().setResponseCode(422).setBody(
                    """{"code":"udhaari_has_allocated_payments","title":"Reverse allocated payments first."}""",
                )
                else -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
            }
        }

        vm.openReverseUdhaariDialog(
            CustomerUdhaariDto(id = uId, customerId = custId, udhaariNumber = "UDH-20261226-ABCD1234", udhaariType = CustomerUdhaariTypes.CASH_GIVEN, amount = BigDecimal("500")),
        )
        vm.updateReverseUdhaariReason("Wrong entry")
        vm.confirmReverseUdhaari()
        val errCode = runBlocking {
            withTimeout(5_000) {
                vm.uiState.first { it.reverseUdhaariDialog?.error != null }.reverseUdhaariDialog?.error?.code
            }
        }
        assertEquals("udhaari_has_allocated_payments", errCode)
    }

    @Test
    fun parseManualUdhaariTerms_parsesNewCustomerPayload() {
        val json = """{"customerName":"Raju","newCustomer":{"name":"Raju","phone":"9999988888"},"udhaariType":"CashGiven","amount":1200.00,"entryDate":"2026-12-26","dueDate":"2027-01-10","paymentMode":"Cash","paymentAccountName":"Shop A Cash","notes":"Loan","creditLimitBreached":false,"thresholdExceeded":true}"""
        val terms = parseManualUdhaariTerms(json)
        assertNotNull(terms)
        assertEquals("Raju", terms!!.customerName)
        assertTrue(terms.isNewCustomer)
        assertEquals("9999988888", terms.newCustomerPhone)
        assertEquals("CashGiven", terms.udhaariType)
        assertEquals(BigDecimal("1200.00"), terms.amount)
        assertEquals("Shop A Cash", terms.paymentAccountName)
        assertTrue(terms.thresholdExceeded)
    }
}
