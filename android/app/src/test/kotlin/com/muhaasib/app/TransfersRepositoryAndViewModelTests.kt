package com.muhaasib.app

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import org.robolectric.Shadows.shadowOf
import org.robolectric.shadows.ShadowNetworkCapabilities
import androidx.compose.ui.test.performClick
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.api.generated.models.InventoryTransferDetailDto
import com.muhaasib.app.api.generated.models.InventoryTransferDto
import com.muhaasib.app.api.generated.models.ReceiveTransferRequest
import com.muhaasib.app.api.generated.models.TransferImeiDto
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
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.BarcodeRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.data.repository.TransferDirections
import com.muhaasib.app.data.repository.TransferStatuses
import com.muhaasib.app.data.repository.TransfersRepository
import com.muhaasib.app.data.repository.parseTransferImeis
import com.muhaasib.app.ui.navigation.AppRoutes
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.navigation.ModuleCatalog
import com.muhaasib.app.ui.navigation.ModuleId
import com.muhaasib.app.ui.theme.MuhaasibTheme
import com.muhaasib.app.ui.transfers.CreateTransferDraft
import com.muhaasib.app.ui.transfers.ImeiOutcome
import com.muhaasib.app.ui.transfers.ReceiveTransferDraft
import com.muhaasib.app.ui.transfers.TransfersScreen
import com.muhaasib.app.ui.transfers.TransfersUiState
import com.muhaasib.app.ui.transfers.TransfersViewModel
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import kotlinx.coroutines.withTimeout
import kotlinx.coroutines.withTimeoutOrNull
import androidx.lifecycle.viewModelScope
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
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.atomic.AtomicInteger

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class TransfersRepositoryAndViewModelTests {

    @get:Rule
    val composeRule = createComposeRule()

    private val testDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var vault: InMemoryKeyValueVault
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var db: MuhaasibDatabase
    private lateinit var clock: FakeClockProvider
    private lateinit var cacheCoordinator: SessionCacheCoordinator
    private lateinit var authRepo: AuthRepository
    private lateinit var transfersRepo: TransfersRepository
    private lateinit var catalogueRepo: CatalogueAndInventoryRepository
    private lateinit var barcodeRepo: BarcodeRepository
    private lateinit var networkMonitor: NetworkMonitor
    private val createdViewModels = mutableListOf<TransfersViewModel>()

    private suspend fun awaitState(
        vm: TransfersViewModel,
        predicate: (TransfersUiState) -> Boolean,
    ): TransfersUiState {
        return withTimeout(5_000) {
            vm.uiState.first { predicate(it) }
        }
    }

    @Before
    fun setUp() {
        Dispatchers.setMain(testDispatcher)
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
        networkMonitor = NetworkMonitor(context)
        val cm = context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
        cm.activeNetwork?.let { active ->
            val caps = ShadowNetworkCapabilities.newInstance()
            shadowOf(caps).addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
            shadowOf(caps).addCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED)
            networkMonitor.networkCallback.onCapabilitiesChanged(active, caps)
        }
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
            testDispatcher,
        )
        transfersRepo = TransfersRepository(apiProvider, testDispatcher)
        catalogueRepo = CatalogueAndInventoryRepository(
            apiProvider,
            db.productDao(),
            db.inventoryDao(),
            db.syncMetadataDao(),
            clock,
            cacheCoordinator,
            testDispatcher,
        )
        barcodeRepo = BarcodeRepository(
            apiProvider,
            db.barcodeCacheDao(),
            db.inventoryDao(),
            db.productDao(),
            db.syncMetadataDao(),
            clock,
            cacheCoordinator,
            testDispatcher,
        )
    }

    @After
    fun tearDown() {
        val jobs = createdViewModels.mapNotNull { it.viewModelScope.coroutineContext[Job] }
        jobs.forEach { it.cancel() }
        runBlocking { withTimeoutOrNull(2_000) { jobs.forEach { it.join() } } }
        createdViewModels.clear()
        db.close()
        server.shutdown()
        Dispatchers.resetMain()
    }

    private fun seedSession(
        isOwner: Boolean = true,
        permissions: List<String> = listOf(BackendPermissions.INVENTORY_MANAGE),
        activeBranchId: String = "branch-godown",
    ) {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok",
                refreshToken = "t1.r",
                expiresAt = "2026-12-24T12:00:00Z",
                userId = "u-1",
                displayName = "Owner",
                tenantId = "t-1",
                allBranches = isOwner,
                branchIds = listOf("branch-godown", "branch-shop1"),
                permissions = permissions,
                isOwner = isOwner,
                deviceId = "dev-1",
                activeBranchId = activeBranchId,
            ),
        )
    }

    private suspend fun seedBranchesAndProducts() {
        db.branchDao().replaceAllWithSync(
            listOf(
                BranchEntity("branch-godown", "GDN", "Central Godown", null, null, "Godown", false, true, true, 1L),
                BranchEntity("branch-shop1", "SH1", "Main Shop", null, null, "Shop", true, true, true, 1L),
                BranchEntity("branch-office", "OFF", "Head Office", null, null, "Office", false, false, true, 1L),
            ),
            1L,
            db.syncMetadataDao(),
        )
        db.productDao().replaceAllWithSync(
            listOf(
                ProductCacheEntity("prod-1", "Pressure Cooker", "Kitchen", BigDecimal("1500.00"), BigDecimal("1000.00"), BigDecimal("18.00"), true, "7615", null, true, 1L),
            ),
            1L,
            db.syncMetadataDao(),
        )
    }

    @Test
    fun moduleCatalog_transfersIsWiredToTransfersRoute() {
        val item = ModuleCatalog.all.first { it.id == ModuleId.TRANSFERS }
        assertEquals(AppRoutes.TRANSFERS, item.route)
        assertNull(item.waveBadgeRes)
        assertTrue(item.isAvailable)
    }

    @Test
    fun parseTransferImeis_trimsSplitsAndDeduplicates() {
        val parsed = parseTransferImeis(" 111 , 222\n111\r\n333; , 444 ")
        assertEquals(listOf("111", "222", "333", "444"), parsed)
        assertEquals(emptyList<String>(), parseTransferImeis("   \n , ; "))
    }

    @Test
    fun repository_wiresAllSevenGeneratedEndpointsWithIdempotencyAndBranchHeaders() = runTest(testDispatcher) {
        seedSession()

        // 1. GET /api/inventory/transfers
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"items":[{"id":"trf-1","fromBranchId":"branch-godown","toBranchId":"branch-shop1","productId":"prod-1","productName":"Cooker","qty":5,"status":"Draft","createdAt":"2026-12-24T10:00:00Z","receivedQty":0,"damagedQty":0,"shortQty":0,"remainingInTransitQty":0,"unitCost":1000.00}],"totalCount":1,"page":1,"pageSize":50}""",
            ),
        )
        val listRes = transfersRepo.listTransfers(
            status = TransferStatuses.DRAFT,
            direction = TransferDirections.OUTGOING,
            branchId = "branch-godown",
        )
        assertTrue(listRes is AppResult.Success)
        assertEquals(1, (listRes as AppResult.Success).value.items?.size)
        val listReq = server.takeRequest()
        assertEquals("GET", listReq.method)
        assertEquals("/api/inventory/transfers?status=Draft&direction=outgoing&branchId=branch-godown&page=1&pageSize=50", listReq.path)
        assertEquals("branch-godown", listReq.getHeader("X-Branch-Id"))

        // 2. GET /api/inventory/transfers/pending
        server.enqueue(MockResponse().setResponseCode(200).setBody("""[]"""))
        val pendingRes = transfersRepo.getPendingTransfers(branchId = "branch-shop1")
        assertTrue(pendingRes is AppResult.Success)
        val pendingReq = server.takeRequest()
        assertEquals("/api/inventory/transfers/pending", pendingReq.path)
        assertEquals("branch-shop1", pendingReq.getHeader("X-Branch-Id"))

        // 3. POST /api/inventory/transfers
        server.enqueue(MockResponse().setResponseCode(201).setBody("""{"id":"trf-new"}"""))
        val createRes = transfersRepo.createTransfer(
            toBranchId = "branch-shop1",
            productId = "prod-1",
            qty = BigDecimal("2"),
            imeiStrings = listOf("IMEI-1", "IMEI-2"),
            dispatchImmediately = false,
            sourceBranchId = "branch-godown",
            idempotencyKey = "idem-create-1",
        )
        assertTrue(createRes is AppResult.Success)
        assertEquals("trf-new", (createRes as AppResult.Success).value.id)
        val createReq = server.takeRequest()
        assertEquals("POST", createReq.method)
        assertEquals("/api/inventory/transfers", createReq.path)
        assertEquals("idem-create-1", createReq.getHeader("Idempotency-Key"))
        assertEquals("branch-godown", createReq.getHeader("X-Branch-Id"))
        assertTrue(createReq.body.readUtf8().contains(""""dispatchImmediately":false"""))

        // 4. POST /api/inventory/transfers/{id}/dispatch
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"success":true}"""))
        val dispatchRes = transfersRepo.dispatchTransfer("trf-new", "branch-godown", "idem-dispatch-1")
        assertTrue(dispatchRes is AppResult.Success)
        val dispatchReq = server.takeRequest()
        assertEquals("/api/inventory/transfers/trf-new/dispatch", dispatchReq.path)
        assertEquals("idem-dispatch-1", dispatchReq.getHeader("Idempotency-Key"))

        // 5. GET /api/inventory/transfers/{id}
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"id":"trf-new","fromBranchId":"branch-godown","toBranchId":"branch-shop1","productId":"prod-1","productName":"Cooker","qty":2,"receivedQty":0,"damagedQty":0,"shortQty":0,"remainingInTransitQty":2,"unitCost":1000.00,"status":"Pending","createdBy":"u-1","createdAt":"2026-12-24T10:00:00Z","receipts":[],"discrepancies":[],"imeis":[{"id":"i-1","imei":"IMEI-1","status":"InTransit"},{"id":"i-2","imei":"IMEI-2","status":"InTransit"}]}""",
            ),
        )
        val detailRes = transfersRepo.getTransferById("trf-new", branchId = "branch-shop1")
        assertTrue(detailRes is AppResult.Success)
        assertEquals(2, (detailRes as AppResult.Success).value.imeis?.size)
        server.takeRequest()

        // 6. POST /api/inventory/transfers/{id}/receive
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"success":true,"transferId":"trf-new","receiptId":"rec-1","status":"PartiallyReceived","receivedQty":1,"damagedQty":0,"shortQty":0,"remainingInTransitQty":1}""",
            ),
        )
        val receiveRes = transfersRepo.receiveTransfer(
            transferId = "trf-new",
            destinationBranchId = "branch-shop1",
            request = ReceiveTransferRequest(receivedQty = BigDecimal("1"), receivedImeiStrings = listOf("IMEI-1")),
            idempotencyKey = "idem-receive-1",
        )
        assertTrue(receiveRes is AppResult.Success)
        assertEquals("PartiallyReceived", (receiveRes as AppResult.Success).value.status)
        val receiveReq = server.takeRequest()
        assertEquals("/api/inventory/transfers/trf-new/receive", receiveReq.path)
        assertEquals("idem-receive-1", receiveReq.getHeader("Idempotency-Key"))
        assertEquals("branch-shop1", receiveReq.getHeader("X-Branch-Id"))

        // 7. POST /api/inventory/transfers/{id}/close-discrepancy
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"success":true,"transferId":"trf-new","receiptId":null,"status":"ClosedWithDiscrepancy","receivedQty":1,"damagedQty":0,"shortQty":1,"remainingInTransitQty":0}""",
            ),
        )
        val closeRes = transfersRepo.closeDiscrepancy("trf-new", "branch-shop1", "Lost in transit", "idem-close-1")
        assertTrue(closeRes is AppResult.Success)
        assertEquals("ClosedWithDiscrepancy", (closeRes as AppResult.Success).value.status)
        val closeReq = server.takeRequest()
        assertEquals("/api/inventory/transfers/trf-new/close-discrepancy", closeReq.path)
        assertEquals("idem-close-1", closeReq.getHeader("Idempotency-Key"))
    }

    @Test
    fun viewModel_filtersExcludesNonInventoryLocationsAndPreservesRetryKeyOn500() = runBlocking {
        seedSession(activeBranchId = "branch-godown")
        seedBranchesAndProducts()

        val capturedCreateKeys = CopyOnWriteArrayList<String?>()
        val createCalls = AtomicInteger(0)
        val capturedListPaths = CopyOnWriteArrayList<String>()

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path.orEmpty()
                return when {
                    request.method == "GET" && path.startsWith("/api/inventory/transfers?") -> {
                        capturedListPaths.add(path)
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"trf-1","fromBranchId":"branch-godown","toBranchId":"branch-shop1","productId":"prod-1","productName":"Pressure Cooker","qty":2,"status":"Pending","createdAt":"2026-12-24T10:00:00Z","receivedQty":0,"damagedQty":0,"shortQty":0,"remainingInTransitQty":2,"unitCost":1000.00}],"totalCount":1,"page":1,"pageSize":50}""",
                        )
                    }
                    request.method == "POST" && path == "/api/inventory/transfers" -> {
                        capturedCreateKeys.add(request.getHeader("Idempotency-Key"))
                        if (createCalls.incrementAndGet() == 1) {
                            MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Temporary failure"}""")
                        } else {
                            MockResponse().setResponseCode(201).setBody("""{"id":"trf-2"}""")
                        }
                    }
                    request.method == "GET" && path == "/api/inventory/transfers/trf-2" -> {
                        MockResponse().setResponseCode(200).setBody(
                            """{"id":"trf-2","fromBranchId":"branch-godown","toBranchId":"branch-shop1","productId":"prod-1","productName":"Pressure Cooker","qty":2,"receivedQty":0,"damagedQty":0,"shortQty":0,"remainingInTransitQty":2,"unitCost":1000.00,"status":"Pending","createdBy":"u-1","createdAt":"2026-12-24T10:00:00Z","receipts":[],"discrepancies":[],"imeis":[]}""",
                        )
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = TransfersViewModel(authRepo, transfersRepo, catalogueRepo, barcodeRepo, networkMonitor)
        createdViewModels += vm
        val loadedState = awaitState(vm) {
            it.activeBranch?.id == "branch-godown" && it.branches.size == 3 && !it.isLoading && it.transfers.isNotEmpty()
        }

        // Non-inventory Office and active Godown are excluded from available destinations
        val destIds = loadedState.availableDestinations.map { it.id }
        assertEquals(listOf("branch-shop1"), destIds)

        // Status & direction filter changes hit backend with canonical query params
        capturedListPaths.clear()
        vm.selectStatusFilter(TransferStatuses.PENDING)
        awaitState(vm) { !it.isLoading && it.statusFilter == TransferStatuses.PENDING }
        assertTrue(
            "Expected status=Pending in $capturedListPaths",
            capturedListPaths.any { it.contains("status=Pending") },
        )

        capturedListPaths.clear()
        vm.selectDirectionFilter(TransferDirections.OUTGOING)
        awaitState(vm) { !it.isLoading && it.directionFilter == TransferDirections.OUTGOING }
        assertTrue(
            "Expected direction=outgoing in $capturedListPaths",
            capturedListPaths.any { it.contains("direction=outgoing") },
        )

        // Create transfer -> 500 locks draft & preserves idempotency key for retry
        vm.openCreateDialog()
        vm.updateCreateDraft {
            it.copy(productId = "prod-1", productName = "Pressure Cooker", qtyText = "2")
        }
        vm.submitCreateTransfer()
        awaitState(vm) { !it.isSubmitting && it.actionError != null }

        assertTrue(vm.uiState.value.createDraft?.isLockedForRetry == true)
        assertNotNull(vm.uiState.value.actionError)
        assertEquals(1, capturedCreateKeys.size)
        val firstKey = capturedCreateKeys.first()
        assertNotNull(firstKey)

        // Retry sends exact SAME Idempotency-Key and succeeds
        vm.submitCreateTransfer()
        awaitState(vm) { it.createDraft == null && it.selectedTransfer?.id == "trf-2" }
        assertEquals(2, capturedCreateKeys.size)
        assertEquals(firstKey, capturedCreateKeys[1])
        assertNull(vm.uiState.value.createDraft)
        assertEquals("trf-2", vm.uiState.value.selectedTransfer?.id)
    }

    @Test
    fun viewModel_serializedReceiveRequiresReasonAndMapsImeiOutcomes() = runBlocking {
        seedSession(activeBranchId = "branch-shop1")
        seedBranchesAndProducts()

        var receiveBody = ""
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path.orEmpty()
                return when {
                    request.method == "GET" && path.startsWith("/api/inventory/transfers?") ->
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.method == "GET" && path == "/api/inventory/transfers/trf-ser" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"id":"trf-ser","fromBranchId":"branch-godown","toBranchId":"branch-shop1","productId":"prod-1","productName":"Phone","qty":2,"receivedQty":0,"damagedQty":0,"shortQty":0,"remainingInTransitQty":2,"unitCost":10000.00,"status":"Pending","createdBy":"u-1","createdAt":"2026-12-24T10:00:00Z","receipts":[],"discrepancies":[],"imeis":[{"id":"i1","imei":"IMEI-111","status":"InTransit","isReceivableOnTransfer":true},{"id":"i2","imei":"IMEI-222","status":"InTransit","isReceivableOnTransfer":true},{"id":"i3","imei":"IMEI-REDISPATCHED","status":"InTransit","isReceivableOnTransfer":false}]}""",
                        )
                    request.method == "POST" && path == "/api/inventory/transfers/trf-ser/receive" -> {
                        receiveBody = request.body.readUtf8()
                        MockResponse().setResponseCode(200).setBody(
                            """{"success":true,"transferId":"trf-ser","receiptId":"rec-1","status":"ClosedWithDiscrepancy","receivedQty":1,"damagedQty":1,"shortQty":0,"remainingInTransitQty":0}""",
                        )
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = TransfersViewModel(authRepo, transfersRepo, catalogueRepo, barcodeRepo, networkMonitor)
        createdViewModels += vm
        awaitState(vm) { it.activeBranch?.id == "branch-shop1" }
        vm.openDetail("trf-ser")
        awaitState(vm) { it.selectedTransfer?.id == "trf-ser" }

        vm.openReceiveDialog(prefillFull = false)
        // Only transfer-scoped receivable IMEIs appear; re-dispatched live InTransit IMEI is excluded
        assertEquals(listOf("IMEI-111", "IMEI-222"), vm.uiState.value.receiveDraft?.inTransitImeis)
        vm.scanImeiForReceive("imei-111")
        vm.setReceiveImeiOutcome("IMEI-222", ImeiOutcome.DAMAGED)

        // Missing discrepancy reason blocked client-side before hitting server
        vm.submitReceiveTransfer()
        assertEquals("discrepancy_reason_required", vm.uiState.value.actionError?.code)
        assertEquals("", receiveBody)

        // Supply reason -> posts exact IMEI arrays
        vm.updateReceiveDraft { it.copy(discrepancyReason = "Cracked screen in box") }
        vm.submitReceiveTransfer()
        awaitState(vm) { !it.isSubmitting && it.receiveDraft == null }
        assertTrue(receiveBody.contains(""""receivedImeiStrings":["IMEI-111"]"""))
        assertTrue(receiveBody.contains(""""damagedImeiStrings":["IMEI-222"]"""))
        assertTrue(receiveBody.contains(""""discrepancyReason":"Cracked screen in box""""))
        assertNull(vm.uiState.value.receiveDraft)
    }

    @Test
    fun transfersScreen_showsErrorBannerWithCopyDetailsAndListItem() {
        val sampleTransfer = InventoryTransferDto(
            id = "trf-ui-1",
            fromBranchId = "branch-godown",
            toBranchId = "branch-shop1",
            productId = "prod-1",
            productName = "Pressure Cooker",
            qty = BigDecimal("4"),
            status = TransferStatuses.PENDING,
            createdAt = OffsetDateTime.parse("2026-12-24T10:00:00Z"),
            remainingInTransitQty = BigDecimal("4"),
            unitCost = BigDecimal("1000.00"),
        )
        var clickedId: String? = null
        val state = TransfersUiState(
            canManageInventory = true,
            activeBranch = BranchEntity("branch-shop1", "SH1", "Main Shop", null, null, "Shop", true, true, true, 1L),
            branches = listOf(
                BranchEntity("branch-godown", "GDN", "Central Godown", null, null, "Godown", false, true, true, 1L),
                BranchEntity("branch-shop1", "SH1", "Main Shop", null, null, "Shop", true, true, true, 1L),
            ),
            transfers = listOf(sampleTransfer),
            totalCount = 1,
            listError = com.muhaasib.app.core.network.ApiError(
                code = "network_unavailable",
                message = "Unable to reach server.",
                isNetworkError = true,
            ),
        )

        composeRule.setContent {
            MuhaasibTheme {
                TransfersScreen(
                    state = state,
                    onSelectStatusFilter = {},
                    onSelectDirectionFilter = {},
                    onSetBranchScoped = {},
                    onRefresh = {},
                    onLoadMore = {},
                    onOpenDetail = { clickedId = it },
                    onCloseDetail = {},
                    onOpenCreateDialog = {},
                    onUpdateCreateDraft = {},
                    onDismissCreateDialog = {},
                    onDiscardCreateRetry = {},
                    onSubmitCreate = {},
                    onScanBarcodeForCreateProduct = {},
                    onAppendImeiToCreateDraft = {},
                    onSyncProducts = {},
                    onDispatchSelected = {},
                    onOpenReceiveDialog = {},
                    onUpdateReceiveDraft = {},
                    onSetReceiveImeiOutcome = { _, _ -> },
                    onScanImeiForReceive = {},
                    onPrefillReceiveFull = {},
                    onDismissReceiveDialog = {},
                    onDiscardReceiveRetry = {},
                    onSubmitReceive = {},
                    onOpenCloseDiscrepancyDialog = {},
                    onUpdateCloseDiscrepancyReason = {},
                    onDismissCloseDiscrepancyDialog = {},
                    onDiscardCloseDiscrepancyRetry = {},
                    onSubmitCloseDiscrepancy = {},
                    onDismissListError = {},
                    onDismissDetailError = {},
                    onDismissActionError = {},
                )
            }
        }

        composeRule.onNodeWithText("Copy details").assertIsDisplayed()
        composeRule.onNodeWithText("Pressure Cooker").assertIsDisplayed().performClick()
        assertEquals("trf-ui-1", clickedId)
    }

    @Test
    fun transfersScreen_hidesControlsWhenPermissionMissing() {
        composeRule.setContent {
            MuhaasibTheme {
                TransfersScreen(
                    state = TransfersUiState(canManageInventory = false),
                    onSelectStatusFilter = {},
                    onSelectDirectionFilter = {},
                    onSetBranchScoped = {},
                    onRefresh = {},
                    onLoadMore = {},
                    onOpenDetail = {},
                    onCloseDetail = {},
                    onOpenCreateDialog = {},
                    onUpdateCreateDraft = {},
                    onDismissCreateDialog = {},
                    onDiscardCreateRetry = {},
                    onSubmitCreate = {},
                    onScanBarcodeForCreateProduct = {},
                    onAppendImeiToCreateDraft = {},
                    onSyncProducts = {},
                    onDispatchSelected = {},
                    onOpenReceiveDialog = {},
                    onUpdateReceiveDraft = {},
                    onSetReceiveImeiOutcome = { _, _ -> },
                    onScanImeiForReceive = {},
                    onPrefillReceiveFull = {},
                    onDismissReceiveDialog = {},
                    onDiscardReceiveRetry = {},
                    onSubmitReceive = {},
                    onOpenCloseDiscrepancyDialog = {},
                    onUpdateCloseDiscrepancyReason = {},
                    onDismissCloseDiscrepancyDialog = {},
                    onDiscardCloseDiscrepancyRetry = {},
                    onSubmitCloseDiscrepancy = {},
                    onDismissListError = {},
                    onDismissDetailError = {},
                    onDismissActionError = {},
                )
            }
        }
        composeRule.onNodeWithText("You need inventory:manage permission to manage stock transfers.").assertIsDisplayed()
    }

    @Test
    fun viewModel_resetsPaginationOnFilterChange_andPreservesRetryDraftAcrossDismiss() = runBlocking {
        seedSession(activeBranchId = "branch-godown")
        seedBranchesAndProducts()

        val createKeys = CopyOnWriteArrayList<String?>()
        val createBodies = CopyOnWriteArrayList<String>()
        val createAttempts = AtomicInteger(0)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path.orEmpty()
                return when {
                    request.method == "GET" && path.contains("status=Pending") ->
                        MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Boom"}""")
                    request.method == "GET" && path.startsWith("/api/inventory/transfers?") ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"trf-p1","fromBranchId":"branch-godown","toBranchId":"branch-shop1","productId":"prod-1","productName":"Cooker","qty":1,"status":"Draft","createdAt":"2026-12-24T10:00:00Z","receivedQty":0,"damagedQty":0,"shortQty":0,"remainingInTransitQty":0,"unitCost":1000.00}],"totalCount":2,"page":1,"pageSize":1}""",
                        )
                    request.method == "POST" && path == "/api/inventory/transfers" -> {
                        createKeys.add(request.getHeader("Idempotency-Key"))
                        createBodies.add(request.body.readUtf8())
                        if (createAttempts.incrementAndGet() == 1) {
                            MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Lost response"}""")
                        } else {
                            MockResponse().setResponseCode(201).setBody("""{"id":"trf-recovered"}""")
                        }
                    }
                    request.method == "GET" && path == "/api/inventory/transfers/trf-recovered" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"id":"trf-recovered","fromBranchId":"branch-godown","toBranchId":"branch-shop1","productId":"prod-1","productName":"Cooker","qty":2,"receivedQty":0,"damagedQty":0,"shortQty":0,"remainingInTransitQty":2,"unitCost":1000.00,"status":"Pending","createdBy":"u-1","createdAt":"2026-12-24T10:00:00Z","receipts":[],"discrepancies":[],"imeis":[]}""",
                        )
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = TransfersViewModel(authRepo, transfersRepo, catalogueRepo, barcodeRepo, networkMonitor)
        createdViewModels += vm
        awaitState(vm) { it.hasLoadedCurrentQuery && it.transfers.size == 1 && it.hasMore }

        // Switching filter clears stale results and blocks loadMore after page-1 failure
        vm.selectStatusFilter(TransferStatuses.PENDING)
        awaitState(vm) { !it.isLoading && it.listError != null }
        assertTrue(vm.uiState.value.transfers.isEmpty())
        assertFalse(vm.uiState.value.hasLoadedCurrentQuery)
        assertFalse(vm.uiState.value.hasMore)
        vm.loadMore()
        assertFalse(vm.uiState.value.isLoadingMore)

        // Create fails ambiguously -> dismissing dialog preserves locked retry draft & key
        vm.openCreateDialog()
        vm.updateCreateDraft { it.copy(productId = "prod-1", productName = "Cooker", qtyText = "2") }
        vm.submitCreateTransfer()
        awaitState(vm) { !it.isSubmitting && it.actionError != null }
        val originalKey = createKeys.first()
        assertTrue(vm.uiState.value.createDraft?.isLockedForRetry == true)

        vm.dismissCreateDialog()
        assertNull(vm.uiState.value.createDraft)
        assertTrue(vm.uiState.value.hasPendingCreateRetry)

        // Reopen restores exact frozen draft; editing is blocked; retry sends same key & body
        vm.openCreateDialog()
        assertEquals(originalKey, vm.uiState.value.createDraft?.idempotencyKey)
        vm.updateCreateDraft { it.copy(qtyText = "9") }
        assertEquals("2", vm.uiState.value.createDraft?.qtyText)

        vm.submitCreateTransfer()
        awaitState(vm) { !it.isSubmitting && it.createDraft == null && !it.hasPendingCreateRetry }
        assertEquals(originalKey, createKeys[1])
        assertEquals(createBodies[0], createBodies[1])
    }

    @Test
    fun viewModel_ignoresStaleBarcodeLookup_andPreservesReceiveRetryAcrossCloseDetail() = runBlocking {
        seedSession(activeBranchId = "branch-shop1")
        seedBranchesAndProducts()

        val barcodeLookupStarted = java.util.concurrent.CountDownLatch(1)
        val barcodeLookupRelease = java.util.concurrent.CountDownLatch(1)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path.orEmpty()
                return when {
                    request.method == "GET" && path.startsWith("/api/inventory/transfers?") ->
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.method == "GET" && path.contains("/barcode") -> {
                        barcodeLookupStarted.countDown()
                        barcodeLookupRelease.await(5, java.util.concurrent.TimeUnit.SECONDS)
                        MockResponse().setResponseCode(200).setBody(
                            """[{"productId":"prod-stale","productVariantId":null,"productName":"Stale Item","sku":"OLD"}]""",
                        )
                    }
                    request.method == "GET" && path == "/api/inventory/transfers/trf-r1" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"id":"trf-r1","fromBranchId":"branch-godown","toBranchId":"branch-shop1","productId":"prod-1","productName":"Cooker","qty":3,"receivedQty":0,"damagedQty":0,"shortQty":0,"remainingInTransitQty":3,"unitCost":1000.00,"status":"Pending","createdBy":"u-1","createdAt":"2026-12-24T10:00:00Z","receipts":[],"discrepancies":[],"imeis":[]}""",
                        )
                    request.method == "POST" && path == "/api/inventory/transfers/trf-r1/receive" ->
                        MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Timeout"}""")
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = TransfersViewModel(authRepo, transfersRepo, catalogueRepo, barcodeRepo, networkMonitor)
        createdViewModels += vm
        awaitState(vm) { it.activeBranch?.id == "branch-shop1" && it.isOnline }

        // 1. Stale barcode lookup does not overwrite a newer product selection
        vm.openCreateDialog()
        vm.scanBarcodeForCreateProduct("890123")
        assertTrue(barcodeLookupStarted.await(5, java.util.concurrent.TimeUnit.SECONDS))
        vm.updateCreateDraft { it.copy(productId = "prod-new", productName = "Fresh Selection", productSearch = "Fresh Selection") }
        barcodeLookupRelease.countDown()
        kotlinx.coroutines.delay(100)
        assertEquals("prod-new", vm.uiState.value.createDraft?.productId)
        assertEquals("Fresh Selection", vm.uiState.value.createDraft?.productName)
        vm.dismissCreateDialog()

        // 2. Receive ambiguous 500 -> closeDetail preserves locked retry draft & key
        vm.openDetail("trf-r1")
        awaitState(vm) { it.selectedTransfer?.id == "trf-r1" }
        vm.openReceiveDialog(prefillFull = true)
        vm.submitReceiveTransfer()
        awaitState(vm) { !it.isSubmitting && it.actionError != null }
        val recvKey = vm.uiState.value.receiveDraft?.idempotencyKey
        assertNotNull(recvKey)

        vm.closeDetail()
        assertNull(vm.uiState.value.selectedTransfer)
        assertTrue(vm.uiState.value.hasPendingReceiveRetry("trf-r1"))

        vm.openDetail("trf-r1")
        awaitState(vm) { it.selectedTransfer?.id == "trf-r1" }
        vm.openReceiveDialog(prefillFull = false)
        assertEquals(recvKey, vm.uiState.value.receiveDraft?.idempotencyKey)
        assertEquals("3", vm.uiState.value.receiveDraft?.receivedQtyText)
    }

    @Test
    fun receiveTransferSheet_rendersBigDecimalQuantitiesWithoutFormatCrash() {
        val state = TransfersUiState(
            canManageInventory = true,
            activeBranch = BranchEntity("branch-shop1", "SH1", "Main Shop", null, null, "Shop", true, true, true, 1L),
            branches = listOf(
                BranchEntity("branch-godown", "GDN", "Central Godown", null, null, "Godown", false, true, true, 1L),
                BranchEntity("branch-shop1", "SH1", "Main Shop", null, null, "Shop", true, true, true, 1L),
            ),
            receiveDraft = ReceiveTransferDraft(
                transferId = "trf-fmt-1",
                destinationBranchId = "branch-shop1",
                remainingInTransitQty = BigDecimal("1.000"),
                isSerialized = false,
                inTransitImeis = emptyList(),
                receivedQtyText = "1",
            ),
        )

        composeRule.setContent {
            MuhaasibTheme {
                TransfersScreen(
                    state = state,
                    onSelectStatusFilter = {},
                    onSelectDirectionFilter = {},
                    onSetBranchScoped = {},
                    onRefresh = {},
                    onLoadMore = {},
                    onOpenDetail = {},
                    onCloseDetail = {},
                    onOpenCreateDialog = {},
                    onUpdateCreateDraft = {},
                    onDismissCreateDialog = {},
                    onDiscardCreateRetry = {},
                    onSubmitCreate = {},
                    onScanBarcodeForCreateProduct = {},
                    onAppendImeiToCreateDraft = {},
                    onSyncProducts = {},
                    onDispatchSelected = {},
                    onOpenReceiveDialog = {},
                    onUpdateReceiveDraft = {},
                    onSetReceiveImeiOutcome = { _, _ -> },
                    onScanImeiForReceive = {},
                    onPrefillReceiveFull = {},
                    onDismissReceiveDialog = {},
                    onDiscardReceiveRetry = {},
                    onSubmitReceive = {},
                    onOpenCloseDiscrepancyDialog = {},
                    onUpdateCloseDiscrepancyReason = {},
                    onDismissCloseDiscrepancyDialog = {},
                    onDiscardCloseDiscrepancyRetry = {},
                    onSubmitCloseDiscrepancy = {},
                    onDismissListError = {},
                    onDismissDetailError = {},
                    onDismissActionError = {},
                )
            }
        }

        composeRule.onNodeWithText("Remaining in transit: 1").assertIsDisplayed()
        composeRule.onNodeWithText("Processing: 1 of 1").assertIsDisplayed()
    }

    @Test
    fun createTransferSheet_comparesImeiCountNumericallyAndFormatsMismatchWithoutCrash() {
        val mismatchState = TransfersUiState(
            canManageInventory = true,
            activeBranch = BranchEntity("branch-godown", "GDN", "Central Godown", null, null, "Godown", false, true, true, 1L),
            branches = listOf(
                BranchEntity("branch-godown", "GDN", "Central Godown", null, null, "Godown", false, true, true, 1L),
                BranchEntity("branch-shop1", "SH1", "Main Shop", null, null, "Shop", true, true, true, 1L),
            ),
            createDraft = CreateTransferDraft(
                sourceBranchId = "branch-godown",
                toBranchId = "branch-shop1",
                qtyText = "2",
                imeiText = "IMEI-1",
            ),
        )

        composeRule.setContent {
            MuhaasibTheme {
                TransfersScreen(
                    state = mismatchState,
                    onSelectStatusFilter = {},
                    onSelectDirectionFilter = {},
                    onSetBranchScoped = {},
                    onRefresh = {},
                    onLoadMore = {},
                    onOpenDetail = {},
                    onCloseDetail = {},
                    onOpenCreateDialog = {},
                    onUpdateCreateDraft = {},
                    onDismissCreateDialog = {},
                    onDiscardCreateRetry = {},
                    onSubmitCreate = {},
                    onScanBarcodeForCreateProduct = {},
                    onAppendImeiToCreateDraft = {},
                    onSyncProducts = {},
                    onDispatchSelected = {},
                    onOpenReceiveDialog = {},
                    onUpdateReceiveDraft = {},
                    onSetReceiveImeiOutcome = { _, _ -> },
                    onScanImeiForReceive = {},
                    onPrefillReceiveFull = {},
                    onDismissReceiveDialog = {},
                    onDiscardReceiveRetry = {},
                    onSubmitReceive = {},
                    onOpenCloseDiscrepancyDialog = {},
                    onUpdateCloseDiscrepancyReason = {},
                    onDismissCloseDiscrepancyDialog = {},
                    onDiscardCloseDiscrepancyRetry = {},
                    onSubmitCloseDiscrepancy = {},
                    onDismissListError = {},
                    onDismissDetailError = {},
                    onDismissActionError = {},
                )
            }
        }

        composeRule.onNodeWithText("Provide exactly 2 IMEI(s) or leave blank for non-serialized stock.").assertIsDisplayed()
    }

    @Test
    fun createTransferSheet_hidesImeiMismatchWhenCountMatchesBigDecimalQty() {
        val matchingState = TransfersUiState(
            canManageInventory = true,
            activeBranch = BranchEntity("branch-godown", "GDN", "Central Godown", null, null, "Godown", false, true, true, 1L),
            branches = listOf(
                BranchEntity("branch-godown", "GDN", "Central Godown", null, null, "Godown", false, true, true, 1L),
                BranchEntity("branch-shop1", "SH1", "Main Shop", null, null, "Shop", true, true, true, 1L),
            ),
            createDraft = CreateTransferDraft(
                sourceBranchId = "branch-godown",
                toBranchId = "branch-shop1",
                qtyText = "2.000",
                imeiText = "IMEI-1\nIMEI-2",
            ),
        )

        composeRule.setContent {
            MuhaasibTheme {
                TransfersScreen(
                    state = matchingState,
                    onSelectStatusFilter = {},
                    onSelectDirectionFilter = {},
                    onSetBranchScoped = {},
                    onRefresh = {},
                    onLoadMore = {},
                    onOpenDetail = {},
                    onCloseDetail = {},
                    onOpenCreateDialog = {},
                    onUpdateCreateDraft = {},
                    onDismissCreateDialog = {},
                    onDiscardCreateRetry = {},
                    onSubmitCreate = {},
                    onScanBarcodeForCreateProduct = {},
                    onAppendImeiToCreateDraft = {},
                    onSyncProducts = {},
                    onDispatchSelected = {},
                    onOpenReceiveDialog = {},
                    onUpdateReceiveDraft = {},
                    onSetReceiveImeiOutcome = { _, _ -> },
                    onScanImeiForReceive = {},
                    onPrefillReceiveFull = {},
                    onDismissReceiveDialog = {},
                    onDiscardReceiveRetry = {},
                    onSubmitReceive = {},
                    onOpenCloseDiscrepancyDialog = {},
                    onUpdateCloseDiscrepancyReason = {},
                    onDismissCloseDiscrepancyDialog = {},
                    onDiscardCloseDiscrepancyRetry = {},
                    onSubmitCloseDiscrepancy = {},
                    onDismissListError = {},
                    onDismissDetailError = {},
                    onDismissActionError = {},
                )
            }
        }

        assertEquals(
            0,
            composeRule.onAllNodes(
                androidx.compose.ui.test.hasText("IMEI(s)", substring = true),
            ).fetchSemanticsNodes().size,
        )
    }

    @Test
    fun receiveTransferSheet_openPrefillFullStripsTrailingZerosFromScaledRemainingQty() = runBlocking {
        seedSession(activeBranchId = "branch-shop1")
        seedBranchesAndProducts()

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path.orEmpty()
                return when {
                    request.method == "GET" && path.startsWith("/api/inventory/transfers?") ->
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.method == "GET" && path == "/api/inventory/transfers/trf-scale" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"id":"trf-scale","fromBranchId":"branch-godown","toBranchId":"branch-shop1","productId":"prod-1","productName":"Cooker","qty":1.000,"receivedQty":0.000,"damagedQty":0.000,"shortQty":0.000,"remainingInTransitQty":1.000,"unitCost":1000.00,"status":"Pending","createdBy":"u-1","createdAt":"2026-12-24T10:00:00Z","receipts":[],"discrepancies":[],"imeis":[]}""",
                        )
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = TransfersViewModel(authRepo, transfersRepo, catalogueRepo, barcodeRepo, networkMonitor)
        createdViewModels += vm
        awaitState(vm) { it.activeBranch?.id == "branch-shop1" && it.isOnline }

        vm.openDetail("trf-scale")
        awaitState(vm) { it.selectedTransfer?.id == "trf-scale" }
        vm.openReceiveDialog(prefillFull = true)
        assertEquals("1", vm.uiState.value.receiveDraft?.receivedQtyText)
        vm.prefillReceiveFull()
        assertEquals("1", vm.uiState.value.receiveDraft?.receivedQtyText)
    }

    @Test
    fun transfersFormatStrings_useStringSpecifiersAcrossAllLocales() {
        val context = ApplicationProvider.getApplicationContext<Context>()
        listOf("en", "hi", "ur", "hi-Latn").forEach { tag ->
            val config = android.content.res.Configuration(context.resources.configuration).apply {
                setLocale(java.util.Locale.forLanguageTag(tag))
            }
            val res = context.createConfigurationContext(config).resources
            val processed = res.getString(R.string.transfers_processed_total_label, "1", "2")
            assertTrue("Expected formatted processed label for $tag, got: $processed", processed.contains("1") && processed.contains("2"))
            val mismatch = res.getString(R.string.transfers_imeis_count_mismatch, "2")
            assertTrue("Expected formatted mismatch label for $tag, got: $mismatch", mismatch.contains("2"))
        }
    }
}
