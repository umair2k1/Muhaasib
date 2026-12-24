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
import com.muhaasib.app.api.generated.models.WarrantyRegistrationDto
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
import com.muhaasib.app.data.repository.SerialRegistrationStatuses
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.data.repository.WarrantiesRepository
import com.muhaasib.app.data.repository.WarrantyStatuses
import com.muhaasib.app.ui.navigation.AppRoutes
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.navigation.ModuleCatalog
import com.muhaasib.app.ui.navigation.ModuleId
import com.muhaasib.app.ui.theme.MuhaasibTheme
import com.muhaasib.app.ui.warranties.WarrantiesScreen
import com.muhaasib.app.ui.warranties.WarrantiesTab
import com.muhaasib.app.ui.warranties.WarrantiesUiState
import com.muhaasib.app.ui.warranties.WarrantiesViewModel
import com.muhaasib.app.ui.warranties.WarrantyEvent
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
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.atomic.AtomicInteger

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34])
class WarrantiesRepositoryAndViewModelTests {

    @get:Rule
    val composeRule = createComposeRule()

    private val testDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var db: MuhaasibDatabase
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var authRepo: AuthRepository
    private lateinit var warrantiesRepo: WarrantiesRepository
    private val createdViewModels = mutableListOf<WarrantiesViewModel>()

    private fun track(vm: WarrantiesViewModel): WarrantiesViewModel = vm.also { createdViewModels += it }

    private fun sampleWarrantyJson(
        id: String = "w-1",
        serialNumber: String? = null,
        serialStatus: String = SerialRegistrationStatuses.AWAITING_REGISTRATION,
        warrantyStatus: String = WarrantyStatuses.PENDING_SERIAL,
        requiresSerialForWarranty: Boolean = true,
        warrantyMonths: Int = 12,
        startDate: String? = null,
        endDate: String? = null,
    ): String = """
        {
          "id": "$id",
          "branchId": "branch-1",
          "branchName": "Main Shop",
          "saleId": "sale-1",
          "invoiceNumber": "INV-1001",
          "saleDate": "2026-12-20T10:15:00Z",
          "saleItemId": "si-1",
          "unitIndex": 1,
          "productId": "prod-1",
          "productName": "Prestige Mixer Grinder",
          "customerId": "cust-1",
          "customerName": "Ayesha Traders",
          "serialNumber": ${serialNumber?.let { "\"$it\"" } ?: "null"},
          "serialStatus": "$serialStatus",
          "warrantyStatus": "$warrantyStatus",
          "warrantyMonths": $warrantyMonths,
          "requiresSerialForWarranty": $requiresSerialForWarranty,
          "warrantyStartDate": ${startDate?.let { "\"$it\"" } ?: "null"},
          "warrantyEndDate": ${endDate?.let { "\"$it\"" } ?: "null"},
          "lastUpdatedAt": "2026-12-20T10:15:00Z"
        }
    """.trimIndent()

    @Before
    fun setup() {
        Dispatchers.setMain(testDispatcher)
        val context = ApplicationProvider.getApplicationContext<Context>()
        server = MockWebServer()
        server.start()
        val vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val sessionEventBus = SessionEventBus()
        val clock = FakeClockProvider()
        val cacheCoordinator = SessionCacheCoordinator()
        apiProvider = MuhaasibApiProvider(
            sessionVault,
            MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            TokenAuthenticator(sessionVault, deviceProvider, sessionEventBus),
        )
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        authRepo = AuthRepository(
            apiProvider, sessionVault, deviceProvider, db.branchDao(), db.syncMetadataDao(), db, clock, cacheCoordinator, testDispatcher,
        )
        warrantiesRepo = WarrantiesRepository(apiProvider, testDispatcher)
        runBlocking {
            db.branchDao().replaceAllWithSync(
                listOf(
                    BranchEntity(
                        id = "branch-1",
                        code = "SHP1",
                        name = "Main Shop",
                        address = null,
                        phone = null,
                        locationType = "Shop",
                        maintainsCashBalance = true,
                        holdsInventory = true,
                        isActive = true,
                        lastSyncedAtEpochMs = 1_700_000_000_000L,
                    ),
                ),
                1_700_000_000_000L,
                db.syncMetadataDao(),
            )
            sessionVault.saveNewSession(
                StoredSession(
                    accessToken = "tok",
                    refreshToken = "ref",
                    expiresAt = "2026-12-25T12:00:00Z",
                    userId = "u-1",
                    displayName = "Manager",
                    tenantId = "t-1",
                    activeBranchId = "branch-1",
                    branchIds = listOf("branch-1"),
                    allBranches = true,
                    isOwner = false,
                    permissions = listOf(BackendPermissions.INVENTORY_MANAGE),
                    deviceId = "dev-1",
                ),
            )
        }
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

    @Test
    fun moduleCatalog_exposesWarrantiesRoute() {
        val item = ModuleCatalog.all.first { it.id == ModuleId.WARRANTIES }
        assertEquals(AppRoutes.WARRANTIES, item.route)
        assertTrue(item.isAvailable)
    }

    @Test
    fun repository_callsAllFiveWarrantiesEndpoints() = runTest {
        val paths = CopyOnWriteArrayList<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                paths += "${request.method} ${request.path}"
                return when {
                    request.method == "GET" && request.path!!.startsWith("/api/warranties/missing-serials") ->
                        MockResponse().setResponseCode(200).setBody("""{"items":[${sampleWarrantyJson()}],"totalCount":1,"page":1,"pageSize":50}""")
                    request.method == "GET" && request.path!!.startsWith("/api/warranties/w-1") ->
                        MockResponse().setResponseCode(200).setBody(sampleWarrantyJson())
                    request.method == "GET" && request.path!!.startsWith("/api/warranties?") ->
                        MockResponse().setResponseCode(200).setBody("""{"items":[${sampleWarrantyJson()}],"totalCount":1,"page":1,"pageSize":50}""")
                    request.method == "POST" && request.path == "/api/warranties/w-1/attach-serial" -> {
                        assertFalse(request.getHeader("Idempotency-Key").isNullOrBlank())
                        assertTrue(request.body.readUtf8().contains("SN-9900"))
                        MockResponse().setResponseCode(200).setBody(
                            sampleWarrantyJson(
                                serialNumber = "SN-9900",
                                serialStatus = SerialRegistrationStatuses.REGISTERED,
                                warrantyStatus = WarrantyStatuses.PENDING_ACTIVATION,
                            ),
                        )
                    }
                    request.method == "POST" && request.path == "/api/warranties/w-1/activate" -> {
                        assertFalse(request.getHeader("Idempotency-Key").isNullOrBlank())
                        assertTrue(request.body.readUtf8().contains("24"))
                        MockResponse().setResponseCode(200).setBody(
                            sampleWarrantyJson(
                                serialNumber = "SN-9900",
                                serialStatus = SerialRegistrationStatuses.REGISTERED,
                                warrantyStatus = WarrantyStatuses.ACTIVE,
                                warrantyMonths = 24,
                                startDate = "2026-12-24",
                                endDate = "2028-12-24",
                            ),
                        )
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val missing = warrantiesRepo.listMissingSerials(branchId = "branch-1", search = "INV")
        assertTrue(missing is AppResult.Success)
        val list = warrantiesRepo.listWarranties(
            serialStatus = SerialRegistrationStatuses.AWAITING_REGISTRATION,
            warrantyStatus = WarrantyStatuses.PENDING_SERIAL,
            branchId = "branch-1",
            search = "Mixer",
        )
        assertTrue(list is AppResult.Success)
        val detail = warrantiesRepo.getWarrantyById("w-1")
        assertTrue(detail is AppResult.Success)
        val attached = warrantiesRepo.attachSerial("w-1", "SN-9900", activateWarranty = false, idempotencyKey = "idem-1")
        assertTrue(attached is AppResult.Success)
        assertEquals("SN-9900", (attached as AppResult.Success).value.serialNumber)
        val activated = warrantiesRepo.activateWarranty("w-1", warrantyMonthsOverride = 24, idempotencyKey = "idem-2")
        assertTrue(activated is AppResult.Success)
        assertEquals(WarrantyStatuses.ACTIVE, (activated as AppResult.Success).value.warrantyStatus)
        assertEquals(5, paths.size)
    }

    @Test
    fun viewModel_attachSerialPreservesIdempotencyKeyAcrossAmbiguousRetry() = runBlocking {
        val attempt = AtomicInteger(0)
        val keys = CopyOnWriteArrayList<String?>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when {
                request.method == "GET" && request.path!!.startsWith("/api/warranties/missing-serials") ->
                    MockResponse().setResponseCode(200).setBody("""{"items":[${sampleWarrantyJson()}],"totalCount":1,"page":1,"pageSize":50}""")
                request.method == "POST" && request.path == "/api/warranties/w-1/attach-serial" -> {
                    keys += request.getHeader("Idempotency-Key")
                    if (attempt.incrementAndGet() == 1) {
                        MockResponse().setResponseCode(503).setBody("""{"code":"unavailable","message":"Temporary outage"}""")
                    } else {
                        MockResponse().setResponseCode(200).setBody(
                            sampleWarrantyJson(
                                serialNumber = "SN-ABC-123",
                                serialStatus = SerialRegistrationStatuses.REGISTERED,
                                warrantyStatus = WarrantyStatuses.ACTIVE,
                                startDate = "2026-12-24",
                                endDate = "2027-12-24",
                            ),
                        )
                    }
                }
                else -> MockResponse().setResponseCode(404)
            }
        }

        val vm = track(WarrantiesViewModel(authRepo, warrantiesRepo))
        val eventDeferred = async(start = CoroutineStart.UNDISPATCHED) { vm.events.first() }
        try {
            val loaded = withTimeout(5_000) { vm.uiState.first { it.items.isNotEmpty() && !it.isLoading } }
            vm.openAttachSerialDialog(loaded.items.first())
            vm.updateAttachSerialDraft(serialNumber = "SN-ABC-123", activateWarranty = true)
            vm.submitAttachSerial()

            val failed = withTimeout(5_000) { vm.uiState.first { !it.isSubmitting && it.actionError != null } }
            assertTrue(failed.attachSerialDraft?.isLockedForRetry == true)
            assertNotNull(failed.attachSerialDraft?.idempotencyKey)

            // Attempting to edit while locked is ignored
            vm.updateAttachSerialDraft(serialNumber = "MUTATED", activateWarranty = false)
            assertEquals("SN-ABC-123", vm.uiState.value.attachSerialDraft?.serialNumber)

            // Retry sends identical idempotency key
            vm.submitAttachSerial()
            val done = withTimeout(5_000) { vm.uiState.first { !it.isSubmitting && it.attachSerialDraft == null } }
            assertNull(done.pendingAttachDrafts["w-1"])
            assertEquals(2, keys.size)
            assertEquals(keys[0], keys[1])
            assertEquals(WarrantyEvent.SERIAL_ATTACHED_AND_ACTIVATED, withTimeout(5_000) { eventDeferred.await() })
        } finally {
            eventDeferred.cancel()
        }
    }

    @Test
    fun viewModel_preservesPendingRetriesPerRegistrationAndSeparatesAppliedSearch() = runBlocking {
        val searchParams = CopyOnWriteArrayList<String?>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse = when {
                request.method == "GET" && request.path!!.startsWith("/api/warranties/missing-serials") -> {
                    val uri = request.requestUrl!!
                    searchParams += uri.queryParameter("search")
                    val page = uri.queryParameter("page")?.toIntOrNull() ?: 1
                    val id = if (page == 1) "w-1" else "w-2"
                    MockResponse().setResponseCode(200).setBody(
                        """{"items":[${sampleWarrantyJson(id = id)}],"totalCount":2,"page":$page,"pageSize":50}""",
                    )
                }
                request.method == "POST" && request.path == "/api/warranties/w-1/attach-serial" ->
                    MockResponse().setResponseCode(503).setBody("""{"code":"unavailable","message":"Outage"}""")
                request.method == "POST" && request.path == "/api/warranties/w-2/attach-serial" ->
                    MockResponse().setResponseCode(200).setBody(
                        sampleWarrantyJson(
                            id = "w-2",
                            serialNumber = "SN-2",
                            serialStatus = SerialRegistrationStatuses.REGISTERED,
                            warrantyStatus = WarrantyStatuses.ACTIVE,
                        ),
                    )
                else -> MockResponse().setResponseCode(404)
            }
        }

        val vm = track(WarrantiesViewModel(authRepo, warrantiesRepo))
        withTimeout(5_000) { vm.uiState.first { it.items.isNotEmpty() && !it.isLoading } }

        // Typing without pressing Search does NOT affect loadMore query
        vm.updateSearchQuery("Mixer")
        vm.loadMore()
        withTimeout(5_000) { vm.uiState.first { it.items.size == 2 && !it.isLoadingMore } }
        assertNull(searchParams.last())

        // Ambiguous failure on w-1 stays preserved when w-2 succeeds
        val w1 = vm.uiState.value.items.first { it.id == "w-1" }
        val w2 = vm.uiState.value.items.first { it.id == "w-2" }
        vm.openAttachSerialDialog(w1)
        vm.updateAttachSerialDraft(serialNumber = "SN-1", activateWarranty = true)
        vm.submitAttachSerial()
        withTimeout(5_000) { vm.uiState.first { !it.isSubmitting && it.pendingAttachDrafts.containsKey("w-1") } }
        vm.dismissAttachSerialDialog()

        vm.openAttachSerialDialog(w2)
        vm.updateAttachSerialDraft(serialNumber = "SN-2", activateWarranty = true)
        vm.submitAttachSerial()
        withTimeout(5_000) { vm.uiState.first { !it.isSubmitting && it.attachSerialDraft == null } }
        assertTrue(vm.uiState.value.pendingAttachDrafts.containsKey("w-1"))

        // Branch scope toggle clears stale items immediately
        vm.setBranchScoped(false)
        assertTrue(vm.uiState.value.items.isEmpty())
    }

    @Test
    fun viewModel_blocksActivateWithoutRequiredSerialAndValidatesInputs() = runBlocking {
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse =
                MockResponse().setResponseCode(200).setBody("""{"items":[${sampleWarrantyJson()}],"totalCount":1,"page":1,"pageSize":50}""")
        }

        val vm = track(WarrantiesViewModel(authRepo, warrantiesRepo))
        val loaded = withTimeout(5_000) { vm.uiState.first { it.items.isNotEmpty() && !it.isLoading } }
        val item = loaded.items.first()

        // Blank and NUL serial rejected
        vm.openAttachSerialDialog(item)
        vm.updateAttachSerialDraft(serialNumber = "   ")
        vm.submitAttachSerial()
        assertEquals("validation_error", vm.uiState.value.actionError?.code)

        vm.updateAttachSerialDraft(serialNumber = "BAD\u0000SERIAL")
        vm.submitAttachSerial()
        assertEquals("validation_error", vm.uiState.value.actionError?.code)
        vm.dismissAttachSerialDialog()

        // Activate blocked when serial required and missing
        vm.openActivateWarrantyDialog(item)
        vm.submitActivateWarranty()
        assertEquals("serial_required_for_warranty", vm.uiState.value.actionError?.code)

        // Switching to ALL tab calls /api/warranties
        vm.selectTab(WarrantiesTab.ALL)
        val allTab = withTimeout(5_000) { vm.uiState.first { it.activeTab == WarrantiesTab.ALL && !it.isLoading } }
        assertEquals(1, allTab.items.size)
    }

    @Test
    fun warrantiesScreen_rendersMissingSerialsAndErrorCopyButton() {
        var clickedItem: WarrantyRegistrationDto? = null
        val dto = WarrantyRegistrationDto(
            id = "w-1",
            branchId = "branch-1",
            branchName = "Main Shop",
            saleId = "sale-1",
            invoiceNumber = "INV-1001",
            unitIndex = 1,
            productId = "p-1",
            productName = "Bajaj Induction Cooktop",
            customerName = "Raza Kitchens",
            serialStatus = SerialRegistrationStatuses.AWAITING_REGISTRATION,
            warrantyStatus = WarrantyStatuses.PENDING_SERIAL,
            requiresSerialForWarranty = true,
        )
        composeRule.setContent {
            MuhaasibTheme {
                WarrantiesScreen(
                    state = WarrantiesUiState(
                        canManageInventory = true,
                        items = listOf(dto),
                        totalCount = 1,
                        missingSerialsTotalCount = 1,
                        listError = ApiError(code = "server_error", message = "Could not refresh warranties."),
                    ),
                    onSelectTab = {},
                    onSetBranchScoped = {},
                    onSearchQueryChanged = {},
                    onApplySearch = {},
                    onSelectSerialStatus = {},
                    onSelectWarrantyStatus = {},
                    onRefresh = {},
                    onLoadMore = {},
                    onOpenDetail = { clickedItem = it },
                    onCloseDetail = {},
                    onOpenAttachSerial = {},
                    onUpdateAttachSerial = { _, _ -> },
                    onDismissAttachSerial = {},
                    onDiscardAttachRetry = {},
                    onSubmitAttachSerial = {},
                    onOpenActivateWarranty = {},
                    onUpdateActivateWarranty = {},
                    onDismissActivateWarranty = {},
                    onDiscardActivateRetry = {},
                    onSubmitActivateWarranty = {},
                    onDismissListError = {},
                    onDismissDetailError = {},
                    onDismissActionError = {},
                )
            }
        }
        composeRule.onNodeWithText("Bajaj Induction Cooktop").assertIsDisplayed().performClick()
        assertEquals("w-1", clickedItem?.id)
        composeRule.onNodeWithText("Copy details").assertIsDisplayed()
        composeRule.onNodeWithText("Attach Serial").assertIsDisplayed()
        composeRule.onNodeWithText("Invoice INV-1001 • Unit #1 • Main Shop").assertIsDisplayed()
    }
}
