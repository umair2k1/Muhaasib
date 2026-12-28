package com.muhaasib.app

import android.content.Context
import android.net.ConnectivityManager
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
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
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.data.repository.BarcodeRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.PurchaseDocumentClassifications
import com.muhaasib.app.data.repository.PurchaseInvoiceLineMathInput
import com.muhaasib.app.data.repository.PurchaseInvoiceMath
import com.muhaasib.app.data.repository.PurchaseInvoiceSummaryItemDto
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.data.repository.SuppliersAndPurchasesRepository
import com.muhaasib.app.ui.suppliers.PickerProductItem
import com.muhaasib.app.ui.suppliers.SuppliersAndPurchasesScreen
import com.muhaasib.app.ui.suppliers.SuppliersTab
import com.muhaasib.app.ui.suppliers.SuppliersUiState
import com.muhaasib.app.ui.suppliers.SuppliersViewModel
import com.muhaasib.app.ui.theme.MuhaasibTheme
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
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
import java.time.Instant
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.atomic.AtomicInteger

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class PurchaseInvoiceTests {

    @get:Rule
    val composeRule = createComposeRule()

    private val mainDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var context: Context
    private lateinit var db: MuhaasibDatabase
    private lateinit var sessionVault: SessionVault
    private lateinit var repository: SuppliersAndPurchasesRepository
    private lateinit var catalogueRepository: CatalogueAndInventoryRepository
    private lateinit var barcodeRepository: BarcodeRepository
    private lateinit var networkMonitor: NetworkMonitor
    private lateinit var clock: ClockProvider
    private val createdViewModels = mutableListOf<ViewModel>()

    @Before
    fun setUp() {
        Dispatchers.setMain(mainDispatcher)
        server = MockWebServer()
        server.start()
        context = ApplicationProvider.getApplicationContext()
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        val vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val eventBus = SessionEventBus()
        val authenticator = TokenAuthenticator(sessionVault, deviceProvider, eventBus)
        val headersInterceptor = MuhaasibHeadersInterceptor(sessionVault, deviceProvider)
        val apiProvider = MuhaasibApiProvider(
            sessionVault = sessionVault,
            headersInterceptor = headersInterceptor,
            tokenAuthenticator = authenticator,
        )
        val coordinator = SessionCacheCoordinator()
        repository = SuppliersAndPurchasesRepository(apiProvider, mainDispatcher)
        clock = FakeClockProvider(Instant.parse("2026-12-25T12:00:00Z").toEpochMilli())
        catalogueRepository = CatalogueAndInventoryRepository(
            apiProvider = apiProvider,
            productDao = db.productDao(),
            inventoryDao = db.inventoryDao(),
            syncMetadataDao = db.syncMetadataDao(),
            clock = clock,
            cacheCoordinator = coordinator,
            ioDispatcher = mainDispatcher,
        )
        barcodeRepository = BarcodeRepository(
            apiProvider = apiProvider,
            barcodeCacheDao = db.barcodeCacheDao(),
            inventoryDao = db.inventoryDao(),
            productDao = db.productDao(),
            syncMetadataDao = db.syncMetadataDao(),
            clock = clock,
            cacheCoordinator = coordinator,
            ioDispatcher = mainDispatcher,
        )
        networkMonitor = NetworkMonitor(context)
        val cm = context.getSystemService(Context.CONNECTIVITY_SERVICE) as? ConnectivityManager
        cm?.activeNetwork?.let { networkMonitor.networkCallback.onAvailable(it) }
        sessionVault.saveNewSession(sampleSession(isOwner = true))
    }

    @After
    fun tearDown() {
        val jobs = createdViewModels.mapNotNull { it.viewModelScope.coroutineContext[Job] }
        jobs.forEach { it.cancel() }
        runBlocking {
            withTimeoutOrNull(2_000) {
                jobs.forEach { it.join() }
            }
        }
        createdViewModels.clear()
        if (::db.isInitialized) db.close()
        server.shutdown()
        Dispatchers.resetMain()
    }

    private fun sampleSession(isOwner: Boolean): StoredSession = StoredSession(
        accessToken = "tok-1",
        refreshToken = "t1.ref-1",
        expiresAt = "2026-12-26T12:00:00Z",
        userId = "user-1",
        displayName = "Owner",
        tenantId = "tenant-1",
        allBranches = isOwner,
        branchIds = listOf("branch-1"),
        permissions = listOf("purchases:manage"),
        isOwner = isOwner,
        deviceId = "dev-1",
        activeBranchId = "branch-1",
        serverBaseUrl = server.url("/").toString(),
    )

    @Test
    fun purchaseInvoiceMath_matchesBackendProportionalAllocationAndGstSplit() {
        val preview = PurchaseInvoiceMath.calculate(
            lines = listOf(
                PurchaseInvoiceLineMathInput(BigDecimal("1"), BigDecimal("100"), gstRate = BigDecimal("0")),
                PurchaseInvoiceLineMathInput(BigDecimal("1"), BigDecimal("500"), gstRate = BigDecimal("0")),
                PurchaseInvoiceLineMathInput(BigDecimal("1"), BigDecimal("200"), gstRate = BigDecimal("0")),
            ),
            freight = BigDecimal("1.00"),
            purchaseDiscount = BigDecimal("1.00"),
            headerNonCreditableTax = BigDecimal("0.50"),
            otherAdjustments = BigDecimal("-1.00"),
        )
        assertNotNull(preview)
        assertEquals(BigDecimal("0.12"), preview!!.lines[0].allocatedFreight)
        assertEquals(BigDecimal("0.63"), preview.lines[1].allocatedFreight)
        assertEquals(BigDecimal("0.25"), preview.lines[2].allocatedFreight)
        assertEquals(BigDecimal("1.00"), preview.lines.fold(BigDecimal.ZERO) { a, l -> a.add(l.allocatedFreight) })

        // Mixed ITC vs non-creditable + line discount + printed bill variance
        val mixed = PurchaseInvoiceMath.calculate(
            lines = listOf(
                PurchaseInvoiceLineMathInput(BigDecimal("2"), BigDecimal("500"), lineDiscount = BigDecimal("100"), gstRate = BigDecimal("18"), isTaxCreditable = true),
                PurchaseInvoiceLineMathInput(BigDecimal("1"), BigDecimal("1000"), gstRate = BigDecimal("12"), isTaxCreditable = false),
            ),
            printedBillTotal = BigDecimal("2182.50"),
            amountPaid = BigDecimal("500.00"),
        )
        assertNotNull(mixed)
        assertEquals(BigDecimal("1900.00"), mixed!!.subtotal)
        assertEquals(BigDecimal("162.00"), mixed.creditableTaxTotal)
        assertEquals(BigDecimal("120.00"), mixed.nonCreditableTaxTotal)
        assertEquals(BigDecimal("2020.00"), mixed.totalLandedCost)
        assertEquals(BigDecimal("450.00"), mixed.lines[0].recognizedUnitCost)
        assertEquals(BigDecimal("1120.00"), mixed.lines[1].recognizedUnitCost)
        assertEquals(BigDecimal("2182.00"), mixed.totalAmount)
        assertEquals(BigDecimal("0.50"), mixed.roundOffVariance)
        assertEquals(BigDecimal("1682.00"), mixed.outstandingAmount)
    }

    @Test
    fun purchaseInvoiceMath_zeroSubtotalFallsBackToQuantity() {
        val zero = PurchaseInvoiceMath.calculate(
            lines = listOf(
                PurchaseInvoiceLineMathInput(BigDecimal("1"), BigDecimal("0")),
                PurchaseInvoiceLineMathInput(BigDecimal("3"), BigDecimal("100"), lineDiscount = BigDecimal("300")),
            ),
            freight = BigDecimal("100.00"),
        )
        assertNotNull(zero)
        assertEquals(BigDecimal("25.00"), zero!!.lines[0].allocatedFreight)
        assertEquals(BigDecimal("75.00"), zero.lines[1].allocatedFreight)
        assertEquals(BigDecimal("100.00"), zero.totalLandedCost)
    }

    @Test
    fun purchaseInvoiceMath_hugeQtyAndAmount_doesNotThrowArithmeticException() {
        val huge = BigDecimal("999999999999999999999")
        val preview = PurchaseInvoiceMath.calculate(
            lines = listOf(
                PurchaseInvoiceLineMathInput(qty = huge, purchaseRate = huge, gstRate = BigDecimal("18")),
                PurchaseInvoiceLineMathInput(qty = BigDecimal("10"), purchaseRate = BigDecimal("100"), gstRate = BigDecimal("18")),
            ),
            freight = BigDecimal("1000.00"),
            purchaseDiscount = BigDecimal("50.00"),
        )
        assertNotNull(preview)
        assertEquals(
            BigDecimal("1000.00"),
            preview!!.lines.fold(BigDecimal.ZERO) { a, l -> a.add(l.allocatedFreight) },
        )

        val zeroHuge = PurchaseInvoiceMath.calculate(
            lines = listOf(
                PurchaseInvoiceLineMathInput(qty = huge, purchaseRate = BigDecimal.ZERO),
                PurchaseInvoiceLineMathInput(qty = huge, purchaseRate = BigDecimal.ZERO),
            ),
            freight = BigDecimal("100.00"),
        )
        assertNotNull(zeroHuge)
        assertEquals(
            BigDecimal("100.00"),
            zeroHuge!!.lines.fold(BigDecimal.ZERO) { a, l -> a.add(l.allocatedFreight) },
        )

        assertEquals(Long.MAX_VALUE, PurchaseInvoiceMath.toPaise(BigDecimal("99999999999999999999999999")))
    }

    @Test
    fun viewModel_multiLineValidation_duplicateOverride_andRetryKeyDiscipline() = runBlocking {
        db.productDao().replaceAllWithSync(
            listOf(
                ProductCacheEntity(
                    id = "prod-1",
                    name = "Phone A",
                    category = "Phones",
                    sellPrice = BigDecimal("1000"),
                    purchasePrice = BigDecimal("600"),
                    gstRate = BigDecimal("18"),
                    isTaxable = true,
                    hsnCode = "8517",
                    description = null,
                    isActive = true,
                    lastSyncedAtEpochMs = clock.nowEpochMs(),
                ),
            ),
            clock.nowEpochMs(),
            db.syncMetadataDao(),
        )

        val invoiceCalls = AtomicInteger(0)
        val seenKeys = CopyOnWriteArrayList<String>()
        val seenBodies = CopyOnWriteArrayList<String>()

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    request.method == "POST" && path == "/api/purchases/invoices" -> {
                        request.getHeader("Idempotency-Key")?.let(seenKeys::add)
                        seenBodies.add(request.body.readUtf8())
                        when (invoiceCalls.incrementAndGet()) {
                            1 -> MockResponse().setResponseCode(503).setBody("""{"code":"service_unavailable","title":"Temp"}""")
                            2 -> MockResponse().setResponseCode(409).setBody("""{"code":"duplicate_supplier_invoice","title":"Dup"}""")
                            else -> MockResponse().setResponseCode(200).setBody(
                                """{"id":"inv-99","branchId":"branch-1","purchaseDate":"2026-12-25","documentClassification":"INVOICED","supplierInvoiceNo":"DUP-1","financialYear":"26-27","totalAmount":1416.00,"amountPaid":0.00,"outstandingAmount":1416.00,"rowVersion":1,"lines":[]}""",
                            )
                        }
                    }
                    request.method == "GET" && path == "/api/products/barcodes" ->
                        MockResponse().setResponseCode(200).setBody("[]")
                    request.method == "GET" && path == "/api/cash/accounts" ->
                        MockResponse().setResponseCode(200).setBody("[]")
                    else ->
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                }
            }
        }

        val vm = SuppliersViewModel(repository, catalogueRepository, sessionVault, networkMonitor, clock, barcodeRepository)
        createdViewModels += vm
        withTimeout(5_000) { vm.uiState.first { it.products.isNotEmpty() } }

        vm.openNewPurchaseInvoiceDialog()
        val line1Id = vm.uiState.value.purchaseInvoiceFormDraft!!.lines.first().localId
        vm.selectProductForInvoiceLine(
            line1Id,
            PickerProductItem(
                productId = "prod-1",
                productName = "Phone A",
                hsnCode = "8517",
                gstRate = BigDecimal("18"),
                purchasePrice = BigDecimal("600"),
            ),
        )
        vm.addPurchaseInvoiceLine()
        val line2Id = vm.uiState.value.purchaseInvoiceFormDraft!!.lines[1].localId
        vm.selectProductForInvoiceLine(
            line2Id,
            PickerProductItem(
                productId = "prod-1",
                productName = "Phone A",
                hsnCode = "8517",
                gstRate = BigDecimal("18"),
                purchasePrice = BigDecimal("600"),
            ),
        )

        // Cross-line duplicate IMEI rejected client-side
        vm.updatePurchaseInvoiceLine(line1Id) { it.copy(imeisText = "IMEI-111") }
        vm.updatePurchaseInvoiceLine(line2Id) { it.copy(imeisText = "imei-111") }
        vm.submitPurchaseInvoice()
        assertEquals("duplicate_imei", vm.uiState.value.purchaseInvoiceFormDraft?.error?.code)

        // Clear IMEIs, set INVOICED + invoice no
        vm.updatePurchaseInvoiceLine(line1Id) { it.copy(imeisText = "") }
        vm.updatePurchaseInvoiceLine(line2Id) { it.copy(imeisText = "") }
        vm.updatePurchaseInvoiceDraft {
            it.copy(documentClassification = PurchaseDocumentClassifications.INVOICED, supplierInvoiceNo = "DUP-1")
        }

        // Call 1: 503 preserves idempotency key and marks unresolved
        vm.submitPurchaseInvoice()
        val after503 = withTimeout(5_000) {
            vm.uiState.first { it.purchaseInvoiceFormDraft?.isSubmitting == false && it.purchaseInvoiceFormDraft?.error != null }
        }
        assertTrue(after503.purchaseInvoiceFormDraft!!.hasUnresolvedAttempt)
        val firstKey = after503.purchaseInvoiceFormDraft!!.idempotencyKey

        // Call 2: retry reuses same key, server replies 409 duplicate_supplier_invoice -> rotates key & reveals override UI
        vm.submitPurchaseInvoice()
        val afterDup = withTimeout(5_000) {
            vm.uiState.first { it.purchaseInvoiceFormDraft?.isSubmitting == false && it.purchaseInvoiceFormDraft?.duplicateDetected == true }
        }
        assertEquals(firstKey, seenKeys[1])
        assertNotEquals(firstKey, afterDup.purchaseInvoiceFormDraft!!.idempotencyKey)

        // Owner override requires reason
        vm.submitPurchaseInvoice()
        assertEquals("duplicate_override_reason_required", vm.uiState.value.purchaseInvoiceFormDraft?.error?.code)

        // Owner provides override reason -> succeeds
        vm.updatePurchaseInvoiceDraft { it.copy(duplicateOverrideReason = "Verified revised bill with supplier") }
        vm.submitPurchaseInvoice()
        withTimeout(5_000) { vm.uiState.first { it.purchaseInvoiceFormDraft == null } }
        assertTrue(seenBodies.last().contains("Verified revised bill with supplier"))
    }

    @Test
    fun viewModel_offlinePurchaseInvoice_isBlocked() = runBlocking {
        val offlineMonitor = NetworkMonitor(context)
        offlineMonitor.networkCallback.onUnavailable()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse =
                MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
        }
        val vm = SuppliersViewModel(repository, catalogueRepository, sessionVault, offlineMonitor, clock, barcodeRepository)
        createdViewModels += vm
        vm.openNewPurchaseInvoiceDialog()
        vm.submitPurchaseInvoice()
        assertEquals("offline_not_allowed", vm.uiState.value.purchaseInvoiceFormDraft?.error?.code)
        assertNull(vm.uiState.value.unresolvedPurchaseInvoiceDraft)
    }

    @Test
    fun compose_rendersInvoiceRowWithLineCountAndOverrideBadge() {
        val state = SuppliersUiState(
            activeTab = SuppliersTab.PURCHASES,
            purchaseInvoices = listOf(
                PurchaseInvoiceSummaryItemDto(
                    id = "inv-1",
                    supplierName = "Metro Distributors",
                    supplierInvoiceNo = "MET-2026-44",
                    purchaseDate = "2026-12-25",
                    documentClassification = PurchaseDocumentClassifications.INVOICED,
                    lineCount = 4,
                    totalAmount = BigDecimal("12500.00"),
                    amountPaid = BigDecimal("2500.00"),
                    outstandingAmount = BigDecimal("10000.00"),
                    duplicateOverrideReason = "Approved revision",
                ),
            ),
            purchaseInvoicesTotalCount = 1,
        )

        composeRule.setContent {
            MuhaasibTheme {
                SuppliersAndPurchasesScreen(
                    state = state,
                    activeBranchName = "Main Shop",
                    onSelectTab = {},
                    onRefreshAll = {},
                    onSyncProducts = {},
                    onSupplierSearchChanged = {},
                    onSearchSuppliers = {},
                    onLoadMoreSuppliers = {},
                    onOpenCreateSupplier = {},
                    onOpenEditSupplier = {},
                    onUpdateSupplierForm = {},
                    onDismissSupplierForm = {},
                    onSubmitSupplierForm = {},
                    onOpenSupplierDetail = {},
                    onCloseSupplierDetail = {},
                    onSetLedgerTypeFilter = {},
                    onLoadMoreSupplierTxns = {},
                    onOpenRecordTransaction = {},
                    onUpdateTransactionDraft = {},
                    onDismissTransactionDialog = {},
                    onDiscardTransactionRetry = {},
                    onSubmitTransaction = {},
                    onRequestTransactionApproval = {},
                    onSetPurchaseBranchScoped = {},
                    onSetPurchaseClassificationFilter = {},
                    onLoadMorePurchases = {},
                    onOpenNewPurchase = {},
                    onUpdatePurchaseDraft = {},
                    onSetPurchaseDraftAttachment = { _, _, _, _ -> },
                    onReportAttachmentError = {},
                    onDismissPurchaseDialog = {},
                    onDiscardPurchaseRetry = {},
                    onSubmitPurchase = {},
                    onRequestPurchaseApproval = {},
                    onOpenPurchaseDetail = {},
                    onClosePurchaseDetail = {},
                    onUploadDetailAttachment = { _, _, _, _ -> },
                    onRetryDetailAttachment = {},
                    onOpenReclassifyDialog = {},
                    onUpdateReclassifyDraft = {},
                    onDismissReclassifyDialog = {},
                    onDiscardReclassifyRetry = {},
                    onSubmitReclassify = {},
                    onSelectReturnsSupplier = {},
                    onRefreshReturns = {},
                    onLoadMoreReturns = {},
                    onOpenCreateReturn = {},
                    onUpdateReturnDraft = {},
                    onAddReturnLine = {},
                    onRemoveReturnLine = {},
                    onUpdateReturnLine = { _, _ -> },
                    onDismissReturnDialog = {},
                    onSubmitReturn = {},
                    onPrintReturnNotePdf = {},
                    onArchiveReturnNotePdf = {},
                    onDismissSuppliersError = {},
                    onDismissSupplierDetailError = {},
                    onDismissPurchasesError = {},
                    onDismissPurchaseDetailError = {},
                    onDismissReturnsError = {},
                    onDismissActionError = {},
                )
            }
        }

        composeRule.onNodeWithText("MET-2026-44").assertIsDisplayed()
        composeRule.onNodeWithText("4 item(s)", substring = true).assertIsDisplayed()
        composeRule.onNodeWithText("Duplicate Override").assertIsDisplayed()
    }

}
