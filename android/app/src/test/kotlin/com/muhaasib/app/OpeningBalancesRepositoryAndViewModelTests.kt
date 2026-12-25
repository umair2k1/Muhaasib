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
import com.muhaasib.app.api.generated.models.OpeningBalanceBatchDetailDto
import com.muhaasib.app.api.generated.models.OpeningBalanceBatchSummaryDto
import com.muhaasib.app.api.generated.models.OpeningBalanceCategoryControlTotalInput
import com.muhaasib.app.api.generated.models.OpeningBalanceCategoryReconciliationDto
import com.muhaasib.app.api.generated.models.OpeningBalanceLineIssueDto
import com.muhaasib.app.api.generated.models.OpeningBalanceReadinessDto
import com.muhaasib.app.api.generated.models.OpeningBalanceReconciliationReportDto
import com.muhaasib.app.api.generated.models.OpeningBalanceStagedLineDto
import com.muhaasib.app.api.generated.models.OpeningBalanceStatusDto
import com.muhaasib.app.api.generated.models.OpeningBalanceTrialBalanceDto
import com.muhaasib.app.api.generated.models.SupplierInvoiceImportLine
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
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
import com.muhaasib.app.data.repository.OpeningBalanceBatchStatuses
import com.muhaasib.app.data.repository.OpeningBalanceCategories
import com.muhaasib.app.data.repository.OpeningBalanceFileValidator
import com.muhaasib.app.data.repository.OpeningBalanceLimits
import com.muhaasib.app.data.repository.OpeningBalanceMoneyParser
import com.muhaasib.app.data.repository.OpeningBalancesRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.data.repository.SupplierInvoiceCsvParser
import com.muhaasib.app.data.repository.SuppliersAndPurchasesRepository
import com.muhaasib.app.ui.navigation.AppRoutes
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.navigation.ModuleCatalog
import com.muhaasib.app.ui.navigation.ModuleId
import com.muhaasib.app.ui.openingbalances.OpeningBalanceConfirmation
import com.muhaasib.app.ui.openingbalances.OpeningBalanceEntryMode
import com.muhaasib.app.ui.openingbalances.OpeningBalanceWizardStep
import com.muhaasib.app.ui.openingbalances.OpeningBalancesEvent
import com.muhaasib.app.ui.openingbalances.OpeningBalancesScreen
import com.muhaasib.app.ui.openingbalances.OpeningBalancesTab
import com.muhaasib.app.ui.openingbalances.OpeningBalancesUiState
import com.muhaasib.app.ui.openingbalances.OpeningBalancesViewModel
import com.muhaasib.app.ui.openingbalances.SelectedImportFile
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
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal
import java.nio.charset.StandardCharsets
import java.time.Instant
import java.util.UUID
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class OpeningBalancesRepositoryAndViewModelTests {

    @get:Rule
    val composeRule = createComposeRule()

    private val testDispatcher = UnconfinedTestDispatcher()
    private lateinit var context: Context
    private lateinit var server: MockWebServer
    private lateinit var vault: InMemoryKeyValueVault
    private lateinit var db: MuhaasibDatabase
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var authRepo: AuthRepository
    private lateinit var obRepo: OpeningBalancesRepository
    private lateinit var suppliersRepo: SuppliersAndPurchasesRepository
    private val activeViewModels = mutableListOf<OpeningBalancesViewModel>()

    private val fixedClock = object : ClockProvider {
        override fun nowEpochMs(): Long = Instant.parse("2026-12-25T10:00:00Z").toEpochMilli()
        override fun elapsedRealtimeMs(): Long = 1000L
    }

    @Before
    fun setUp() {
        Dispatchers.setMain(testDispatcher)
        context = ApplicationProvider.getApplicationContext()
        server = MockWebServer()
        server.start()

        vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())

        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val headersInterceptor = MuhaasibHeadersInterceptor(sessionVault, deviceProvider)
        val tokenAuthenticator = TokenAuthenticator(
            sessionVault = sessionVault,
            deviceIdentityProvider = deviceProvider,
            sessionEventBus = SessionEventBus(),
        )
        apiProvider = MuhaasibApiProvider(sessionVault, headersInterceptor, tokenAuthenticator)

        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .setQueryExecutor(Runnable::run)
            .setTransactionExecutor(Runnable::run)
            .build()

        authRepo = AuthRepository(
            apiProvider = apiProvider,
            sessionVault = sessionVault,
            deviceIdentityProvider = deviceProvider,
            branchDao = db.branchDao(),
            syncMetadataDao = db.syncMetadataDao(),
            database = db,
            clock = fixedClock,
            cacheCoordinator = SessionCacheCoordinator(),
            ioDispatcher = testDispatcher,
        )
        obRepo = OpeningBalancesRepository(apiProvider, testDispatcher)
        suppliersRepo = SuppliersAndPurchasesRepository(apiProvider, testDispatcher)
    }

    @After
    fun tearDown() {
        activeViewModels.forEach { it.viewModelScope.cancel() }
        activeViewModels.clear()
        testDispatcher.scheduler.advanceUntilIdle()
        db.close()
        server.shutdown()
        Dispatchers.resetMain()
    }

    private fun sampleSession(
        isOwner: Boolean = true,
        permissions: List<String> = emptyList(),
        activeBranchId: String? = "branch-1",
    ) = StoredSession(
        accessToken = "tok-ob-1",
        refreshToken = "ref-ob-1",
        expiresAt = "2027-01-01T00:00:00Z",
        userId = if (isOwner) "owner-1" else "worker-1",
        displayName = if (isOwner) "Owner" else "Worker",
        tenantId = "t-1",
        allBranches = isOwner,
        branchIds = listOf("branch-1"),
        permissions = permissions,
        isOwner = isOwner,
        deviceId = "dev-1",
        activeBranchId = activeBranchId,
        serverBaseUrl = server.url("/").toString().trimEnd('/'),
    )

    private fun seedBranches() = runBlocking {
        db.branchDao().insertAll(
            listOf(
                BranchEntity("branch-1", "SH1", "Main Shop", "Main Rd", "99999", "Shop", true, true, true, 1L),
            ),
        )
    }

    private suspend fun awaitState(
        vm: OpeningBalancesViewModel,
        predicate: (OpeningBalancesUiState) -> Boolean,
    ): OpeningBalancesUiState = withContext(Dispatchers.Default.limitedParallelism(1)) {
        withTimeout(5_000) {
            vm.uiState.first(predicate)
        }
    }

    private fun createVm(): OpeningBalancesViewModel =
        OpeningBalancesViewModel(obRepo, suppliersRepo, authRepo, fixedClock).also {
            activeViewModels.add(it)
        }

    // ─── Module Catalog ───────────────────────────────────────────────────────

    @Test
    fun moduleCatalog_openingBalancesIsOwnerOnly() {
        val item = ModuleCatalog.all.first { it.id == ModuleId.OPENING_BALANCES }
        assertEquals(AppRoutes.OPENING_BALANCES, item.route)
        assertTrue(item.ownerOnly)
        assertTrue(ModuleCatalog.isVisibleTo(item, sampleSession(isOwner = true)))
        assertFalse(
            ModuleCatalog.isVisibleTo(
                item,
                sampleSession(
                    isOwner = false,
                    permissions = listOf(BackendPermissions.SETTINGS_MANAGE, BackendPermissions.PURCHASES_MANAGE),
                ),
            ),
        )
    }

    // ─── Validators & Parsers ─────────────────────────────────────────────────

    @Test
    fun fileValidator_enforcesNonEmptySizeExtensionAndSanitizesName() {
        assertNotNull(OpeningBalanceFileValidator.validate("a.csv", ByteArray(0)))
        assertNotNull(OpeningBalanceFileValidator.validate("a.txt", "x".toByteArray()))
        assertNotNull(OpeningBalanceFileValidator.validate("a.exe", "x".toByteArray()))
        assertNotNull(
            OpeningBalanceFileValidator.validate(
                "big.csv",
                ByteArray(OpeningBalanceLimits.MAX_FILE_SIZE_BYTES + 1),
            ),
        )
        assertNull(OpeningBalanceFileValidator.validate("customers.csv", "name,opening_balance\nA,10".toByteArray()))
        assertNull(OpeningBalanceFileValidator.validate("workbook.XLSX", byteArrayOf(0x50, 0x4B)))
        assertEquals("customers.csv", OpeningBalanceFileValidator.sanitizeFileName("../dir/customers.csv"))
        assertEquals("my_file.xlsx", OpeningBalanceFileValidator.sanitizeFileName("my file?.xlsx"))
    }

    @Test
    fun moneyParser_enforcesExactNonNegativeTwoDecimals() {
        assertEquals(BigDecimal("0.00"), OpeningBalanceMoneyParser.parseNonNegative(""))
        assertEquals(BigDecimal("12500.50"), OpeningBalanceMoneyParser.parseNonNegative("12,500.5"))
        assertEquals(BigDecimal("100.00"), OpeningBalanceMoneyParser.parseNonNegative("100"))
        assertNull(OpeningBalanceMoneyParser.parseNonNegative("-1.00"))
        assertNull(OpeningBalanceMoneyParser.parseNonNegative("12.345"))
        assertNull(OpeningBalanceMoneyParser.parseNonNegative("abc"))
    }

    @Test
    fun supplierInvoiceCsvParser_handlesBomCrlfQuotesAndValidationErrors() {
        val goodCsv = "\uFEFFproduct_name,hsn_code,qty,rate,imei\r\n" +
            "\"Samsung \"\"25W\"\" Charger, Fast\",8504,5,\"1,200.50\",356938035643809\r\n" +
            "USB-C Cable,,10,99.00,\r\n"
        val parsed = SupplierInvoiceCsvParser.parse(goodCsv)
        assertTrue(parsed.errors.isEmpty())
        assertEquals(2, parsed.lines.size)
        assertEquals("Samsung \"25W\" Charger, Fast", parsed.lines[0].productNameRaw)
        assertEquals("8504", parsed.lines[0].hsnCode)
        assertEquals(BigDecimal("5"), parsed.lines[0].qty)
        assertEquals(BigDecimal("1200.50"), parsed.lines[0].rate)
        assertEquals("356938035643809", parsed.lines[0].imei)
        assertNull(parsed.lines[1].hsnCode)
        assertNull(parsed.lines[1].imei)

        assertTrue(SupplierInvoiceCsvParser.parse("foo,bar\n1,2").errors.isNotEmpty())
        assertTrue(SupplierInvoiceCsvParser.parse("product_name,qty,rate\nCable,0,10").errors.isNotEmpty())
        assertTrue(SupplierInvoiceCsvParser.parse("product_name,qty,rate\nCable,2,10.123").errors.isNotEmpty())
        assertTrue(SupplierInvoiceCsvParser.parse("product_name,qty,rate\n\"unterminated,1,10").errors.isNotEmpty())
        // Extra unquoted comma cell must be rejected instead of truncating rate to 1.00.
        assertTrue(SupplierInvoiceCsvParser.parse("product_name,qty,rate\nCharger,2,1,200.00").errors.isNotEmpty())
        // Properly quoted comma value remains valid.
        val quotedRate = SupplierInvoiceCsvParser.parse("product_name,qty,rate\nCharger,2,\"1,200.00\"")
        assertTrue(quotedRate.errors.isEmpty())
        assertEquals(BigDecimal("1200.00"), quotedRate.lines.single().rate)

        val tooMany = buildString {
            appendLine("product_name,qty,rate")
            repeat(OpeningBalanceLimits.MAX_ROWS_PER_BATCH + 1) { appendLine("Item$it,1,10") }
        }
        assertTrue(SupplierInvoiceCsvParser.parse(tooMany).errors.any { it.contains("5000") })
    }

    // ─── Repository MockWebServer Tests (All 14 Endpoints) ────────────────────

    @Test
    fun repository_callsAll13OpeningBalanceEndpointsAndSupplierImportWithExpectedHeaders() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true, activeBranchId = "branch-1"))
        val recorded = CopyOnWriteArrayList<RecordedRequest>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                recorded.add(request)
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    path == "/api/opening-balances/status" -> MockResponse().setResponseCode(200).setBody(STATUS_JSON)
                    path == "/api/opening-balances/session" -> MockResponse().setResponseCode(200).setBody(SESSION_JSON)
                    path == "/api/opening-balances/templates/workbook" -> MockResponse()
                        .setResponseCode(200)
                        .addHeader("Content-Type", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")
                        .addHeader("Content-Disposition", "attachment; filename=\"../evil/template.xlsx\"")
                        .setBody("PK-XLSX")
                    path == "/api/opening-balances/templates/Customers" -> MockResponse()
                        .setResponseCode(200)
                        .addHeader("Content-Type", "text/csv; charset=utf-8")
                        .addHeader("Content-Disposition", "attachment; filename=\"opening-balance-customers.csv\"")
                        .setBody("external_ref,name\n")
                    path == "/api/opening-balances/batches/manual" -> MockResponse().setResponseCode(201).setBody(BATCH_DETAIL_STAGED_JSON)
                    path == "/api/opening-balances/batches/import" -> MockResponse().setResponseCode(201).setBody(BATCH_DETAIL_STAGED_JSON)
                    path == "/api/opening-balances/batches" -> MockResponse().setResponseCode(200).setBody("[$BATCH_SUMMARY_STAGED_JSON]")
                    path == "/api/opening-balances/batches/batch-1" -> MockResponse().setResponseCode(200).setBody(BATCH_DETAIL_STAGED_JSON)
                    path == "/api/opening-balances/batches/batch-1/commit" -> MockResponse().setResponseCode(200).setBody(BATCH_DETAIL_POSTED_JSON)
                    path == "/api/opening-balances/batches/batch-1/discard" -> MockResponse().setResponseCode(200).setBody(BATCH_SUMMARY_DISCARDED_JSON)
                    path == "/api/opening-balances/reconciliation" -> MockResponse().setResponseCode(200).setBody(RECON_READY_JSON)
                    path == "/api/opening-balances/journal" -> MockResponse().setResponseCode(200).setBody(JOURNAL_JSON)
                    path == "/api/opening-balances/sign-off" -> MockResponse().setResponseCode(200).setBody(RECON_COMPLETED_JSON)
                    path == "/api/imports/supplier-invoice" -> MockResponse().setResponseCode(200).setBody(SUPPLIER_IMPORT_RESULT_JSON)
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val idem1 = UUID.randomUUID()
        val idem2 = UUID.randomUUID()
        val idem3 = UUID.randomUUID()
        val idem4 = UUID.randomUUID()
        val idem5 = UUID.randomUUID()
        val idem6 = UUID.randomUUID()

        assertTrue(obRepo.getStatus() is AppResult.Success)
        assertTrue(
            obRepo.configureSession(
                asOfDate = "2026-12-25",
                controlTotals = listOf(OpeningBalanceCategoryControlTotalInput("Customers", BigDecimal("1000.00"))),
                idempotencyKey = idem1,
            ) is AppResult.Success,
        )
        val combined = obRepo.downloadCombinedWorkbookTemplate()
        assertTrue(combined is AppResult.Success)
        // Unsafe traversal filename in Content-Disposition falls back cleanly to safe filename.
        assertEquals("muhaasib-opening-balances-template.xlsx", (combined as AppResult.Success).value.fileName)

        val catTpl = obRepo.downloadCategoryTemplate("Customers", "csv")
        assertTrue(catTpl is AppResult.Success)
        assertEquals("opening-balance-customers.csv", (catTpl as AppResult.Success).value.fileName)

        assertTrue(
            obRepo.stageManualBatch(
                category = "Customers",
                asOfDate = "2026-12-25",
                rows = listOf(mapOf("name" to "Ramesh", "opening_balance" to "1000.00")),
                idempotencyKey = idem2,
            ) is AppResult.Success,
        )
        assertTrue(
            obRepo.stageFileImport(
                category = "Customers",
                fileName = "customers.csv",
                bytes = "name,opening_balance\nRamesh,1000.00\n".toByteArray(),
                asOfDate = "2026-12-25",
                idempotencyKey = idem3,
            ) is AppResult.Success,
        )
        assertTrue(obRepo.getBatches(category = "Customers", status = "Staged") is AppResult.Success)
        assertTrue(obRepo.getBatchById("batch-1") is AppResult.Success)
        assertTrue(obRepo.commitBatch("batch-1", idem4) is AppResult.Success)
        assertTrue(obRepo.discardBatch("batch-1") is AppResult.Success)
        assertTrue(obRepo.getReconciliation() is AppResult.Success)
        assertTrue(obRepo.getJournal(category = "Customers", batchId = "batch-1") is AppResult.Success)
        assertTrue(obRepo.signOff(notes = "Verified", idempotencyKey = idem5) is AppResult.Success)

        val importRes = obRepo.importSupplierInvoice(
            branchId = "branch-1",
            supplierId = "sup-1",
            supplierInvoiceNo = "INV-42",
            invoiceDate = "2026-12-25",
            sourceRef = "src-42",
            lines = listOf(SupplierInvoiceImportLine(productNameRaw = "Charger", hsnCode = "8504", qty = BigDecimal("2"), rate = BigDecimal("500.00"))),
            idempotencyKey = idem6.toString(),
        )
        assertTrue(importRes is AppResult.Success)
        val parsedImport = (importRes as AppResult.Success).value
        assertEquals("Pending", parsedImport.status)
        assertEquals(1, parsedImport.productsMatched)
        assertEquals(1, parsedImport.productsAmbiguous)
        assertEquals(1, parsedImport.ambiguousLines?.size)

        // All 13 opening-balance requests omit X-Branch-Id (AllowNullBranchContext).
        val obRequests = recorded.filter { it.requestUrl!!.encodedPath.startsWith("/api/opening-balances") }
        assertEquals(13, obRequests.size)
        obRequests.forEach { assertNull("Expected X-Branch-Id omitted on ${it.path}", it.getHeader("X-Branch-Id")) }

        // Verify multipart upload sends unquoted text parts + binary file part.
        val uploadReq = obRequests.first { it.requestUrl!!.encodedPath == "/api/opening-balances/batches/import" }
        assertEquals(idem3.toString(), uploadReq.getHeader("Idempotency-Key"))
        val uploadBody = uploadReq.body.readUtf8()
        assertTrue(uploadBody.contains("name=\"file\"; filename=\"customers.csv\""))
        assertTrue(uploadBody.contains("name=\"category\""))
        assertTrue(uploadBody.contains("\r\n\r\nCustomers\r\n"))
        assertFalse(uploadBody.contains("\"Customers\""))
        assertTrue(uploadBody.contains("\r\n\r\n2026-12-25\r\n"))

        // Verify commit/signoff/session/manual idempotency keys.
        assertEquals(idem1.toString(), obRequests.first { it.requestUrl!!.encodedPath.endsWith("/session") }.getHeader("Idempotency-Key"))
        assertEquals(idem2.toString(), obRequests.first { it.requestUrl!!.encodedPath.endsWith("/manual") }.getHeader("Idempotency-Key"))
        assertEquals(idem4.toString(), obRequests.first { it.requestUrl!!.encodedPath.endsWith("/commit") }.getHeader("Idempotency-Key"))
        assertEquals(idem5.toString(), obRequests.first { it.requestUrl!!.encodedPath.endsWith("/sign-off") }.getHeader("Idempotency-Key"))

        // Verify query params on templates, batches, and journal.
        assertEquals("csv", obRequests.first { it.requestUrl!!.encodedPath.endsWith("/templates/Customers") }.requestUrl!!.queryParameter("format"))
        val batchesReq = obRequests.first { it.requestUrl!!.encodedPath == "/api/opening-balances/batches" }
        assertEquals("Customers", batchesReq.requestUrl!!.queryParameter("category"))
        assertEquals("Staged", batchesReq.requestUrl!!.queryParameter("status"))
        val journalReq = obRequests.first { it.requestUrl!!.encodedPath == "/api/opening-balances/journal" }
        assertEquals("Customers", journalReq.requestUrl!!.queryParameter("category"))
        assertEquals("batch-1", journalReq.requestUrl!!.queryParameter("batchId"))

        // Supplier invoice import pins X-Branch-Id to the active shop.
        val siReq = recorded.first { it.requestUrl!!.encodedPath == "/api/imports/supplier-invoice" }
        assertEquals("branch-1", siReq.getHeader("X-Branch-Id"))
        assertEquals(idem6.toString(), siReq.getHeader("Idempotency-Key"))
    }

    // ─── ViewModel Tests ──────────────────────────────────────────────────────

    @Test
    fun viewModel_nonOwnerIssuesZeroRequests() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = false, permissions = listOf(BackendPermissions.SETTINGS_MANAGE)))
        val vm = createVm()
        testDispatcher.scheduler.advanceUntilIdle()

        vm.refreshActiveSection()
        vm.loadStatus()
        vm.loadBatches()
        vm.loadReconciliation()
        vm.loadJournal()
        vm.loadSuppliers()
        vm.saveSession()
        testDispatcher.scheduler.advanceUntilIdle()

        assertFalse(vm.uiState.value.isOwner)
        assertEquals(0, server.requestCount)
    }

    @Test
    fun viewModel_saveSessionReusesIdempotencyKeyOn500AndRotatesAfterSuccess() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val keys = CopyOnWriteArrayList<String>()
        var callIndex = 0
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when (path) {
                    "/api/opening-balances/session" -> {
                        keys.add(request.getHeader("Idempotency-Key").orEmpty())
                        callIndex += 1
                        if (callIndex == 1) {
                            MockResponse().setResponseCode(500).setBody("""{"code":"internal_error","title":"Temp error"}""")
                        } else {
                            MockResponse().setResponseCode(200).setBody(SESSION_JSON)
                        }
                    }
                    "/api/opening-balances/status" -> MockResponse().setResponseCode(200).setBody(STATUS_JSON)
                    "/api/opening-balances/reconciliation" -> MockResponse().setResponseCode(200).setBody(RECON_READY_JSON)
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = createVm()
        vm.setAsOfDateInput("2026-12-25")
        vm.setControlTotalInput(OpeningBalanceCategories.CUSTOMERS, "1000.00")

        // First attempt fails with 500 -> key kept for retry.
        vm.saveSession()
        awaitState(vm) { !it.isSavingSession && it.actionError != null }
        assertNotNull(vm.uiState.value.actionError)

        // Retry with same payload -> exact same Idempotency-Key.
        vm.saveSession()
        awaitState(vm) { !it.isSavingSession && it.session != null && it.actionError == null }
        assertNull(vm.uiState.value.actionError)
        assertEquals(2, keys.size)
        assertEquals(keys[0], keys[1])

        // Next save after success -> fresh Idempotency-Key.
        val prevCount = keys.size
        vm.saveSession()
        awaitState(vm) { !it.isSavingSession && keys.size > prevCount }
        assertEquals(3, keys.size)
        assertNotEquals(keys[1], keys[2])
    }

    @Test
    fun viewModel_commitDiscardAndSignOffRequireConfirmationAndLockWhenCompleted() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        var statusJson = STATUS_JSON
        var reconJson = RECON_READY_JSON
        val recordedPaths = CopyOnWriteArrayList<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                recordedPaths.add(path)
                return when (path) {
                    "/api/opening-balances/status" -> MockResponse().setResponseCode(200).setBody(statusJson)
                    "/api/opening-balances/reconciliation" -> MockResponse().setResponseCode(200).setBody(reconJson)
                    "/api/opening-balances/batches" -> MockResponse().setResponseCode(200).setBody("[$BATCH_SUMMARY_STAGED_JSON]")
                    "/api/opening-balances/batches/batch-1" -> MockResponse().setResponseCode(200).setBody(BATCH_DETAIL_STAGED_JSON)
                    "/api/opening-balances/batches/batch-1/commit" -> MockResponse().setResponseCode(200).setBody(BATCH_DETAIL_POSTED_JSON)
                    "/api/opening-balances/batches/batch-1/discard" -> MockResponse().setResponseCode(200).setBody(BATCH_SUMMARY_DISCARDED_JSON)
                    "/api/opening-balances/journal" -> MockResponse().setResponseCode(200).setBody(JOURNAL_JSON)
                    "/api/opening-balances/sign-off" -> {
                        statusJson = STATUS_COMPLETED_JSON
                        reconJson = RECON_COMPLETED_JSON
                        MockResponse().setResponseCode(200).setBody(RECON_COMPLETED_JSON)
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = createVm()
        vm.loadStatus()
        vm.loadReconciliation()
        awaitState(vm) { !it.isLoadingStatus && !it.isLoadingReconciliation && it.reconciliation != null }

        // Invalid batch cannot trigger commit confirmation.
        val invalidBatch = OpeningBalanceBatchSummaryDto(id = "bad-1", batchNumber = "OBM-BAD", status = OpeningBalanceBatchStatuses.STAGED, canCommit = false)
        vm.requestCommitConfirmation(invalidBatch)
        assertNull(vm.uiState.value.pendingConfirmation)

        // Open batch-1 detail so commit updates the currently viewed preview.
        vm.openBatchDetail("batch-1")
        awaitState(vm) { !it.isLoadingBatchDetail && it.selectedBatchDetail?.summary?.id == "batch-1" }

        // Valid staged batch requires confirmation before POST /commit.
        val goodBatch = OpeningBalanceBatchSummaryDto(
            id = "batch-1",
            batchNumber = "OBM-20261225-001",
            category = OpeningBalanceCategories.CUSTOMERS,
            status = OpeningBalanceBatchStatuses.STAGED,
            totalRows = 1,
            totalAmount = BigDecimal("1000.00"),
            canCommit = true,
        )
        vm.requestCommitConfirmation(goodBatch)
        assertTrue(vm.uiState.value.pendingConfirmation is OpeningBalanceConfirmation.CommitBatch)
        assertFalse(recordedPaths.any { it.endsWith("/commit") })

        vm.confirmPendingAction()
        awaitState(vm) { !it.isCommittingBatch && it.selectedBatchDetail?.summary?.status == "Posted" }
        assertTrue(recordedPaths.any { it.endsWith("/batch-1/commit") })
        assertEquals("Posted", vm.uiState.value.selectedBatchDetail?.summary?.status)

        // Sign-off requires confirmation and permanently locks onboarding.
        vm.setSignOffNotes("All totals verified.")
        vm.requestSignOffConfirmation()
        assertTrue(vm.uiState.value.pendingConfirmation is OpeningBalanceConfirmation.SignOff)
        assertFalse(recordedPaths.any { it.endsWith("/sign-off") })

        vm.confirmPendingAction()
        awaitState(vm) { !it.isSigningOff && it.onboardingCompleted }
        assertTrue(vm.uiState.value.onboardingCompleted)
    }

    @Test
    fun viewModel_staleBatchResponseIsIgnored() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val firstGate = CountDownLatch(1)
        val firstEntered = CountDownLatch(1)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val statusFilter = request.requestUrl?.queryParameter("status")
                return if (statusFilter == "Staged") {
                    firstEntered.countDown()
                    firstGate.await(5, TimeUnit.SECONDS)
                    MockResponse().setResponseCode(200).setBody("[$BATCH_SUMMARY_STAGED_JSON]")
                } else {
                    MockResponse().setResponseCode(200).setBody("[$BATCH_SUMMARY_DISCARDED_JSON]")
                }
            }
        }

        val vm = createVm()
        val firstCompleted = CountDownLatch(1)
        val wrappedDispatcher = server.dispatcher
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val resp = wrappedDispatcher.dispatch(request)
                if (request.requestUrl?.queryParameter("status") == "Staged") {
                    firstCompleted.countDown()
                }
                return resp
            }
        }
        vm.setBatchStatusFilter("Staged")
        assertTrue(firstEntered.await(5, TimeUnit.SECONDS))
        vm.setBatchStatusFilter("Discarded")
        awaitState(vm) { !it.isLoadingBatches && it.batches.isNotEmpty() && it.batches.first().status == "Discarded" }
        firstGate.countDown()
        assertTrue(firstCompleted.await(5, TimeUnit.SECONDS))
        // Let any late response settle on Main before asserting the newer filter wins.
        Thread.sleep(100)
        testDispatcher.scheduler.advanceUntilIdle()

        assertEquals(1, vm.uiState.value.batches.size)
        assertEquals("Discarded", vm.uiState.value.batches.first().status)
    }

    @Test
    fun viewModel_templateDownloadEmitsShareEventAndSupplierCsvImportValidates() = runTest {
        seedBranches()
        sessionVault.saveNewSession(sampleSession(isOwner = true, activeBranchId = "branch-1"))
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                return when (request.requestUrl?.encodedPath) {
                    "/api/opening-balances/templates/workbook" -> MockResponse()
                        .setResponseCode(200)
                        .addHeader("Content-Type", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")
                        .setBody("PK-WORKBOOK")
                    "/api/imports/supplier-invoice" -> MockResponse().setResponseCode(200).setBody(SUPPLIER_IMPORT_RESULT_JSON)
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = createVm()
        awaitState(vm) { it.isOwner && it.activeBranchId == "branch-1" }
        val shareDeferred = async(Dispatchers.Default.limitedParallelism(1), start = CoroutineStart.UNDISPATCHED) {
            withTimeout(5_000) { vm.events.first() }
        }
        vm.downloadCombinedWorkbookTemplate()
        val ev = shareDeferred.await()
        assertTrue(ev is OpeningBalancesEvent.ShareTemplate)
        assertEquals("muhaasib-opening-balances-template.xlsx", (ev as OpeningBalancesEvent.ShareTemplate).payload.fileName)

        // Supplier invoice CSV load & confirmation flow
        vm.selectSupplier("sup-1")
        vm.setSupplierInvoiceNo("INV-99")
        vm.setSupplierInvoiceDate("2026-12-25")
        vm.setSupplierSourceRef("src-99")
        vm.loadSupplierInvoiceLinesFromCsv(
            "invoice.csv",
            "product_name,qty,rate\nCharger 25W,3,450.00\n".toByteArray(StandardCharsets.UTF_8),
        )
        assertEquals(1, vm.uiState.value.supplierInvoiceLines.size)
        vm.requestSupplierImportConfirmation()
        assertTrue(vm.uiState.value.pendingConfirmation is OpeningBalanceConfirmation.ImportSupplierInvoice)
        vm.confirmPendingAction()
        awaitState(vm) { !it.isImportingSupplierInvoice && it.lastSupplierImportResult != null }
        assertEquals("Pending", vm.uiState.value.lastSupplierImportResult?.status)
    }

    @Test
    fun viewModel_loadSuppliersPaginatesPastFirst100Items() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val page = request.requestUrl?.queryParameter("Page")?.toIntOrNull()
                    ?: request.requestUrl?.queryParameter("page")?.toIntOrNull()
                    ?: 1
                val items = if (page == 1) {
                    (1..100).joinToString(",") { """{"id":"sup-$it","name":"Supplier $it"}""" }
                } else {
                    (101..120).joinToString(",") { """{"id":"sup-$it","name":"Supplier $it"}""" }
                }
                return MockResponse().setResponseCode(200).setBody("""{"items":[$items],"totalCount":120,"page":$page,"pageSize":100}""")
            }
        }

        val vm = createVm()
        vm.loadSuppliers()
        awaitState(vm) { !it.isLoadingSuppliers && it.suppliers.size == 120 }
        assertEquals(120, vm.uiState.value.suppliers.size)
        assertEquals("sup-120", vm.uiState.value.suppliers.last().id)
        assertNull(vm.uiState.value.suppliersError)

        // If a server stops making progress before totalCount, surface an explicit error instead of silent truncation.
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val items = (1..100).joinToString(",") { """{"id":"sup-$it","name":"Supplier $it"}""" }
                return MockResponse().setResponseCode(200).setBody("""{"items":[$items],"totalCount":120,"page":1,"pageSize":100}""")
            }
        }
        vm.loadSuppliers()
        awaitState(vm) { !it.isLoadingSuppliers && it.suppliersError != null }
        assertEquals("suppliers_pagination_incomplete", vm.uiState.value.suppliersError?.code)

        // Short page with fewer deduplicated suppliers than totalCount also surfaces incomplete error.
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val page = request.requestUrl?.queryParameter("Page")?.toIntOrNull() ?: 1
                return if (page == 1) {
                    val items = (1..100).joinToString(",") { """{"id":"sup-$it","name":"Supplier $it"}""" }
                    MockResponse().setResponseCode(200).setBody("""{"items":[$items],"totalCount":120,"page":1,"pageSize":100}""")
                } else {
                    val items = (100..120).joinToString(",") { """{"id":"sup-$it","name":"Supplier $it"}""" }
                    MockResponse().setResponseCode(200).setBody("""{"items":[$items],"totalCount":121,"page":2,"pageSize":100}""")
                }
            }
        }
        vm.loadSuppliers()
        awaitState(vm) { !it.isLoadingSuppliers && it.suppliersError != null }
        assertEquals(120, vm.uiState.value.suppliers.size)
        assertEquals("suppliers_pagination_incomplete", vm.uiState.value.suppliersError?.code)
    }

    @Test
    fun viewModel_pendingSupplierImportRetainsKeyAndConfirmationInvalidatesOnDraftChange() = runTest {
        seedBranches()
        sessionVault.saveNewSession(sampleSession(isOwner = true, activeBranchId = "branch-1"))
        val importKeys = CopyOnWriteArrayList<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                return when (request.requestUrl?.encodedPath) {
                    "/api/imports/supplier-invoice" -> {
                        importKeys.add(request.getHeader("Idempotency-Key").orEmpty())
                        MockResponse().setResponseCode(200).setBody(SUPPLIER_IMPORT_RESULT_JSON)
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = createVm()
        awaitState(vm) { it.isOwner && it.activeBranchId == "branch-1" }
        vm.selectSupplier("sup-1")
        vm.setSupplierInvoiceNo("INV-PEND")
        vm.setSupplierInvoiceDate("2026-12-25")
        vm.setSupplierSourceRef("src-pend")
        vm.loadSupplierInvoiceLinesFromCsv("a.csv", "product_name,qty,rate\nCable,2,100.00\n".toByteArray(StandardCharsets.UTF_8))

        // Confirm once -> returns Pending, retains key.
        vm.requestSupplierImportConfirmation()
        val firstConfirm = vm.uiState.value.pendingConfirmation as OpeningBalanceConfirmation.ImportSupplierInvoice
        assertEquals("branch-1", firstConfirm.branchId)
        assertEquals("sup-1", firstConfirm.supplierId)
        vm.confirmPendingAction()
        awaitState(vm) { !it.isImportingSupplierInvoice && it.lastSupplierImportResult != null }

        // Resubmit unchanged Pending draft -> reuses exact same Idempotency-Key.
        vm.requestSupplierImportConfirmation()
        vm.confirmPendingAction()
        awaitState(vm) { !it.isImportingSupplierInvoice && importKeys.size == 2 }
        assertEquals(importKeys[0], importKeys[1])

        // Explicit Re-check Unresolved Lines issues a fresh Idempotency-Key to reassess catalog.
        vm.recheckPendingSupplierInvoice()
        vm.confirmPendingAction()
        awaitState(vm) { !it.isImportingSupplierInvoice && importKeys.size == 3 }
        assertNotEquals(importKeys[1], importKeys[2])

        // CSV replacement while confirmation dialog is open clears pending confirmation.
        vm.requestSupplierImportConfirmation()
        assertNotNull(vm.uiState.value.pendingConfirmation)
        vm.loadSupplierInvoiceLinesFromCsv("b.csv", "product_name,qty,rate\nOther,1,50.00\n".toByteArray(StandardCharsets.UTF_8))
        assertNull(vm.uiState.value.pendingConfirmation)
    }

    @Test
    fun viewModel_manualRowFingerprintAvoidsDelimiterCollisions() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val keys = CopyOnWriteArrayList<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (request.requestUrl?.encodedPath == "/api/opening-balances/batches/manual") {
                    keys.add(request.getHeader("Idempotency-Key").orEmpty())
                    return MockResponse().setResponseCode(500).setBody("""{"code":"internal_error","title":"Temp"}""")
                }
                return MockResponse().setResponseCode(404)
            }
        }

        val vm = createVm()
        val rowId = vm.uiState.value.currentManualRows.first().id
        vm.updateManualRowField(rowId, "address", "X,name=Y")
        vm.updateManualRowField(rowId, "name", "Z")
        vm.updateManualRowField(rowId, "opening_balance", "20")
        vm.stageManualRows()
        awaitState(vm) { !it.isStagingBatch && keys.size == 1 }

        // Retry exact same row -> same key.
        vm.stageManualRows()
        awaitState(vm) { !it.isStagingBatch && keys.size == 2 }
        assertEquals(keys[0], keys[1])

        // Delimiter-shifted row -> distinct key.
        vm.updateManualRowField(rowId, "address", "X")
        vm.updateManualRowField(rowId, "name", "Y,name=Z")
        vm.stageManualRows()
        awaitState(vm) { !it.isStagingBatch && keys.size == 3 }
        assertNotEquals(keys[1], keys[2])
    }

    @Test
    fun viewModel_commitPreservesNewerBatchSelectionAndIgnoresStaleDetailGet() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val staleDetailGate = CountDownLatch(1)
        val staleDetailEntered = CountDownLatch(1)
        val staleDetailFinished = CountDownLatch(1)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                return when (request.requestUrl?.encodedPath) {
                    "/api/opening-balances/batches/batch-1" -> {
                        staleDetailEntered.countDown()
                        staleDetailGate.await(5, TimeUnit.SECONDS)
                        staleDetailFinished.countDown()
                        MockResponse().setResponseCode(200).setBody(BATCH_DETAIL_STAGED_JSON)
                    }
                    "/api/opening-balances/batches/batch-2" -> MockResponse().setResponseCode(200).setBody(
                        BATCH_DETAIL_STAGED_JSON.replace("batch-1", "batch-2").replace("OBM-20261225-001", "OBM-20261225-002"),
                    )
                    "/api/opening-balances/batches/batch-1/commit" -> MockResponse().setResponseCode(200).setBody(BATCH_DETAIL_POSTED_JSON)
                    "/api/opening-balances/status" -> MockResponse().setResponseCode(200).setBody(STATUS_JSON)
                    "/api/opening-balances/batches" -> MockResponse().setResponseCode(200).setBody("[$BATCH_SUMMARY_POSTED_JSON]")
                    "/api/opening-balances/reconciliation" -> MockResponse().setResponseCode(200).setBody(RECON_READY_JSON)
                    "/api/opening-balances/journal" -> MockResponse().setResponseCode(200).setBody(JOURNAL_JSON)
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = createVm()
        // Case 1: pending detail GET for batch-1 must not overwrite after commit succeeds.
        vm.openBatchDetail("batch-1")
        assertTrue(staleDetailEntered.await(5, TimeUnit.SECONDS))
        vm.requestCommitConfirmation(
            OpeningBalanceBatchSummaryDto(
                id = "batch-1",
                batchNumber = "OBM-20261225-001",
                category = OpeningBalanceCategories.CUSTOMERS,
                status = OpeningBalanceBatchStatuses.STAGED,
                canCommit = true,
            ),
        )
        // Open batch-2 before batch-1 commit runs -> batch-2 stays selected when batch-1 commit completes.
        vm.openBatchDetail("batch-2")
        awaitState(vm) { it.selectedBatchDetail?.summary?.id == "batch-2" }
        vm.confirmPendingAction()
        awaitState(vm) { !it.isCommittingBatch }
        staleDetailGate.countDown()
        assertTrue(staleDetailFinished.await(5, TimeUnit.SECONDS))
        Thread.sleep(100)
        assertEquals("batch-2", vm.uiState.value.selectedBatchDetail?.summary?.id)

        // Case 2: committing the currently viewed batch invalidates its own in-flight Staged detail GET.
        val sameBatchGate = CountDownLatch(1)
        val sameBatchEntered = CountDownLatch(1)
        val sameBatchFinished = CountDownLatch(1)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                return when (request.requestUrl?.encodedPath) {
                    "/api/opening-balances/batches/batch-1" -> {
                        sameBatchEntered.countDown()
                        sameBatchGate.await(5, TimeUnit.SECONDS)
                        sameBatchFinished.countDown()
                        MockResponse().setResponseCode(200).setBody(BATCH_DETAIL_STAGED_JSON)
                    }
                    "/api/opening-balances/batches/batch-1/commit" -> MockResponse().setResponseCode(200).setBody(BATCH_DETAIL_POSTED_JSON)
                    "/api/opening-balances/status" -> MockResponse().setResponseCode(200).setBody(STATUS_JSON)
                    "/api/opening-balances/batches" -> MockResponse().setResponseCode(200).setBody("[$BATCH_SUMMARY_POSTED_JSON]")
                    "/api/opening-balances/reconciliation" -> MockResponse().setResponseCode(200).setBody(RECON_READY_JSON)
                    "/api/opening-balances/journal" -> MockResponse().setResponseCode(200).setBody(JOURNAL_JSON)
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }
        val vm2 = createVm()
        vm2.openBatchDetail("batch-1")
        assertTrue(sameBatchEntered.await(5, TimeUnit.SECONDS))
        vm2.requestCommitConfirmation(
            OpeningBalanceBatchSummaryDto(
                id = "batch-1",
                batchNumber = "OBM-20261225-001",
                category = OpeningBalanceCategories.CUSTOMERS,
                status = OpeningBalanceBatchStatuses.STAGED,
                canCommit = true,
            ),
        )
        vm2.confirmPendingAction()
        awaitState(vm2) { !it.isCommittingBatch && !it.isLoadingBatchDetail }
        sameBatchGate.countDown()
        assertTrue(sameBatchFinished.await(5, TimeUnit.SECONDS))
        Thread.sleep(100)
        assertNull(vm2.uiState.value.selectedBatchDetail)
    }

    // ─── Compose UI Tests ─────────────────────────────────────────────────────

    @Test
    fun screen_nonOwnerShowsOwnerOnlyCard() {
        composeRule.setContent {
            MuhaasibTheme {
                OpeningBalancesScreen(
                    state = OpeningBalancesUiState(isOwner = false),
                    onSelectTab = {},
                    onSelectWizardStep = {},
                    onRefresh = {},
                    onSetAsOfDate = {},
                    onSetControlTotal = { _, _ -> },
                    onSaveSession = {},
                    onDownloadCombinedTemplate = {},
                    onDownloadCategoryTemplate = { _, _ -> },
                    onSelectCategory = {},
                    onSetEntryMode = {},
                    onSetSelectedFile = {},
                    onReportFileError = {},
                    onStageSelectedFile = {},
                    onAddManualRow = {},
                    onRemoveManualRow = {},
                    onUpdateManualRowField = { _, _, _ -> },
                    onStageManualRows = {},
                    onSetBatchCategoryFilter = {},
                    onSetBatchStatusFilter = {},
                    onOpenBatchDetail = {},
                    onCloseBatchDetail = {},
                    onRequestCommitBatch = {},
                    onRequestDiscardBatch = {},
                    onSetSignOffNotes = {},
                    onRequestSignOff = {},
                    onSetJournalCategoryFilter = {},
                    onOpenJournalForBatch = {},
                    onClearJournalBatchFilter = {},
                    onSelectSupplier = {},
                    onSetSupplierInvoiceNo = {},
                    onSetSupplierInvoiceDate = {},
                    onSetSupplierSourceRef = {},
                    onAddSupplierInvoiceLine = {},
                    onRemoveSupplierInvoiceLine = {},
                    onUpdateSupplierInvoiceLine = { _, _ -> },
                    onLoadSupplierInvoiceCsv = { _, _ -> },
                    onRequestSupplierImport = {},
                    onRecheckPendingSupplierImport = {},
                    onConfirmPending = {},
                    onDismissConfirmation = {},
                    onOpenEmployeeAdvances = {},
                    onDismissStatusError = {},
                    onDismissBatchesError = {},
                    onDismissBatchDetailError = {},
                    onDismissReconciliationError = {},
                    onDismissJournalError = {},
                    onDismissSuppliersError = {},
                    onDismissSupplierImportError = {},
                    onDismissActionError = {},
                )
            }
        }
        composeRule.onNodeWithText("Owner Access Required").assertIsDisplayed()
    }

    @Test
    fun screen_ownerShowsErrorCopyDetailsAndCommitConfirmationDialog() {
        var confirmed = false
        val state = OpeningBalancesUiState(
            isOwner = true,
            selectedTab = OpeningBalancesTab.WIZARD,
            wizardStep = OpeningBalanceWizardStep.CATEGORY_ENTRY,
            entryMode = OpeningBalanceEntryMode.UPLOAD_FILE,
            selectedFile = SelectedImportFile("customers.csv", "text/csv", "a,b".toByteArray()),
            actionError = ApiError(
                code = "opening_balance_reconciliation_mismatch",
                message = "Balances differ.",
                httpStatus = 422,
                correlationId = "corr-ob-99",
            ),
            status = OpeningBalanceStatusDto(
                readiness = OpeningBalanceReadinessDto(activeBranchCount = 2, activeShopCount = 1),
                stagedBatchCount = 1,
                postedBatchCount = 0,
                discardedBatchCount = 0,
                onboardingCompleted = false,
            ),
            selectedBatchDetail = OpeningBalanceBatchDetailDto(
                summary = OpeningBalanceBatchSummaryDto(
                    id = "batch-1",
                    batchNumber = "OBM-001",
                    category = OpeningBalanceCategories.CUSTOMERS,
                    status = OpeningBalanceBatchStatuses.STAGED,
                    totalRows = 1,
                    validRows = 1,
                    totalAmount = BigDecimal("1000.00"),
                    canCommit = true,
                ),
                lines = listOf(
                    OpeningBalanceStagedLineDto(
                        id = "l-1",
                        lineNumber = 1,
                        amount = BigDecimal("1000.00"),
                        isValid = true,
                        isDuplicate = false,
                        issues = listOf(OpeningBalanceLineIssueDto(field = "phone", code = "warn", message = "ok", isDuplicate = false)),
                    ),
                ),
            ),
            pendingConfirmation = OpeningBalanceConfirmation.CommitBatch(
                batchId = "batch-1",
                batchNumber = "OBM-001",
                category = OpeningBalanceCategories.CUSTOMERS,
                totalRows = 1,
                totalAmount = BigDecimal("1000.00"),
            ),
            reconciliation = OpeningBalanceReconciliationReportDto(
                status = "Draft",
                categories = listOf(
                    OpeningBalanceCategoryReconciliationDto(
                        category = OpeningBalanceCategories.CUSTOMERS,
                        accountCode = "OB-AR-CUST",
                        accountSide = "Asset",
                        enteredControlTotal = BigDecimal("1000.00"),
                        stagedValidTotal = BigDecimal("1000.00"),
                        postedTotal = BigDecimal.ZERO,
                        difference = BigDecimal("-1000.00"),
                        matches = false,
                    ),
                ),
                trialBalance = OpeningBalanceTrialBalanceDto(isBalanced = true),
                canSignOff = false,
            ),
        )

        composeRule.setContent {
            MuhaasibTheme {
                OpeningBalancesScreen(
                    state = state,
                    onSelectTab = {},
                    onSelectWizardStep = {},
                    onRefresh = {},
                    onSetAsOfDate = {},
                    onSetControlTotal = { _, _ -> },
                    onSaveSession = {},
                    onDownloadCombinedTemplate = {},
                    onDownloadCategoryTemplate = { _, _ -> },
                    onSelectCategory = {},
                    onSetEntryMode = {},
                    onSetSelectedFile = {},
                    onReportFileError = {},
                    onStageSelectedFile = {},
                    onAddManualRow = {},
                    onRemoveManualRow = {},
                    onUpdateManualRowField = { _, _, _ -> },
                    onStageManualRows = {},
                    onSetBatchCategoryFilter = {},
                    onSetBatchStatusFilter = {},
                    onOpenBatchDetail = {},
                    onCloseBatchDetail = {},
                    onRequestCommitBatch = {},
                    onRequestDiscardBatch = {},
                    onSetSignOffNotes = {},
                    onRequestSignOff = {},
                    onSetJournalCategoryFilter = {},
                    onOpenJournalForBatch = {},
                    onClearJournalBatchFilter = {},
                    onSelectSupplier = {},
                    onSetSupplierInvoiceNo = {},
                    onSetSupplierInvoiceDate = {},
                    onSetSupplierSourceRef = {},
                    onAddSupplierInvoiceLine = {},
                    onRemoveSupplierInvoiceLine = {},
                    onUpdateSupplierInvoiceLine = { _, _ -> },
                    onLoadSupplierInvoiceCsv = { _, _ -> },
                    onRequestSupplierImport = {},
                    onRecheckPendingSupplierImport = {},
                    onConfirmPending = { confirmed = true },
                    onDismissConfirmation = {},
                    onOpenEmployeeAdvances = {},
                    onDismissStatusError = {},
                    onDismissBatchesError = {},
                    onDismissBatchDetailError = {},
                    onDismissReconciliationError = {},
                    onDismissJournalError = {},
                    onDismissSuppliersError = {},
                    onDismissSupplierImportError = {},
                    onDismissActionError = {},
                )
            }
        }

        // Error banner with copy error details button (#64)
        composeRule.onNodeWithText("Copy details").assertIsDisplayed()
        // Irreversible commit dialog displayed & actionable
        composeRule.onNodeWithText("Commit Opening-Balance Batch?").assertIsDisplayed()
        composeRule.onNodeWithText("Confirm").performClick()
        assertTrue(confirmed)
    }

    companion object {
        private const val SESSION_JSON = """
            {
              "id": "sess-1",
              "asOfDate": "2026-12-25",
              "status": "Draft",
              "enteredControlTotals": [{"category": "Customers", "enteredTotal": 1000.00}],
              "createdAt": "2026-12-25T10:00:00Z",
              "updatedAt": "2026-12-25T10:00:00Z",
              "rowVersion": 1
            }
        """
        private const val STATUS_JSON = """
            {
              "session": $SESSION_JSON,
              "readiness": {
                "activeBranchCount": 2,
                "activeShopCount": 1,
                "activeWarehouseCount": 1,
                "userCount": 3,
                "ownerCount": 1,
                "approvedDeviceCount": 2,
                "customerCount": 10,
                "supplierCount": 4,
                "productCount": 25,
                "financialAccountCount": 3
              },
              "stagedBatchCount": 1,
              "postedBatchCount": 0,
              "discardedBatchCount": 0,
              "onboardingCompleted": false
            }
        """
        private const val STATUS_COMPLETED_JSON = """
            {
              "session": {
                "id": "sess-1",
                "asOfDate": "2026-12-25",
                "status": "Completed",
                "enteredControlTotals": [{"category": "Customers", "enteredTotal": 1000.00}],
                "signedOffByUserId": "owner-1",
                "signedOffByDeviceId": "dev-1",
                "signedOffAt": "2026-12-25T11:00:00Z",
                "signOffNotes": "All totals verified.",
                "createdAt": "2026-12-25T10:00:00Z",
                "updatedAt": "2026-12-25T11:00:00Z",
                "rowVersion": 2
              },
              "readiness": {
                "activeBranchCount": 2,
                "activeShopCount": 1,
                "activeWarehouseCount": 1,
                "userCount": 3,
                "ownerCount": 1,
                "approvedDeviceCount": 2,
                "customerCount": 10,
                "supplierCount": 4,
                "productCount": 25,
                "financialAccountCount": 3
              },
              "stagedBatchCount": 0,
              "postedBatchCount": 1,
              "discardedBatchCount": 0,
              "onboardingCompleted": true
            }
        """
        private const val BATCH_SUMMARY_STAGED_JSON = """
            {
              "id": "batch-1",
              "batchNumber": "OBM-20261225-001",
              "category": "Customers",
              "sourceFormat": "Csv",
              "fileName": "customers.csv",
              "status": "Staged",
              "asOfDate": "2026-12-25",
              "totalRows": 1,
              "validRows": 1,
              "invalidRows": 0,
              "duplicateRows": 0,
              "totalAmount": 1000.00,
              "canCommit": true,
              "submittedByUserId": "owner-1",
              "createdAt": "2026-12-25T10:05:00Z",
              "idempotentReplay": false
            }
        """
        private const val BATCH_SUMMARY_POSTED_JSON = """
            {
              "id": "batch-1",
              "batchNumber": "OBM-20261225-001",
              "category": "Customers",
              "sourceFormat": "Csv",
              "fileName": "customers.csv",
              "status": "Posted",
              "asOfDate": "2026-12-25",
              "totalRows": 1,
              "validRows": 1,
              "invalidRows": 0,
              "duplicateRows": 0,
              "totalAmount": 1000.00,
              "canCommit": false,
              "submittedByUserId": "owner-1",
              "postedAt": "2026-12-25T10:10:00Z",
              "createdAt": "2026-12-25T10:05:00Z",
              "idempotentReplay": false
            }
        """
        private const val BATCH_SUMMARY_DISCARDED_JSON = """
            {
              "id": "batch-1",
              "batchNumber": "OBM-20261225-001",
              "category": "Customers",
              "sourceFormat": "Csv",
              "fileName": "customers.csv",
              "status": "Discarded",
              "asOfDate": "2026-12-25",
              "totalRows": 1,
              "validRows": 1,
              "invalidRows": 0,
              "duplicateRows": 0,
              "totalAmount": 1000.00,
              "canCommit": false,
              "submittedByUserId": "owner-1",
              "createdAt": "2026-12-25T10:05:00Z",
              "idempotentReplay": false
            }
        """
        private const val BATCH_DETAIL_STAGED_JSON = """
            {
              "summary": $BATCH_SUMMARY_STAGED_JSON,
              "lines": [
                {
                  "id": "line-1",
                  "lineNumber": 1,
                  "externalRef": "C-1",
                  "entityKey": "cust:phone:9876543210",
                  "amount": 1000.00,
                  "isValid": true,
                  "isDuplicate": false,
                  "issues": [],
                  "normalizedDataJson": "{}"
                }
              ]
            }
        """
        private const val BATCH_DETAIL_POSTED_JSON = """
            {
              "summary": $BATCH_SUMMARY_POSTED_JSON,
              "lines": [
                {
                  "id": "line-1",
                  "lineNumber": 1,
                  "externalRef": "C-1",
                  "entityKey": "cust:phone:9876543210",
                  "amount": 1000.00,
                  "isValid": true,
                  "isDuplicate": false,
                  "issues": [],
                  "postedRefType": "CustomerLedger",
                  "postedRefId": "OBM-20261225-001:1",
                  "normalizedDataJson": "{}"
                }
              ]
            }
        """
        private const val RECON_READY_JSON = """
            {
              "sessionId": "sess-1",
              "asOfDate": "2026-12-25",
              "status": "Draft",
              "categories": [
                {
                  "category": "Customers",
                  "accountCode": "OB-AR-CUST",
                  "accountSide": "Asset",
                  "enteredControlTotal": 1000.00,
                  "stagedValidTotal": 0.00,
                  "postedTotal": 1000.00,
                  "difference": 0.00,
                  "matches": true,
                  "postedLineCount": 1,
                  "pendingStagedBatchCount": 0,
                  "blockingStagedBatchCount": 0
                }
              ],
              "trialBalance": {
                "lines": [
                  {"accountCode": "OB-AR-CUST", "accountName": "Opening Customer Receivables", "accountSide": "Asset", "debit": 1000.00, "credit": 0.00},
                  {"accountCode": "OPENING-EQUITY", "accountName": "Opening Balance Equity", "accountSide": "Equity", "debit": 0.00, "credit": 1000.00}
                ],
                "totalAssets": 1000.00,
                "totalLiabilities": 0.00,
                "netOpeningEquity": 1000.00,
                "totalDebits": 1000.00,
                "totalCredits": 1000.00,
                "difference": 0.00,
                "isBalanced": true
              },
              "hasBlockingStagedBatches": false,
              "canSignOff": true,
              "blockingReasons": []
            }
        """
        private const val RECON_COMPLETED_JSON = """
            {
              "sessionId": "sess-1",
              "asOfDate": "2026-12-25",
              "status": "Completed",
              "categories": [],
              "trialBalance": {
                "lines": [],
                "totalAssets": 1000.00,
                "totalLiabilities": 0.00,
                "netOpeningEquity": 1000.00,
                "totalDebits": 1000.00,
                "totalCredits": 1000.00,
                "difference": 0.00,
                "isBalanced": true
              },
              "hasBlockingStagedBatches": false,
              "canSignOff": false,
              "blockingReasons": []
            }
        """
        private const val JOURNAL_JSON = """
            [
              {
                "id": 1,
                "sessionId": "sess-1",
                "batchId": "batch-1",
                "category": "Customers",
                "accountCode": "OB-AR-CUST",
                "accountName": "Opening Customer Receivables",
                "accountSide": "Asset",
                "debit": 1000.00,
                "credit": 0.00,
                "entryDate": "2026-12-25",
                "subLedgerType": "CustomerLedger",
                "subLedgerRefId": "OBM-20261225-001:1",
                "recordedByUserId": "owner-1",
                "deviceId": "dev-1",
                "createdAt": "2026-12-25T10:10:00Z"
              }
            ]
        """
        private const val SUPPLIER_IMPORT_RESULT_JSON = """
            {
              "importBatchId": "imp-1",
              "status": "Pending",
              "productsMatched": 1,
              "productsAmbiguous": 1,
              "ambiguousLines": [
                {"productNameRaw": "Mystery Item", "candidateProductIds": ["p-1", "p-2"]}
              ],
              "purchasesCreated": 1
            }
        """
    }
}
