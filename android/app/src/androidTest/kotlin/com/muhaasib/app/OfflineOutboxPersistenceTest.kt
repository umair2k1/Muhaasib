package com.muhaasib.app

import android.content.Context
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.AndroidKeyStoreWrappingManager
import com.muhaasib.app.core.security.DatabaseKeyManager
import com.muhaasib.app.core.security.EncryptedPrefsKeyValueVault
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.local.OutboxStatuses
import com.muhaasib.app.data.offline.OfflineCheckoutLinePayload
import com.muhaasib.app.data.offline.OfflineEnqueueOutcome
import com.muhaasib.app.data.offline.OfflinePaymentLinePayload
import com.muhaasib.app.data.offline.OfflineSyncEngine
import com.muhaasib.app.data.offline.OutboxRepository
import kotlinx.coroutines.runBlocking
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import java.math.BigDecimal

@RunWith(AndroidJUnit4::class)
class OfflineOutboxPersistenceTest {

    private val dbName = "disposable_offline_outbox_verify.db"

    @After
    fun cleanup() {
        val context = ApplicationProvider.getApplicationContext<Context>()
        context.deleteDatabase(dbName)
    }

    @Test
    fun killAndReopenMidQueue_preservesQueuedOperations_andSyncsOnNextLaunch() = runBlocking {
        val context = ApplicationProvider.getApplicationContext<Context>()
        context.deleteDatabase(dbName)

        val server = MockWebServer()
        server.start()
        try {
            val vault = EncryptedPrefsKeyValueVault(context)
            val keyManager = DatabaseKeyManager(vault, AndroidKeyStoreWrappingManager())
            val sessionVault = SessionVault(vault)
            sessionVault.setServerBaseUrl(server.url("/").toString())
            sessionVault.saveNewSession(
                StoredSession(
                    accessToken = "tok-inst",
                    refreshToken = "ref-inst",
                    expiresAt = "2026-12-30T00:00:00Z",
                    userId = "u-inst",
                    displayName = "Owner",
                    tenantId = "t-inst",
                    allBranches = true,
                    branchIds = listOf("b-inst"),
                    permissions = listOf("pos:checkout"),
                    isOwner = true,
                    deviceId = "dev-inst",
                    activeBranchId = "b-inst",
                ),
            )

            val clock = object : ClockProvider {
                override fun nowEpochMs(): Long = 1_765_872_000_000L
                override fun elapsedRealtimeMs(): Long = 1_765_872_000_000L
            }
            val deviceProvider = DeviceIdentityProvider(sessionVault)
            val apiProvider = MuhaasibApiProvider(
                sessionVault,
                MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
                TokenAuthenticator(sessionVault, deviceProvider, SessionEventBus()),
            )
            val networkMonitor = NetworkMonitor(context)

            // Phase 1: App session before kill — enqueue sale and mark SYNCING mid-flight
            val db1 = MuhaasibDatabase.createEncrypted(context, keyManager, dbName) {
                System.loadLibrary("sqlcipher")
            }
            val opId: String
            try {
                db1.branchDao().insertAll(
                    listOf(BranchEntity("b-inst", "B01", "Shop 1", null, null, "Shop", true, true, true, clock.nowEpochMs())),
                )
                val outbox1 = OutboxRepository(
                    db1, db1.outboxDao(), db1.provisionalInventoryDao(), db1.queueLimitCacheDao(),
                    db1.customerDao(), db1.saleDao(), db1.branchDao(), apiProvider, deviceProvider, networkMonitor, clock,
                )
                val enq = outbox1.enqueueSaleCheckout(
                    branchId = "b-inst",
                    lines = listOf(OfflineCheckoutLinePayload("p-inst", "Item 1", 1)),
                    customerId = null,
                    walkInCustomerName = "Walk-in",
                    invoiceDiscount = BigDecimal.ZERO,
                    payments = listOf(OfflinePaymentLinePayload("Cash", BigDecimal("500.00"))),
                    description = null,
                    estimatedGrandTotal = BigDecimal("500.00"),
                ) as OfflineEnqueueOutcome.Enqueued
                opId = enq.operationId
                // Simulate app killed while SYNCING
                db1.outboxDao().claimForSync(opId, listOf(OutboxStatuses.PENDING_SYNC), clock.nowEpochMs())
            } finally {
                db1.close()
            }

            // Phase 2: Next launch — reopen encrypted DB, verify op is intact, sync completes
            server.dispatcher = object : Dispatcher() {
                override fun dispatch(request: RecordedRequest): MockResponse {
                    val path = request.path.orEmpty()
                    return when {
                        path.startsWith("/api/sync/limits") -> MockResponse().setResponseCode(200).setBody("""{"effectiveScope":"Default","effectiveRule":{}}""")
                        path == "/api/pos/checkout" -> MockResponse().setResponseCode(201).setBody(
                            """{"saleId":"srv-sale-inst","invoiceNumber":"B01/26-27/000001","grandTotal":500.00,"amountPaid":500.00,"balance":0.00,"saleDate":"2026-12-17T00:00:00Z"}""",
                        )
                        else -> MockResponse().setResponseCode(404)
                    }
                }
            }

            val db2 = MuhaasibDatabase.createEncrypted(context, keyManager, dbName) {
                System.loadLibrary("sqlcipher")
            }
            try {
                val persisted = db2.outboxDao().getById(opId)
                assertTrue(persisted != null)
                assertEquals(OutboxStatuses.SYNCING, persisted?.status)

                val outbox2 = OutboxRepository(
                    db2, db2.outboxDao(), db2.provisionalInventoryDao(), db2.queueLimitCacheDao(),
                    db2.customerDao(), db2.saleDao(), db2.branchDao(), apiProvider, deviceProvider, networkMonitor, clock,
                )
                val engine2 = OfflineSyncEngine(
                    db2, db2.outboxDao(), db2.provisionalInventoryDao(), db2.customerDao(), db2.saleDao(),
                    outbox2, apiProvider, networkMonitor, clock,
                )
                val res = engine2.syncPendingOperations(forceManual = true)
                assertEquals(1, res.syncedCount)
                assertEquals(OutboxStatuses.SYNCED, db2.outboxDao().getById(opId)?.status)
                assertEquals("srv-sale-inst", db2.outboxDao().getById(opId)?.serverEntityId)
            } finally {
                db2.close()
            }
        } finally {
            server.shutdown()
        }
    }
}
