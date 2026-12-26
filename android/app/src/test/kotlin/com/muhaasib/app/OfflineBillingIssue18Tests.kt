package com.muhaasib.app

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import androidx.room.Room
import androidx.sqlite.db.SupportSQLiteDatabase
import androidx.sqlite.db.SupportSQLiteOpenHelper
import androidx.sqlite.db.framework.FrameworkSQLiteOpenHelperFactory
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.CachedInvoiceRangeEntity
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.local.OutboxOperationTypes
import com.muhaasib.app.data.local.OutboxStatuses
import com.muhaasib.app.data.local.PaymentVerificationStatuses
import com.muhaasib.app.data.offline.OfflineCheckoutLinePayload
import com.muhaasib.app.data.offline.OfflineEnqueueOutcome
import com.muhaasib.app.data.offline.OfflineExpenseCreatePayload
import com.muhaasib.app.data.offline.OfflinePaymentLinePayload
import com.muhaasib.app.data.offline.OfflinePurchaseCreatePayload
import com.muhaasib.app.data.offline.OfflineSaleExchangePayload
import com.muhaasib.app.data.offline.OfflineSaleReturnPayload
import com.muhaasib.app.data.offline.OfflineSupplierPaymentPayload
import com.muhaasib.app.data.offline.OfflineSyncEngine
import com.muhaasib.app.data.offline.OfflineTransferDispatchPayload
import com.muhaasib.app.data.offline.OfflineTransferReceiptPayload
import com.muhaasib.app.data.offline.OfflineWasooliCollectionPayload
import com.muhaasib.app.data.offline.OutboxRepository
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowNetworkCapabilities
import java.math.BigDecimal
import java.util.concurrent.CopyOnWriteArrayList

@RunWith(AndroidJUnit4::class)
@Config(sdk = [34])
class OfflineBillingIssue18Tests {

    private lateinit var server: MockWebServer
    private lateinit var context: Context
    private lateinit var db: MuhaasibDatabase
    private lateinit var sessionVault: SessionVault
    private lateinit var networkMonitor: NetworkMonitor
    private lateinit var clock: FakeClockProvider
    private lateinit var outboxRepo: OutboxRepository
    private lateinit var syncEngine: OfflineSyncEngine

    @Before
    fun setUp() = runBlocking {
        server = MockWebServer()
        server.start()
        context = ApplicationProvider.getApplicationContext()
        val vault = InMemoryKeyValueVault()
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
        val apiProvider = MuhaasibApiProvider(
            sessionVault,
            MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            TokenAuthenticator(sessionVault, deviceProvider, SessionEventBus()),
        )
        clock = FakeClockProvider(currentEpochMs = 1_798_192_800_000L) // 2026-12-25 UTC
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        db.branchDao().insertAll(
            listOf(
                BranchEntity(
                    id = "branch-1",
                    code = "B01",
                    name = "Main Shop",
                    address = "Market Road",
                    phone = "9876543210",
                    locationType = "Shop",
                    maintainsCashBalance = true,
                    holdsInventory = true,
                    isActive = true,
                    lastSyncedAtEpochMs = clock.nowEpochMs(),
                ),
            ),
        )
        networkMonitor = NetworkMonitor(context)
        setOnline(false)
        outboxRepo = OutboxRepository(
            db = db,
            outboxDao = db.outboxDao(),
            provisionalInventoryDao = db.provisionalInventoryDao(),
            queueLimitCacheDao = db.queueLimitCacheDao(),
            customerDao = db.customerDao(),
            saleDao = db.saleDao(),
            branchDao = db.branchDao(),
            invoiceRangeDao = db.invoiceRangeDao(),
            apiProvider = apiProvider,
            deviceIdentityProvider = deviceProvider,
            networkMonitor = networkMonitor,
            clock = clock,
            ioDispatcher = Dispatchers.Unconfined,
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
            ioDispatcher = Dispatchers.Unconfined,
        )
    }

    @After
    fun tearDown() {
        db.close()
        server.shutdown()
    }

    private fun setOnline(online: Boolean) {
        val cm = context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
        val network = cm.activeNetwork
        val caps = ShadowNetworkCapabilities.newInstance()
        if (online) {
            shadowOf(caps).addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
            shadowOf(caps).addCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED)
        }
        shadowOf(cm).setNetworkCapabilities(network, caps)
    }

    @Test
    fun offlineCheckout_consumesPreAllocatedRangeAtomically_andExhaustsCleanly() = runBlocking {
        db.invoiceRangeDao().upsert(
            CachedInvoiceRangeEntity(
                id = "rng-1",
                branchId = "branch-1",
                deviceId = "dev-1",
                seriesKey = "FY26-27",
                branchCode = "B01",
                financialYearLabel = "26-27",
                rangeStart = 10,
                rangeEnd = 11,
                nextSeq = 10,
                status = "Active",
                allocatedAtEpochMs = clock.nowEpochMs(),
                syncedAtEpochMs = clock.nowEpochMs(),
            ),
        )

        val line = OfflineCheckoutLinePayload(productId = "p-1", productName = "Cooker", qty = BigDecimal.ONE)
        val pay = OfflinePaymentLinePayload(
            paymentMode = "DebitCard",
            amount = BigDecimal("500.00"),
            paymentReference = "RRN-1234",
            maskedPayerDetails = "**** 4242",
        )

        val first = outboxRepo.enqueueSaleCheckout(
            "branch-1", listOf(line), null, "Walk-in", BigDecimal.ZERO, listOf(pay), null, BigDecimal("500.00"),
        ) as OfflineEnqueueOutcome.Enqueued
        assertEquals("B01/26-27/000010", first.localReference)

        val second = outboxRepo.enqueueSaleCheckout(
            "branch-1", listOf(line), null, "Walk-in", BigDecimal.ZERO, listOf(pay), null, BigDecimal("500.00"),
        ) as OfflineEnqueueOutcome.Enqueued
        assertEquals("B01/26-27/000011", second.localReference)

        val updatedRange = db.invoiceRangeDao().getById("rng-1")
        assertNotNull(updatedRange)
        assertEquals("Exhausted", updatedRange!!.status)
        assertEquals(12, updatedRange.nextSeq)

        // With no active range left, falls back to clearly marked provisional prefix.
        val third = outboxRepo.enqueueSaleCheckout(
            "branch-1", listOf(line), null, "Walk-in", BigDecimal.ZERO, listOf(pay), null, BigDecimal("500.00"),
        ) as OfflineEnqueueOutcome.Enqueued
        assertTrue(third.localReference.startsWith("PROV-"))

        val storedOp = db.outboxDao().getById(first.operationId)!!
        assertEquals(PaymentVerificationStatuses.PENDING_VERIFICATION, storedOp.paymentVerificationStatus)
    }

    @Test
    fun section17_7_allOfflineCategories_enqueueAndDispatchWithOfflineHeaders() = runBlocking {
        val recordedPaths = CopyOnWriteArrayList<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path.orEmpty()
                if (request.getHeader("X-Offline-Sync") == "true") {
                    recordedPaths += path
                }
                return when {
                    path.startsWith("/api/sync/limits") -> MockResponse().setResponseCode(200).setBody("""{"effective":{}}""")
                    path.startsWith("/api/sync/invoice-ranges/allocate") -> MockResponse().setResponseCode(200)
                        .setBody("""{"id":"r1","branchId":"branch-1","deviceId":"dev-1","seriesKey":"FY26-27","branchCode":"B01","financialYearLabel":"26-27","rangeStart":1,"rangeEnd":100,"nextSeq":1,"status":"Active"}""")
                    path.startsWith("/api/purchases") -> MockResponse().setResponseCode(200).setBody("""{"purchaseId":"pur-1"}""")
                    path.startsWith("/api/expenses") -> MockResponse().setResponseCode(200).setBody("""{"id":"exp-1"}""")
                    path.startsWith("/api/wasooli/collections") -> MockResponse().setResponseCode(201).setBody("""{"collectionId":"was-1"}""")
                    path.endsWith("/refund") -> MockResponse().setResponseCode(200).setBody("")
                    path.endsWith("/exchange") -> MockResponse().setResponseCode(200).setBody("""{"exchangeId":"exc-1","replacementInvoiceNumber":"B01/26-27/000099"}""")
                    path.contains("/suppliers/") -> MockResponse().setResponseCode(200).setBody("""{"id":"sup-txn-1"}""")
                    path.endsWith("/dispatch") -> MockResponse().setResponseCode(200).setBody("""{"success":true}""")
                    path.endsWith("/receive") -> MockResponse().setResponseCode(200).setBody("""{}""")
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        outboxRepo.enqueuePurchaseCreate(
            OfflinePurchaseCreatePayload("branch-1", "p-1", BigDecimal("5"), BigDecimal("400.00")),
            "Purchase Cooker",
            "5 x 400",
        )
        outboxRepo.enqueueExpenseCreate(
            OfflineExpenseCreatePayload("branch-1", "Tea", BigDecimal("120.00"), "Misc", paymentMode = "Cash"),
        )
        outboxRepo.enqueueWasooliCollection(
            OfflineWasooliCollectionPayload("branch-1", "c-1", BigDecimal("800.00"), "UPI", reference = "UTR111"),
            "Ramesh",
        )
        outboxRepo.enqueueSaleReturn(
            OfflineSaleReturnPayload("sale-1", "branch-1", listOf("si-1"), "Defective", BigDecimal("500.00")),
            "B01/26-27/000001",
        )
        outboxRepo.enqueueSaleExchange(
            OfflineSaleExchangePayload(
                "sale-1", "branch-1", listOf("si-1"),
                listOf(OfflineCheckoutLinePayload("p-2", "Mixer", BigDecimal.ONE)),
                "Upgrade",
                settlementPayments = listOf(OfflinePaymentLinePayload("Cash", BigDecimal("300.00"))),
            ),
            "B01/26-27/000001",
        )
        outboxRepo.enqueueSupplierPayment(
            OfflineSupplierPaymentPayload("sup-1", "branch-1", amount = BigDecimal("1000.00"), paymentMode = "Cash", txnDate = "2026-12-25"),
            "Prestige Distributor",
        )
        outboxRepo.enqueueTransferDispatch(
            OfflineTransferDispatchPayload("trf-1", "branch-1"),
            "TRF-001",
        )
        outboxRepo.enqueueTransferReceipt(
            OfflineTransferReceiptPayload("trf-1", "branch-1", receivedQty = BigDecimal("4"), damagedQty = BigDecimal.ONE),
            "TRF-001",
        )

        val queuedTypes = db.outboxDao().getAll().map { it.operationType }.toSet()
        assertEquals(
            setOf(
                OutboxOperationTypes.PURCHASE_CREATE,
                OutboxOperationTypes.EXPENSE_CREATE,
                OutboxOperationTypes.WASOOLI_COLLECTION,
                OutboxOperationTypes.SALE_RETURN,
                OutboxOperationTypes.SALE_EXCHANGE,
                OutboxOperationTypes.SUPPLIER_PAYMENT,
                OutboxOperationTypes.TRANSFER_DISPATCH,
                OutboxOperationTypes.TRANSFER_RECEIPT,
            ),
            queuedTypes,
        )

        setOnline(true)
        val batch = syncEngine.syncPendingOperations(forceManual = true)
        assertEquals(8, batch.syncedCount)
        assertEquals(0, batch.failedCount)
        assertEquals(8, recordedPaths.size)
        val wasooliOp = db.outboxDao().getAll().first { it.operationType == OutboxOperationTypes.WASOOLI_COLLECTION }
        assertEquals(OutboxStatuses.SYNCED, wasooliOp.status)
        // SYNCED must NEVER clear PENDING_VERIFICATION on electronic payments.
        assertEquals(PaymentVerificationStatuses.PENDING_VERIFICATION, wasooliOp.paymentVerificationStatus)
    }

    @Test
    fun migration4To5_createsCachedInvoiceRangesTable() {
        val dbName = "mig_4_5_test.db"
        context.deleteDatabase(dbName)
        val helper = FrameworkSQLiteOpenHelperFactory().create(
            SupportSQLiteOpenHelper.Configuration.builder(context)
                .name(dbName)
                .callback(
                    object : SupportSQLiteOpenHelper.Callback(4) {
                        override fun onCreate(db: SupportSQLiteDatabase) {
                            db.execSQL("CREATE TABLE IF NOT EXISTS `cached_barcodes` (`id` TEXT NOT NULL PRIMARY KEY)")
                        }

                        override fun onUpgrade(db: SupportSQLiteDatabase, oldVersion: Int, newVersion: Int) = Unit
                    },
                )
                .build(),
        )
        val sqlite = helper.writableDatabase
        MuhaasibDatabase.MIGRATION_4_5.migrate(sqlite)
        val cursor = sqlite.query("SELECT name FROM sqlite_master WHERE type='table' AND name='cached_invoice_ranges'")
        assertTrue(cursor.moveToFirst())
        cursor.close()
        sqlite.close()
        helper.close()
        context.deleteDatabase(dbName)
    }
}
