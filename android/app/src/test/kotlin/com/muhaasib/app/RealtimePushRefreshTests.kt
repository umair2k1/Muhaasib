package com.muhaasib.app

import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.RealtimeConnectionState
import com.muhaasib.app.core.network.RealtimeRefreshClient
import com.muhaasib.app.core.network.RealtimeStreamEvent
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.SseEventParser
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.offline.OfflineSyncEngine
import com.muhaasib.app.data.offline.OfflineSyncScheduler
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.data.realtime.RealtimeSyncCoordinator
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.PosAndSalesRepository
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.withTimeout
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowNetworkCapabilities
import java.io.BufferedReader
import java.io.StringReader
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(RobolectricTestRunner::class)
class RealtimePushRefreshTests {

    private lateinit var server: MockWebServer
    private lateinit var db: MuhaasibDatabase
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var networkMonitor: NetworkMonitor
    private lateinit var clock: FakeClockProvider
    private lateinit var cacheCoordinator: SessionCacheCoordinator
    private lateinit var deviceProvider: DeviceIdentityProvider
    private lateinit var context: Context

    @Before
    fun setUp() {
        server = MockWebServer()
        server.start()
        context = ApplicationProvider.getApplicationContext()
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        val kv = InMemoryKeyValueVault()
        sessionVault = SessionVault(kv)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        deviceProvider = DeviceIdentityProvider(sessionVault)
        val headersInterceptor = MuhaasibHeadersInterceptor(sessionVault, deviceProvider)
        val eventBus = SessionEventBus()
        val tokenAuth = TokenAuthenticator(sessionVault, deviceProvider, eventBus)
        apiProvider = MuhaasibApiProvider(sessionVault, headersInterceptor, tokenAuth)
        networkMonitor = NetworkMonitor(context)
        setOnline(true)
        clock = FakeClockProvider()
        cacheCoordinator = SessionCacheCoordinator()
    }

    private fun setOnline(online: Boolean) {
        val cm = context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
        val active = cm.activeNetwork ?: return
        val caps = ShadowNetworkCapabilities.newInstance()
        if (online) {
            shadowOf(caps).addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
        }
        networkMonitor.networkCallback.onCapabilitiesChanged(active, caps)
    }

    private fun createCoordinator(
        ioDispatcher: kotlinx.coroutines.CoroutineDispatcher = kotlinx.coroutines.Dispatchers.IO,
    ): RealtimeSyncCoordinator {
        val authRepo = AuthRepository(apiProvider, sessionVault, deviceProvider, db.branchDao(), db.syncMetadataDao(), db, clock, cacheCoordinator, ioDispatcher)
        val catalogueRepo = CatalogueAndInventoryRepository(apiProvider, db.productDao(), db.inventoryDao(), db.syncMetadataDao(), clock, cacheCoordinator, ioDispatcher)
        val customerRepo = CustomerRepository(apiProvider, db.customerDao(), db.syncMetadataDao(), clock, cacheCoordinator, ioDispatcher)
        val salesRepo = PosAndSalesRepository(apiProvider, db.saleDao(), db.syncMetadataDao(), clock, cacheCoordinator, ioDispatcher)
        val outboxRepo = OutboxRepository(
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
            ioDispatcher = ioDispatcher,
        )
        val syncEngine = OfflineSyncEngine(
            db, db.outboxDao(), db.provisionalInventoryDao(), db.customerDao(), db.saleDao(),
            outboxRepo, apiProvider, networkMonitor, clock, ioDispatcher,
        )
        val scheduler = OfflineSyncScheduler(context, networkMonitor, syncEngine)
        val client = RealtimeRefreshClient(apiProvider, ioDispatcher)
        return RealtimeSyncCoordinator(
            authRepository = authRepo,
            catalogueRepository = catalogueRepo,
            customerRepository = customerRepo,
            posAndSalesRepository = salesRepo,
            networkMonitor = networkMonitor,
            offlineSyncScheduler = scheduler,
            realtimeClient = client,
            ioDispatcher = ioDispatcher,
        )
    }

    @After
    fun tearDown() {
        db.close()
        server.shutdown()
    }

    private fun seedSession(branchId: String = "branch-1"): Long {
        val session = StoredSession(
            accessToken = "jwt-token-test",
            refreshToken = "refresh-token-test",
            expiresAt = "2030-01-01T00:00:00Z",
            userId = "user-1",
            displayName = "Test Worker",
            tenantId = "tenant-1",
            allBranches = true,
            branchIds = listOf(branchId),
            permissions = listOf("pos:checkout"),
            isOwner = false,
            deviceId = sessionVault.getOrCreateDeviceId(),
            activeBranchId = branchId,
            serverBaseUrl = server.url("/").toString().trimEnd('/'),
        )
        return requireNotNull(sessionVault.saveNewSession(session))
    }

    @Test
    fun sseEventParser_parsesKeepalivesMultilineDataAndAllEventTypes() {
        val raw = buildString {
            append(": keepalive\n\n")
            append("id: 10\n")
            append("event: connected\n")
            append("data: {\"eventId\":\"10\",\"type\":\"connected\",\"scopes\":[],\"resyncRequired\":true}\n\n")
            append("id: 11\n")
            append("event: refresh\n")
            append("data: {\"eventId\":\"11\",\"type\":\"refresh\",\n")
            append("data: \"scopes\":[\"inventory\",\"sales\"],\"branchId\":\"branch-1\"}\n\n")
            append("id: 12\n")
            append("event: resync\n")
            append("data: {\"eventId\":\"12\",\"type\":\"resync\",\"scopes\":[\"all\"],\"resyncRequired\":true}\n\n")
        }

        val events = mutableListOf<RealtimeStreamEvent>()
        SseEventParser.parseFrames(BufferedReader(StringReader(raw))) { frame ->
            SseEventParser.decodeStreamEvent(frame)?.let(events::add)
        }

        assertEquals(3, events.size)
        assertEquals(RealtimeStreamEvent.Connected("10", resyncRequired = true), events[0])
        assertEquals(
            RealtimeStreamEvent.Refresh("11", setOf("inventory", "sales"), "branch-1"),
            events[1],
        )
        assertEquals(RealtimeStreamEvent.Resync("12"), events[2])
    }

    @Test
    fun sseEventParser_ignoresMalformedJsonAndEmptyRefreshScopes() {
        val raw = buildString {
            append("id: 1\n")
            append("event: refresh\n")
            append("data: {not-valid-json\n\n")
            append("id: 2\n")
            append("event: refresh\n")
            append("data: {\"eventId\":\"2\",\"type\":\"refresh\",\"scopes\":[]}\n\n")
            append("id: 3\n")
            append("event: unknown\n")
            append("data: {\"eventId\":\"3\",\"type\":\"unknown\",\"scopes\":[\"sales\"]}\n\n")
        }

        val events = mutableListOf<RealtimeStreamEvent>()
        SseEventParser.parseFrames(BufferedReader(StringReader(raw))) { frame ->
            SseEventParser.decodeStreamEvent(frame)?.let(events::add)
        }

        assertTrue(events.isEmpty())
    }

    @Test
    fun backoff_growsExponentiallyWithJitterAndCapsAtMax() {
        assertEquals(1_000L, RealtimeRefreshClient.computeBackoffMs(1) { 0L })
        assertEquals(2_000L, RealtimeRefreshClient.computeBackoffMs(2) { 0L })
        assertEquals(4_000L, RealtimeRefreshClient.computeBackoffMs(3) { 0L })
        assertEquals(8_000L, RealtimeRefreshClient.computeBackoffMs(4) { 0L })
        assertEquals(16_000L, RealtimeRefreshClient.computeBackoffMs(5) { 0L })
        assertEquals(30_000L, RealtimeRefreshClient.computeBackoffMs(6) { 0L })
        assertEquals(30_000L, RealtimeRefreshClient.computeBackoffMs(20) { 10_000L })
        assertEquals(1_250L, RealtimeRefreshClient.computeBackoffMs(1) { 250L })
    }

    @Test
    fun realtimeClient_sendsAuthDeviceAndLastEventId_andEmitsDisplayTriggerEvents() = runTest {
        val gen = seedSession()
        val requestCount = AtomicInteger(0)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val n = requestCount.incrementAndGet()
                return if (n == 1) {
                    MockResponse()
                        .setResponseCode(200)
                        .setHeader("Content-Type", "text/event-stream; charset=utf-8")
                        .setBody(
                            "id: 7\n" +
                                "event: connected\n" +
                                "data: {\"eventId\":\"7\",\"type\":\"connected\",\"scopes\":[],\"resyncRequired\":true}\n\n" +
                                "id: 8\n" +
                                "event: refresh\n" +
                                "data: {\"eventId\":\"8\",\"type\":\"refresh\",\"scopes\":[\"inventory\",\"customers\"],\"branchId\":\"branch-1\",\"availableQty\":999}\n\n",
                        )
                } else {
                    MockResponse()
                        .setResponseCode(401)
                        .setBody("{\"code\":\"unauthenticated\"}")
                }
            }
        }

        val client = RealtimeRefreshClient(apiProvider)
        val received = mutableListOf<RealtimeStreamEvent>()
        val collectJob = launch {
            client.events.collect { received.add(it) }
        }

        client.runSubscriptionLoop(gen)
        runCurrent()
        collectJob.cancel()

        assertEquals(2, received.size)
        assertEquals(RealtimeStreamEvent.Connected("7", resyncRequired = true), received[0])
        assertEquals(RealtimeStreamEvent.Refresh("8", setOf("inventory", "customers"), "branch-1"), received[1])

        val firstReq = server.takeRequest(2, TimeUnit.SECONDS)
        assertNotNull(firstReq)
        assertEquals("/api/realtime/events", firstReq!!.path)
        assertEquals("Bearer jwt-token-test", firstReq.getHeader("Authorization"))
        assertEquals(sessionVault.getOrCreateDeviceId(), firstReq.getHeader("X-Device-Id"))
        assertEquals("text/event-stream", firstReq.getHeader("Accept"))
        assertNull(firstReq.getHeader("Last-Event-ID"))

        val secondReq = server.takeRequest(2, TimeUnit.SECONDS)
        assertNotNull(secondReq)
        assertEquals("8", secondReq!!.getHeader("Last-Event-ID"))
        assertEquals(RealtimeConnectionState.DISCONNECTED, client.connectionState.value)
    }

    @Test
    fun realtimeClient_fallsBackToPolling_on404AndResetsCursorOnGenerationChange() = runBlocking {
        val gen1 = seedSession()
        val requestCount = AtomicInteger(0)
        val receivedLastEventIds = java.util.concurrent.ConcurrentLinkedQueue<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                receivedLastEventIds.add(request.getHeader("Last-Event-ID").orEmpty())
                return when (requestCount.incrementAndGet()) {
                    1 -> MockResponse()
                        .setResponseCode(200)
                        .setHeader("Content-Type", "text/event-stream; charset=utf-8")
                        .setBody("id: hub1:5\nevent: connected\ndata: {\"eventId\":\"hub1:5\",\"type\":\"connected\",\"scopes\":[],\"resyncRequired\":false}\n\n")
                    else -> MockResponse().setResponseCode(404).setBody("Not Found")
                }
            }
        }

        val client = RealtimeRefreshClient(apiProvider)
        val loop1 = launch { client.runSubscriptionLoop(gen1) }
        withTimeout(3_000L) {
            client.connectionState.first { it == RealtimeConnectionState.POLLING_FALLBACK }
        }
        assertEquals("hub1:5", client.currentCursorForTest())
        assertEquals(RealtimeConnectionState.POLLING_FALLBACK, client.connectionState.value)

        // Start a brand-new session generation; cursor must reset so the next request has no Last-Event-ID.
        loop1.cancel()
        val gen2 = seedSession()
        val loop2 = launch { client.runSubscriptionLoop(gen2) }
        withTimeout(3_000L) {
            while (requestCount.get() < 3) {
                kotlinx.coroutines.delay(25L)
            }
        }
        loop2.cancel()
        withTimeout(3_000L) {
            client.connectionState.first { it == RealtimeConnectionState.DISCONNECTED }
        }
        assertEquals("", receivedLastEventIds.last())
        assertNull(client.currentCursorForTest())
    }

    @Test
    fun realtimeCoordinator_connectedEventTriggersAuthoritativeRefetch_andCatalogRefreshesInventory() = runBlocking {
        seedSession(branchId = "branch-1")
        val branchesCalls = AtomicInteger(0)
        val productsCalls = AtomicInteger(0)
        val inventoryCalls = AtomicInteger(0)
        val customersCalls = AtomicInteger(0)
        val salesCalls = AtomicInteger(0)
        val sseDelivered = java.util.concurrent.atomic.AtomicBoolean(false)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    path == "/api/realtime/events" -> {
                        if (sseDelivered.compareAndSet(false, true)) {
                            MockResponse()
                                .setResponseCode(200)
                                .setHeader("Content-Type", "text/event-stream; charset=utf-8")
                                .setBody("id: hub1:1\nevent: connected\ndata: {\"eventId\":\"hub1:1\",\"type\":\"connected\",\"scopes\":[],\"resyncRequired\":false}\n\n")
                        } else {
                            MockResponse().setResponseCode(404).setBody("Not Found")
                        }
                    }
                    path == "/api/branches" -> {
                        branchesCalls.incrementAndGet()
                        MockResponse().setResponseCode(200).setHeader("Content-Type", "application/json")
                            .setBody("[{\"id\":\"branch-1\",\"code\":\"S01\",\"name\":\"Main Shop\",\"isActive\":true,\"holdsInventory\":true}]")
                    }
                    path == "/api/products" -> {
                        productsCalls.incrementAndGet()
                        MockResponse().setResponseCode(200).setHeader("Content-Type", "application/json")
                            .setBody("{\"items\":[],\"totalCount\":0,\"page\":1,\"pageSize\":100}")
                    }
                    path == "/api/inventory" -> {
                        inventoryCalls.incrementAndGet()
                        MockResponse().setResponseCode(200).setHeader("Content-Type", "application/json")
                            .setBody("{\"items\":[],\"totalCount\":0,\"page\":1,\"pageSize\":100}")
                    }
                    path == "/api/customers" -> {
                        customersCalls.incrementAndGet()
                        MockResponse().setResponseCode(200).setHeader("Content-Type", "application/json")
                            .setBody("{\"items\":[],\"totalCount\":0,\"page\":1,\"pageSize\":100}")
                    }
                    path == "/api/sales" -> {
                        salesCalls.incrementAndGet()
                        MockResponse().setResponseCode(200).setHeader("Content-Type", "application/json")
                            .setBody("{\"items\":[],\"totalCount\":0,\"page\":1,\"pageSize\":100}")
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val coordinator = createCoordinator().apply {
            debounceWindowMs = 20L
        }
        val scope = kotlinx.coroutines.CoroutineScope(
            kotlinx.coroutines.SupervisorJob() + kotlinx.coroutines.Dispatchers.Default,
        )
        try {
            coordinator.startWithScope(scope)
            withTimeout(5_000L) {
                while (salesCalls.get() < 1) {
                    kotlinx.coroutines.delay(25L)
                }
            }
            assertEquals(1, branchesCalls.get())
            assertEquals(1, productsCalls.get())
            assertEquals(1, inventoryCalls.get())
            assertEquals(1, customersCalls.get())
            assertEquals(1, salesCalls.get())

            // A catalog hint must refresh BOTH products and the active branch inventory projection (POS prices).
            val failedCatalog = coordinator.executeAuthoritativeRefresh(setOf("catalog"))
            assertTrue(failedCatalog.isEmpty())
            assertEquals(1, branchesCalls.get())
            assertEquals(2, productsCalls.get())
            assertEquals(2, inventoryCalls.get())
            assertEquals(1, customersCalls.get())
            assertEquals(1, salesCalls.get())

            // Background cleanup must stop an active CONNECTING / CONNECTED / POLLING_FALLBACK stream.
            withTimeout(3_000L) {
                coordinator.connectionState.first { it != RealtimeConnectionState.DISCONNECTED }
            }
            coordinator.onAppBackground()
            withTimeout(3_000L) {
                coordinator.connectionState.first { it == RealtimeConnectionState.DISCONNECTED }
            }
            assertEquals(RealtimeConnectionState.DISCONNECTED, coordinator.connectionState.value)
        } finally {
            coordinator.onAppBackground()
            scope.coroutineContext[kotlinx.coroutines.Job]?.cancel()
        }
    }

    @Test
    fun realtimeCoordinator_retriesOnlyFailedScopesWithBackoff() = runBlocking {
        seedSession(branchId = "branch-1")
        val inventoryCalls = AtomicInteger(0)
        val customersCalls = AtomicInteger(0)
        val salesCalls = AtomicInteger(0)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                return when (request.requestUrl?.encodedPath.orEmpty()) {
                    "/api/realtime/events" -> MockResponse().setResponseCode(404)
                    "/api/inventory" -> {
                        if (inventoryCalls.incrementAndGet() == 1) {
                            MockResponse().setResponseCode(503).setBody("{\"code\":\"unavailable\"}")
                        } else {
                            MockResponse().setResponseCode(200).setHeader("Content-Type", "application/json")
                                .setBody("{\"items\":[],\"totalCount\":0,\"page\":1,\"pageSize\":100}")
                        }
                    }
                    "/api/customers" -> {
                        customersCalls.incrementAndGet()
                        MockResponse().setResponseCode(200).setHeader("Content-Type", "application/json")
                            .setBody("{\"items\":[],\"totalCount\":0,\"page\":1,\"pageSize\":100}")
                    }
                    "/api/sales" -> {
                        salesCalls.incrementAndGet()
                        MockResponse().setResponseCode(200).setHeader("Content-Type", "application/json")
                            .setBody("{\"items\":[],\"totalCount\":0,\"page\":1,\"pageSize\":100}")
                    }
                    else -> MockResponse().setResponseCode(200).setHeader("Content-Type", "application/json")
                        .setBody("{\"items\":[],\"totalCount\":0,\"page\":1,\"pageSize\":100}")
                }
            }
        }

        val coordinator = createCoordinator().apply {
            debounceWindowMs = 20L
            retryBaseBackoffMs = 40L
        }
        val scope = kotlinx.coroutines.CoroutineScope(
            kotlinx.coroutines.SupervisorJob() + kotlinx.coroutines.Dispatchers.Default,
        )
        try {
            coordinator.startWithScope(scope)
            coordinator.enqueueRefresh(setOf("sales"))
            withTimeout(5_000L) {
                while (inventoryCalls.get() < 2) {
                    kotlinx.coroutines.delay(25L)
                }
            }
            kotlinx.coroutines.delay(150L)
            assertEquals("Only failed inventory scope should retry", 2, inventoryCalls.get())
            assertEquals("Succeeded customers scope must not repeat", 1, customersCalls.get())
            assertEquals("Succeeded sales scope must not repeat", 1, salesCalls.get())
        } finally {
            coordinator.onAppBackground()
            scope.coroutineContext[kotlinx.coroutines.Job]?.cancel()
        }
    }

    @Test
    fun realtimeCoordinator_debouncesBurstRefreshes_intoSingleAuthoritativeFetch() = runBlocking {
        seedSession(branchId = "branch-1")
        val inventoryCalls = AtomicInteger(0)

        val recordedPaths = java.util.concurrent.ConcurrentLinkedQueue<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                recordedPaths.add(path)
                if (path == "/api/realtime/events") {
                    return MockResponse().setResponseCode(404).setBody("Not Found")
                }
                if (path == "/api/inventory") {
                    inventoryCalls.incrementAndGet()
                }
                return MockResponse().setResponseCode(200).setHeader("Content-Type", "application/json")
                    .setBody("{\"items\":[],\"totalCount\":0,\"page\":1,\"pageSize\":100}")
            }
        }

        val coordinator = createCoordinator().apply {
            debounceWindowMs = 150L
        }
        val scope = kotlinx.coroutines.CoroutineScope(
            kotlinx.coroutines.SupervisorJob() + kotlinx.coroutines.Dispatchers.Default,
        )
        try {
            coordinator.startWithScope(scope)
            kotlinx.coroutines.delay(50L)
            coordinator.enqueueRefresh(setOf("inventory"))
            coordinator.enqueueRefresh(setOf("inventory"))
            coordinator.enqueueRefresh(setOf("inventory"))
            assertEquals(0, inventoryCalls.get())

            var elapsed = 0L
            while (inventoryCalls.get() < 1 && elapsed < 5_000L) {
                kotlinx.coroutines.delay(25L)
                elapsed += 25L
            }
            assertTrue("Expected /api/inventory call; saw paths=$recordedPaths", inventoryCalls.get() >= 1)
            kotlinx.coroutines.delay(250L)
            assertEquals("Expected 3 bursts to coalesce into 1 call; saw paths=$recordedPaths", 1, inventoryCalls.get())
        } finally {
            coordinator.onAppBackground()
            scope.coroutineContext[kotlinx.coroutines.Job]?.cancel()
        }
    }

    @Test
    fun realtimeCoordinator_forwardsSuppliersOnlyScopeToUiWithoutRepositorySync() = runBlocking {
        seedSession(branchId = "branch-1")
        val coordinator = createCoordinator()
        val signal = async(kotlinx.coroutines.Dispatchers.Default, start = CoroutineStart.UNDISPATCHED) {
            withTimeout(3_000L) { coordinator.refreshSignals.first() }
        }
        val failed = coordinator.executeAuthoritativeRefresh(setOf("suppliers"))
        assertTrue(failed.isEmpty())
        assertEquals(setOf("suppliers"), signal.await())
        assertEquals(0, server.requestCount)
    }
}
