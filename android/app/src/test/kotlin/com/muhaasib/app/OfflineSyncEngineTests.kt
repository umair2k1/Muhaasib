package com.muhaasib.app

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import androidx.lifecycle.viewModelScope
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.InventoryCacheEntity
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.local.OutboxOperationTypes
import com.muhaasib.app.data.local.OutboxStatuses
import com.muhaasib.app.data.local.PaymentVerificationStatuses
import com.muhaasib.app.data.local.QueueLimitCacheEntity
import com.muhaasib.app.data.offline.GlobalSyncBadgeState
import com.muhaasib.app.data.offline.OfflineCheckoutLinePayload
import com.muhaasib.app.data.offline.OfflineCheckoutPayload
import com.muhaasib.app.data.offline.OfflineEnqueueOutcome
import com.muhaasib.app.data.offline.OfflinePaymentLinePayload
import com.muhaasib.app.data.offline.OfflineSyncEngine
import com.muhaasib.app.data.offline.OfflineSyncScheduler
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.BarcodeRepository
import com.muhaasib.app.data.repository.CashRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.ui.inventory.InventoryViewModel
import com.muhaasib.app.ui.sync.SyncQueueViewModel
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.cancel
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.setMain
import kotlinx.coroutines.withTimeout
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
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
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowNetworkCapabilities
import java.math.BigDecimal
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34])
class OfflineSyncEngineTests {

    private val mainDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var context: Context
    private lateinit var db: MuhaasibDatabase
    private lateinit var vault: InMemoryKeyValueVault
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var clock: FakeClockProvider
    private lateinit var networkMonitor: NetworkMonitor
    private lateinit var outboxRepo: OutboxRepository
    private lateinit var syncEngine: OfflineSyncEngine
    private lateinit var syncScheduler: OfflineSyncScheduler
    private lateinit var authRepo: AuthRepository
    private lateinit var catalogueRepo: CatalogueAndInventoryRepository
    private lateinit var barcodeRepo: BarcodeRepository

    @Before
    fun setUp() = runBlocking {
        Dispatchers.setMain(mainDispatcher)
        server = MockWebServer()
        server.start()
        context = ApplicationProvider.getApplicationContext()
        vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-1",
                refreshToken = "ref-1",
                expiresAt = "2026-12-30T00:00:00Z",
                userId = "user-1",
                displayName = "Cashier 1",
                tenantId = "tenant-1",
                allBranches = false,
                branchIds = listOf("branch-1"),
                permissions = listOf("pos:checkout"),
                isOwner = false,
                deviceId = "dev-1",
                activeBranchId = "branch-1",
            ),
        )

        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val sessionEventBus = SessionEventBus()
        val cacheCoordinator = SessionCacheCoordinator()
        clock = FakeClockProvider()
        apiProvider = MuhaasibApiProvider(
            sessionVault,
            MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            TokenAuthenticator(sessionVault, deviceProvider, sessionEventBus),
        )
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()

        db.branchDao().replaceAllWithSync(
            listOf(
                BranchEntity("branch-1", "B01", "Main Shop", null, null, "Shop", true, true, true, clock.nowEpochMs()),
            ),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )
        db.inventoryDao().replaceForBranchWithSync(
            "branch-1",
            listOf(
                InventoryCacheEntity(
                    productId = "p1",
                    branchId = "branch-1",
                    productName = "Cooker 5L",
                    category = "Cookware",
                    stockQty = BigDecimal("10"),
                    costPrice = BigDecimal("1000.00"),
                    effectiveSellPrice = BigDecimal("1500.00"),
                    gstRate = BigDecimal("12.00"),
                    hsnCode = "7615",
                    stockStatus = "InStock",
                    lastSyncedAtEpochMs = clock.nowEpochMs(),
                ),
            ),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )

        networkMonitor = NetworkMonitor(context)
        setOnline(false)

        authRepo = AuthRepository(apiProvider, sessionVault, deviceProvider, db.branchDao(), db.syncMetadataDao(), db, clock, cacheCoordinator)
        catalogueRepo = CatalogueAndInventoryRepository(apiProvider, db.productDao(), db.inventoryDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        barcodeRepo = BarcodeRepository(apiProvider, db.barcodeCacheDao(), db.inventoryDao(), db.productDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        outboxRepo = OutboxRepository(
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
        syncEngine = OfflineSyncEngine(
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
        syncScheduler = OfflineSyncScheduler(context, networkMonitor, syncEngine)
    }

    @After
    fun tearDown() {
        try {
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

    private fun setOnline(online: Boolean) {
        val cm = context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
        val net = cm.activeNetwork ?: return
        val caps = ShadowNetworkCapabilities.newInstance()
        if (online) {
            shadowOf(caps).addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
        }
        networkMonitor.networkCallback.onCapabilitiesChanged(net, caps)
        if (!online) {
            networkMonitor.networkCallback.onLost(net)
        }
    }

    @Test
    fun offlineCheckout_enqueuesAtomically_recordsProvisionalMovement_andDoesNotMutateConfirmedStock() = runBlocking {
        val outcome = outboxRepo.enqueueSaleCheckout(
            branchId = "branch-1",
            lines = listOf(OfflineCheckoutLinePayload("p1", "Cooker 5L", BigDecimal("2"))),
            customerId = null,
            walkInCustomerName = "Walk-in",
            invoiceDiscount = BigDecimal.ZERO,
            payments = listOf(OfflinePaymentLinePayload("UPI", BigDecimal("3000.00"))),
            description = null,
            estimatedGrandTotal = BigDecimal("3000.00"),
        )
        assertTrue(outcome is OfflineEnqueueOutcome.Enqueued)
        val enqueued = outcome as OfflineEnqueueOutcome.Enqueued

        val op = db.outboxDao().getById(enqueued.operationId)
        assertNotNull(op)
        assertEquals(OutboxStatuses.PENDING_SYNC, op?.status)
        assertEquals(PaymentVerificationStatuses.PENDING_VERIFICATION, op?.paymentVerificationStatus)

        // Confirmed cached stock remains 10; provisional movement records -2
        val inv = db.inventoryDao().searchForBranch("branch-1", "").first()
        assertEquals(BigDecimal("10"), inv.stockQty)
        val movements = db.provisionalInventoryDao().getForBranch("branch-1")
        assertEquals(1, movements.size)
        assertEquals(BigDecimal("-2"), movements.first().qtyDelta)

        val invVm = InventoryViewModel(authRepo, catalogueRepo, outboxRepo, networkMonitor, barcodeRepo, com.muhaasib.app.data.repository.CategoriesRepository(apiProvider))
        try {
            val invState = withTimeout(5_000) {
                invVm.uiState.first { it.provisionalDeltaByBranchProduct["branch-1" to "p1"]?.compareTo(BigDecimal("-2")) == 0 }
            }
            assertEquals(BigDecimal("10"), invState.items.first().stockQty)
            assertEquals(BigDecimal("-2"), invState.provisionalDeltaByBranchProduct["branch-1" to "p1"])
        } finally {
            invVm.viewModelScope.cancel()
        }
    }

    @Test
    fun syncEngine_recoversInterruptedSyncing_ordersCustomerBeforeSale_andKeepsPaymentVerificationPending() = runBlocking {
        // 1. Create offline customer
        val custRes = outboxRepo.enqueueCustomerCreate("branch-1", "Amina Traders", "9998887776", null)
            as OfflineEnqueueOutcome.Enqueued
        // 2. Create offline UPI sale referencing local customer
        val saleRes = outboxRepo.enqueueSaleCheckout(
            branchId = "branch-1",
            lines = listOf(OfflineCheckoutLinePayload("p1", "Cooker 5L", BigDecimal("1"))),
            customerId = custRes.localEntityId,
            walkInCustomerName = null,
            invoiceDiscount = BigDecimal.ZERO,
            payments = listOf(OfflinePaymentLinePayload("UPI", BigDecimal("1500.00"))),
            description = null,
            estimatedGrandTotal = BigDecimal("1500.00"),
        ) as OfflineEnqueueOutcome.Enqueued

        // Simulate process death mid-SYNCING on customer op
        db.outboxDao().claimForSync(custRes.operationId, listOf(OutboxStatuses.PENDING_SYNC), clock.nowEpochMs())
        assertEquals(OutboxStatuses.SYNCING, db.outboxDao().getById(custRes.operationId)?.status)

        val recordedPaths = mutableListOf<String>()
        var checkoutCustomerIdSeen: String? = null
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path.orEmpty()
                recordedPaths += path
                return when {
                    path.startsWith("/api/sync/limits") -> MockResponse().setResponseCode(200).setBody(
                        """{"effectiveScope":"Default","effectiveRule":{"warningPercent":80}}""",
                    )
                    path == "/api/customers" -> {
                        assertEquals("true", request.getHeader("X-Offline-Sync"))
                        assertEquals("offline", request.getHeader("X-Sync-Mode"))
                        assertEquals(custRes.operationId, request.getHeader("Idempotency-Key"))
                        MockResponse().setResponseCode(201).setBody("""{"id":"server-cust-123"}""")
                    }
                    path == "/api/pos/checkout" -> {
                        assertEquals("true", request.getHeader("X-Offline-Sync"))
                        assertEquals(saleRes.operationId, request.getHeader("Idempotency-Key"))
                        val json = Json.parseToJsonElement(request.body.readUtf8()).jsonObject
                        checkoutCustomerIdSeen = json["customerId"]?.jsonPrimitive?.content
                        MockResponse().setResponseCode(201).setBody(
                            """{"saleId":"server-sale-456","invoiceNumber":"B01/26-27/000099","grandTotal":1500.00,"amountPaid":1500.00,"balance":0.00,"saleDate":"2026-12-17T00:00:00Z"}""",
                        )
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        setOnline(true)
        val batch = syncEngine.syncPendingOperations(forceManual = false)
        assertEquals(2, batch.syncedCount)
        assertEquals("server-cust-123", checkoutCustomerIdSeen)

        val syncedSale = db.outboxDao().getById(saleRes.operationId)!!
        assertEquals(OutboxStatuses.SYNCED, syncedSale.status)
        assertEquals("server-sale-456", syncedSale.serverEntityId)
        assertEquals("B01/26-27/000099", syncedSale.serverReference)
        // Upload != payment verification
        assertEquals(PaymentVerificationStatuses.PENDING_VERIFICATION, syncedSale.paymentVerificationStatus)
        // Provisional movement cleaned up on SYNCED
        assertTrue(db.provisionalInventoryDao().getForBranch("branch-1").isEmpty())

        val status = outboxRepo.observeGlobalSyncStatus("branch-1").first()
        assertEquals(GlobalSyncBadgeState.ALL_SYNCED, status.badgeState)
        assertEquals(1, status.pendingVerificationCount)
    }

    @Test
    fun syncEngine_retriesTransient500WithSameOperationId_andMovesConflictsToNeedsAttention() = runBlocking {
        val sale1 = outboxRepo.enqueueSaleCheckout(
            branchId = "branch-1",
            lines = listOf(OfflineCheckoutLinePayload("p1", "Cooker 5L", BigDecimal("1"))),
            customerId = null,
            walkInCustomerName = "Walk-in",
            invoiceDiscount = BigDecimal.ZERO,
            payments = listOf(OfflinePaymentLinePayload("Cash", BigDecimal("1500.00"))),
            description = null,
            estimatedGrandTotal = BigDecimal("1500.00"),
        ) as OfflineEnqueueOutcome.Enqueued

        var attempt = 0
        val seenKeys = mutableListOf<String?>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path.orEmpty()
                if (path.startsWith("/api/sync/limits")) {
                    return MockResponse().setResponseCode(200).setBody("""{"effectiveScope":"Default","effectiveRule":{}}""")
                }
                if (path == "/api/pos/checkout") {
                    attempt += 1
                    seenKeys += request.getHeader("Idempotency-Key")
                    return if (attempt == 1) {
                        MockResponse().setResponseCode(500).setBody("""{"status":500,"code":"internal_error","title":"Server busy"}""")
                    } else {
                        MockResponse().setResponseCode(409).setBody(
                            """{"status":409,"code":"offline_duplicate_sale_suspected","title":"Possible duplicate sale from another device."}""",
                        )
                    }
                }
                if (path == "/api/approvals") {
                    val body = Json.parseToJsonElement(request.body.readUtf8()).jsonObject
                    assertEquals("false", body["isOffline"]?.jsonPrimitive?.content)
                    assertEquals("OfflineDuplicateSale", body["operationType"]?.jsonPrimitive?.content)
                    return MockResponse().setResponseCode(201).setBody("""{"id":"appr-dup-1","decision":"Pending"}""")
                }
                return MockResponse().setResponseCode(404)
            }
        }

        setOnline(true)
        val firstRun = syncEngine.syncPendingOperations(forceManual = false)
        assertEquals(1, firstRun.transientRetryCount)
        val after500 = db.outboxDao().getById(sale1.operationId)!!
        assertEquals(OutboxStatuses.PENDING_SYNC, after500.status)
        assertEquals(1, after500.retryCount)
        assertNotNull(after500.nextAttemptAtEpochMs)

        // Manual Sync Now bypasses backoff and hits 409 conflict
        val secondRun = syncEngine.syncPendingOperations(forceManual = true)
        assertEquals(1, secondRun.needsAttentionCount)
        assertEquals(listOf(sale1.operationId, sale1.operationId), seenKeys)

        val afterConflict = db.outboxDao().getById(sale1.operationId)!!
        assertEquals(OutboxStatuses.NEEDS_ATTENTION, afterConflict.status)
        assertEquals("offline_duplicate_sale_suspected", afterConflict.conflictReasonCode)
        assertTrue(afterConflict.needsOwnerReview)

        // Online-only owner review request
        val reviewRes = outboxRepo.requestOwnerReviewForOperation(sale1.operationId)
        assertTrue(reviewRes is com.muhaasib.app.core.network.AppResult.Success)
        assertEquals("appr-dup-1", db.outboxDao().getById(sale1.operationId)?.approvalRequestId)
    }

    @Test
    fun queueLimit_blocksWhenHardLimitBreached_andAllowsSaveWithOwnerReview() = runBlocking {
        db.queueLimitCacheDao().upsert(
            QueueLimitCacheEntity(
                scopeKey = "branch:branch-1",
                effectiveScope = "Branch",
                maxPendingValue = BigDecimal("5000.00"),
                maxPendingCount = 1,
                maxOfflineDurationMinutes = 60,
                warningPercent = 50,
                syncedAtEpochMs = clock.nowEpochMs(),
            ),
        )

        // 1st op: allowed with warning (1/1 == 100% >= 50%)
        val first = outboxRepo.enqueueSaleCheckout(
            branchId = "branch-1",
            lines = listOf(OfflineCheckoutLinePayload("p1", "Cooker 5L", BigDecimal("1"))),
            customerId = null,
            walkInCustomerName = "Cust 1",
            invoiceDiscount = BigDecimal.ZERO,
            payments = listOf(OfflinePaymentLinePayload("Cash", BigDecimal("1500.00"))),
            description = null,
            estimatedGrandTotal = BigDecimal("1500.00"),
        )
        assertTrue(first is OfflineEnqueueOutcome.Enqueued)
        assertNotNull((first as OfflineEnqueueOutcome.Enqueued).warningMessage)

        // 2nd op: hard-limit blocked (count 2 > 1)
        val blocked = outboxRepo.enqueueSaleCheckout(
            branchId = "branch-1",
            lines = listOf(OfflineCheckoutLinePayload("p1", "Cooker 5L", BigDecimal("1"))),
            customerId = null,
            walkInCustomerName = "Cust 2",
            invoiceDiscount = BigDecimal.ZERO,
            payments = listOf(OfflinePaymentLinePayload("Cash", BigDecimal("1500.00"))),
            description = null,
            estimatedGrandTotal = BigDecimal("1500.00"),
            saveWithOwnerReview = false,
        )
        assertTrue(blocked is OfflineEnqueueOutcome.HardLimitBlocked)

        // 2nd op with Owner Review exception: saved durably
        val overrideSave = outboxRepo.enqueueSaleCheckout(
            branchId = "branch-1",
            lines = listOf(OfflineCheckoutLinePayload("p1", "Cooker 5L", BigDecimal("1"))),
            customerId = null,
            walkInCustomerName = "Cust 2",
            invoiceDiscount = BigDecimal.ZERO,
            payments = listOf(OfflinePaymentLinePayload("Cash", BigDecimal("1500.00"))),
            description = null,
            estimatedGrandTotal = BigDecimal("1500.00"),
            saveWithOwnerReview = true,
        ) as OfflineEnqueueOutcome.Enqueued
        val op2 = db.outboxDao().getById(overrideSave.operationId)!!
        assertTrue(op2.needsOwnerReview)
        assertEquals(OutboxRepository.CONFLICT_QUEUE_LIMIT_BREACH, op2.conflictReasonCode)
    }

    @Test
    fun syncEngine_marks403AsNeedsAttention_and400AsFailedWithoutLooping() = runBlocking {
        val opForbidden = outboxRepo.enqueueCustomerCreate("branch-1", "Blocked User", null, null)
            as OfflineEnqueueOutcome.Enqueued
        val opInvalid = outboxRepo.enqueueSaleCheckout(
            branchId = "branch-1",
            lines = listOf(OfflineCheckoutLinePayload("p1", "Cooker 5L", BigDecimal("1"))),
            customerId = null,
            walkInCustomerName = "Bad Sale",
            invoiceDiscount = BigDecimal.ZERO,
            payments = emptyList(),
            description = null,
            estimatedGrandTotal = BigDecimal("1500.00"),
        ) as OfflineEnqueueOutcome.Enqueued

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path.orEmpty()
                return when {
                    path.startsWith("/api/sync/limits") -> MockResponse().setResponseCode(200).setBody("""{"effectiveScope":"Default","effectiveRule":{}}""")
                    path == "/api/customers" -> MockResponse().setResponseCode(403).setBody("""{"status":403,"code":"forbidden","title":"Permission revoked"}""")
                    path == "/api/pos/checkout" -> MockResponse().setResponseCode(400).setBody("""{"status":400,"code":"validation_error","title":"Invalid payload"}""")
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        setOnline(true)
        val batch = syncEngine.syncPendingOperations(forceManual = false)
        assertEquals(1, batch.needsAttentionCount)
        assertEquals(1, batch.failedCount)

        assertEquals(OutboxStatuses.NEEDS_ATTENTION, db.outboxDao().getById(opForbidden.operationId)?.status)
        assertEquals(OutboxStatuses.FAILED, db.outboxDao().getById(opInvalid.operationId)?.status)
        // Provisional inventory cleaned up on permanent failure
        assertTrue(db.provisionalInventoryDao().getForBranch("branch-1").isEmpty())

        // Second sync run does NOT loop on NEEDS_ATTENTION or FAILED
        val secondBatch = syncEngine.syncPendingOperations(forceManual = false)
        assertEquals(0, secondBatch.attemptedCount)

        // Retrying the FAILED checkout restores its provisional inventory movement
        val retryRes = outboxRepo.retryOperation(opInvalid.operationId)
        assertTrue(retryRes is com.muhaasib.app.core.network.AppResult.Success)
        assertEquals(OutboxStatuses.PENDING_SYNC, db.outboxDao().getById(opInvalid.operationId)?.status)
        val restoredMovements = db.provisionalInventoryDao().getForBranch("branch-1")
        assertEquals(1, restoredMovements.size)
        assertEquals(BigDecimal("-1"), restoredMovements.first().qtyDelta)
    }

    @Test
    fun c5_queueLimitPolicy_nullHardLimitBreached_failsClosedToNeedsAttention() = runBlocking {
        val enqueued = outboxRepo.enqueueSaleCheckout(
            branchId = "branch-1",
            lines = listOf(OfflineCheckoutLinePayload("p1", "Cooker 5L", BigDecimal("1"))),
            customerId = null,
            walkInCustomerName = "Walk-in",
            invoiceDiscount = BigDecimal.ZERO,
            payments = listOf(OfflinePaymentLinePayload("Cash", BigDecimal("1500.00"))),
            description = null,
            estimatedGrandTotal = BigDecimal("1500.00"),
            saveWithOwnerReview = true,
        ) as OfflineEnqueueOutcome.Enqueued

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path.orEmpty()
                return when {
                    path.startsWith("/api/sync/limits") -> MockResponse().setResponseCode(200).setBody("""{"effectiveScope":"Default","effectiveRule":{}}""")
                    path == "/api/sync/policy/evaluate" -> MockResponse().setResponseCode(200).setBody("""{"decision":"unknown"}""")
                    path == "/api/approvals" -> MockResponse().setResponseCode(201).setBody("""{"id":"appr-null-1","decision":"Pending"}""")
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        setOnline(true)
        val batch = syncEngine.syncPendingOperations(forceManual = false)
        assertEquals(0, batch.syncedCount)
        assertEquals(1, batch.needsAttentionCount)
        val op = db.outboxDao().getById(enqueued.operationId)!!
        assertEquals(OutboxStatuses.NEEDS_ATTENTION, op.status)
        assertEquals("appr-null-1", op.approvalRequestId)
        assertEquals(clock.nowEpochMs(), op.lastAttemptAtEpochMs)
    }

    @Test
    fun m20_retryGuards_deleteLocalSale_andLastAttemptTimestampPreserved() = runBlocking {
        val enqueued = outboxRepo.enqueueSaleCheckout(
            branchId = "branch-1",
            lines = listOf(OfflineCheckoutLinePayload("p1", "Cooker 5L", BigDecimal("1"))),
            customerId = null,
            walkInCustomerName = "Walk-in",
            invoiceDiscount = BigDecimal.ZERO,
            payments = listOf(OfflinePaymentLinePayload("Cash", BigDecimal("1500.00"))),
            description = null,
            estimatedGrandTotal = BigDecimal("1500.00"),
        ) as OfflineEnqueueOutcome.Enqueued

        assertNotNull(db.saleDao().getById(enqueued.localEntityId))

        // retryOperation rejects actively SYNCING rows
        db.outboxDao().claimForSync(enqueued.operationId, listOf(OutboxStatuses.PENDING_SYNC), clock.nowEpochMs())
        val syncingRetry = outboxRepo.retryOperation(enqueued.operationId)
        assertTrue(syncingRetry is AppResult.Failure)
        assertEquals("invalid_operation_state", (syncingRetry as AppResult.Failure).error.code)

        // Reset back to PENDING_SYNC to verify successful sync deletes local-sale-* and stamps lastAttemptAtEpochMs
        db.outboxDao().releaseClaimToPending(enqueued.operationId, clock.nowEpochMs())
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path.orEmpty()
                return when {
                    path.startsWith("/api/sync/limits") -> MockResponse().setResponseCode(200).setBody("""{"effectiveScope":"Default","effectiveRule":{}}""")
                    path == "/api/pos/checkout" -> MockResponse().setResponseCode(201).setBody(
                        """{"saleId":"server-sale-m20","invoiceNumber":"B01/26-27/000200","grandTotal":1500.00,"amountPaid":1500.00,"balance":0.00,"saleDate":"2026-12-25T00:00:00Z"}""",
                    )
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        setOnline(true)
        val batch = syncEngine.syncPendingOperations(forceManual = false)
        assertEquals(1, batch.syncedCount)
        assertNull(db.saleDao().getById(enqueued.localEntityId))
        assertNotNull(db.saleDao().getById("server-sale-m20"))
        val syncedOp = db.outboxDao().getById(enqueued.operationId)!!
        assertEquals(clock.nowEpochMs(), syncedOp.lastAttemptAtEpochMs)

        // retryOperation rejects already SYNCED rows
        val syncedRetry = outboxRepo.retryOperation(enqueued.operationId)
        assertTrue(syncedRetry is AppResult.Failure)
        assertEquals("invalid_operation_state", (syncedRetry as AppResult.Failure).error.code)
    }

    @Test
    fun m20_cancellationDuringDispatch_releasesSyncingClaimToPending() = runBlocking {
        val enqueued = outboxRepo.enqueueSaleCheckout(
            branchId = "branch-1",
            lines = listOf(OfflineCheckoutLinePayload("p1", "Cooker 5L", BigDecimal("1"))),
            customerId = null,
            walkInCustomerName = "Walk-in",
            invoiceDiscount = BigDecimal.ZERO,
            payments = listOf(OfflinePaymentLinePayload("Cash", BigDecimal("1500.00"))),
            description = null,
            estimatedGrandTotal = BigDecimal("1500.00"),
        ) as OfflineEnqueueOutcome.Enqueued

        val checkoutStarted = CountDownLatch(1)
        val allowResponse = CountDownLatch(1)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path.orEmpty()
                return when {
                    path.startsWith("/api/sync/limits") -> MockResponse().setResponseCode(200).setBody("""{"effectiveScope":"Default","effectiveRule":{}}""")
                    path == "/api/pos/checkout" -> {
                        checkoutStarted.countDown()
                        allowResponse.await(5, TimeUnit.SECONDS)
                        MockResponse().setResponseCode(201).setBody(
                            """{"saleId":"server-sale-late","invoiceNumber":"B01/26-27/000201","grandTotal":1500.00,"amountPaid":1500.00,"balance":0.00}""",
                        )
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        setOnline(true)
        val job = launch(Dispatchers.IO) {
            syncEngine.syncPendingOperations(forceManual = false)
        }
        try {
            assertTrue(checkoutStarted.await(5, TimeUnit.SECONDS))
            assertEquals(OutboxStatuses.SYNCING, db.outboxDao().getById(enqueued.operationId)?.status)
            job.cancelAndJoin()
            assertEquals(OutboxStatuses.PENDING_SYNC, db.outboxDao().getById(enqueued.operationId)?.status)
        } finally {
            allowResponse.countDown()
        }
    }

    @Test
    fun m19_buildReceiptCopy_preservesDiscountsGiftPercentDiscountGstinHsnAndGst() = runBlocking {
        val enqueued = outboxRepo.enqueueSaleCheckout(
            branchId = "branch-1",
            lines = listOf(
                OfflineCheckoutLinePayload(
                    productId = "p1",
                    productName = "Cooker 5L",
                    qty = BigDecimal("1"),
                    unitPrice = BigDecimal("1000.00"),
                    discountPercent = BigDecimal("10"),
                    lineDiscountAmount = BigDecimal("100.00"),
                    hsnCode = "7615",
                    gstRate = BigDecimal("18.00"),
                ),
                OfflineCheckoutLinePayload(
                    productId = "p2",
                    productName = "Ladle",
                    qty = BigDecimal("1"),
                    isGift = true,
                    unitPrice = BigDecimal("250.00"),
                    gstRate = BigDecimal("12.00"),
                ),
            ),
            customerId = null,
            walkInCustomerName = "Walk-in",
            invoiceDiscount = BigDecimal.ZERO,
            invoiceDiscountPercent = BigDecimal("10"),
            payments = listOf(OfflinePaymentLinePayload("Cash", BigDecimal("810.00"))),
            description = null,
            estimatedGrandTotal = BigDecimal("810.00"),
        ) as OfflineEnqueueOutcome.Enqueued

        val stored = db.outboxDao().getById(enqueued.operationId)!!
        val enrichedPayload = com.muhaasib.app.core.network.MuhaasibJson.instance
            .decodeFromString<OfflineCheckoutPayload>(stored.payloadJson)
            .copy(shopGstin = "27AABCU9603R1ZM")
        val updatedOp = stored.copy(
            payloadJson = com.muhaasib.app.core.network.MuhaasibJson.instance.encodeToString(enrichedPayload),
        )
        db.outboxDao().upsert(updatedOp)

        val receipt = outboxRepo.buildReceiptCopy(updatedOp).getOrThrow()
        assertEquals("27AABCU9603R1ZM", receipt.shopGstin)
        assertEquals("7615", receipt.lines[0].hsnCode)
        assertEquals(BigDecimal("100.00"), receipt.lines[0].discountAmount)
        assertEquals(BigDecimal("900.00"), receipt.lines[0].lineTotal)
        assertTrue(receipt.lines[1].isGift)
        assertEquals(0, BigDecimal.ZERO.compareTo(receipt.lines[1].unitPrice))
        assertEquals(0, BigDecimal.ZERO.compareTo(receipt.lines[1].lineTotal))
        assertEquals(BigDecimal("90.00"), receipt.invoiceDiscount)
        // Inclusive 18% GST on 810.00 => taxable 686.44, GST 123.56, CGST 61.78, SGST 61.78
        assertEquals(BigDecimal("61.78"), receipt.cgstAmount)
        assertEquals(BigDecimal("61.78"), receipt.sgstAmount)
    }

    @Test
    fun m22_isElectronicPaymentMode_includesBankTransferAndCheque() {
        assertTrue(OutboxRepository.isElectronicPaymentMode("BankTransfer"))
        assertTrue(OutboxRepository.isElectronicPaymentMode("banktransfer"))
        assertTrue(OutboxRepository.isElectronicPaymentMode("Cheque"))
        assertTrue(OutboxRepository.isElectronicPaymentMode("CHEQUE"))
        assertFalse(OutboxRepository.isElectronicPaymentMode("Cash"))
        assertFalse(OutboxRepository.isElectronicPaymentMode("Credit"))
    }

    @Test
    fun syncQueueViewModel_offlineWithActiveSession_skipsVerificationFetch() = runBlocking {
        setOnline(false)
        val vm = SyncQueueViewModel(
            authRepository = authRepo,
            outboxRepository = outboxRepo,
            offlineSyncScheduler = syncScheduler,
            apiProvider = apiProvider,
            cashRepository = CashRepository(apiProvider),
        )
        try {
            vm.refreshPaymentVerifications()
            assertEquals(0, server.requestCount)
        } finally {
            vm.viewModelScope.cancel()
        }
    }
}
