package com.muhaasib.app

import android.content.Context
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.api.generated.models.ReturnLineInput
import com.muhaasib.app.api.generated.models.StockInCommand
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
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
import com.muhaasib.app.data.repository.LandedCostMath
import com.muhaasib.app.data.repository.PurchaseDocumentClassifications
import com.muhaasib.app.data.repository.PurchaseItemDto
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.data.repository.SupplierDto
import com.muhaasib.app.data.repository.SupplierPaymentModes
import com.muhaasib.app.data.repository.SupplierReturnSettlementTypes
import com.muhaasib.app.data.repository.SupplierTransactionTypes
import com.muhaasib.app.data.repository.SuppliersAndPurchasesRepository
import com.muhaasib.app.ui.navigation.AppRoutes
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.navigation.ModuleCatalog
import com.muhaasib.app.ui.navigation.ModuleId
import com.muhaasib.app.ui.suppliers.PurchaseClassificationFilter
import com.muhaasib.app.ui.suppliers.SupplierEvent
import com.muhaasib.app.ui.suppliers.SuppliersAndPurchasesScreen
import com.muhaasib.app.ui.suppliers.SuppliersTab
import com.muhaasib.app.ui.suppliers.SuppliersUiState
import com.muhaasib.app.ui.suppliers.SuppliersViewModel
import com.muhaasib.app.ui.suppliers.parseImeiList
import com.muhaasib.app.ui.suppliers.parseSignedMoney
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
import java.time.Instant
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.atomic.AtomicInteger

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class SuppliersRepositoryAndViewModelTests {

    @get:Rule
    val composeRule = createComposeRule()

    private val mainDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var context: Context
    private lateinit var db: MuhaasibDatabase
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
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
        val authenticator = TokenAuthenticator(
            sessionVault = sessionVault,
            deviceIdentityProvider = deviceProvider,
            sessionEventBus = eventBus,
        )
        apiProvider = MuhaasibApiProvider(
            sessionVault,
            MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            authenticator,
        )
        clock = FakeClockProvider(
            currentEpochMs = Instant.parse("2026-12-24T10:00:00Z").toEpochMilli(),
        )
        val cacheCoordinator = SessionCacheCoordinator()
        networkMonitor = NetworkMonitor(context)
        repository = SuppliersAndPurchasesRepository(apiProvider, mainDispatcher)
        catalogueRepository = CatalogueAndInventoryRepository(
            apiProvider = apiProvider,
            productDao = db.productDao(),
            inventoryDao = db.inventoryDao(),
            syncMetadataDao = db.syncMetadataDao(),
            clock = clock,
            cacheCoordinator = cacheCoordinator,
            ioDispatcher = mainDispatcher,
        )
        barcodeRepository = BarcodeRepository(
            apiProvider = apiProvider,
            barcodeCacheDao = db.barcodeCacheDao(),
            inventoryDao = db.inventoryDao(),
            productDao = db.productDao(),
            syncMetadataDao = db.syncMetadataDao(),
            clock = clock,
            cacheCoordinator = cacheCoordinator,
            ioDispatcher = mainDispatcher,
        )
        sessionVault.saveNewSession(sampleSession(isOwner = true, permissions = listOf(BackendPermissions.PURCHASES_MANAGE)))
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

    private fun sampleSession(
        isOwner: Boolean,
        permissions: List<String>,
        branchId: String = "branch-1",
    ) = StoredSession(
        accessToken = "tok-123",
        refreshToken = "t1.ref-123",
        expiresAt = "2026-12-25T12:00:00Z",
        userId = "user-1",
        displayName = "Owner",
        tenantId = "t-1",
        allBranches = isOwner,
        branchIds = listOf(branchId),
        permissions = permissions,
        isOwner = isOwner,
        deviceId = "dev-1",
        activeBranchId = branchId,
        serverBaseUrl = server.url("/").toString(),
    )

    @Test
    fun moduleCatalog_exposesSuppliersPurchasesRouteWithoutWaveBBadge() {
        val item = ModuleCatalog.all.first { it.id == ModuleId.SUPPLIERS_PURCHASES }
        assertEquals(AppRoutes.SUPPLIERS_PURCHASES, item.route)
        assertNull(item.waveBadgeRes)
        assertTrue(item.isAvailable)
        assertTrue(ModuleCatalog.isVisibleTo(item, sampleSession(isOwner = true, permissions = emptyList())))
        assertTrue(ModuleCatalog.isVisibleTo(item, sampleSession(isOwner = false, permissions = listOf(BackendPermissions.PURCHASES_MANAGE))))
        assertFalse(ModuleCatalog.isVisibleTo(item, sampleSession(isOwner = false, permissions = listOf(BackendPermissions.POS_CHECKOUT))))
    }

    @Test
    fun landedCostMath_andParsingHelpers_useExactBigDecimal() {
        val preview = LandedCostMath.calculate(
            qty = BigDecimal("4"),
            purchaseRate = BigDecimal("1000.00"),
            freight = BigDecimal("200.00"),
            purchaseDiscount = BigDecimal("100.00"),
            nonCreditableTax = BigDecimal("50.00"),
            otherAdjustments = BigDecimal("-50.00"),
            amountPaid = BigDecimal("1500.00"),
        )
        assertNotNull(preview)
        assertEquals(BigDecimal("4000.00"), preview!!.baseTotal)
        assertEquals(BigDecimal("4100.00"), preview.totalLandedCost)
        assertEquals(BigDecimal("1025.00"), preview.recognizedUnitCost)
        assertEquals(BigDecimal("2600.00"), preview.outstandingAmount)

        assertNull(
            LandedCostMath.calculate(
                qty = BigDecimal("1"),
                purchaseRate = BigDecimal("100.00"),
                purchaseDiscount = BigDecimal("500.00"),
            ),
        )
        assertEquals(BigDecimal("-12.50"), parseSignedMoney("-12.5"))
        assertNull(parseSignedMoney("abc"))
        assertEquals(listOf("111", "222", "333"), parseImeiList("111, 222\n333;"))
    }

    @Test
    fun purchaseItemDto_handlesUnsigned32BitRowVersionSafely() {
        val overflowPurchase = PurchaseItemDto(
            id = "p-1",
            rowVersion = 3_000_000_000L,
        )
        assertNull(overflowPurchase.toExpectedRowVersionIntOrNull())

        val safePurchase = PurchaseItemDto(
            id = "p-2",
            rowVersion = 42L,
        )
        assertEquals(42, safePurchase.toExpectedRowVersionIntOrNull())
    }

    @Test
    fun repository_coversAllSuppliersPurchasesAndReturnsEndpoints() = runBlocking {
        val recorded = CopyOnWriteArrayList<RecordedRequest>()
        val validPdf = "%PDF-1.4\n%test\n".toByteArray()
        val pngBytes = byteArrayOf(0x89.toByte(), 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                recorded.add(request)
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    request.method == "GET" && path == "/api/suppliers" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"sup-1","name":"Apex Distributors","phone":"9876543210"}],"totalCount":1,"page":1,"pageSize":30}""",
                        )
                    request.method == "GET" && path == "/api/suppliers/sup-1" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"id":"sup-1","name":"Apex Distributors","phone":"9876543210"}""",
                        )
                    request.method == "POST" && path == "/api/suppliers" ->
                        MockResponse().setResponseCode(201).setBody("""{"id":"sup-2"}""")
                    request.method == "PUT" && path == "/api/suppliers/sup-1" ->
                        MockResponse().setResponseCode(204)
                    request.method == "GET" && path == "/api/suppliers/sup-1/ledger" ->
                        MockResponse().setResponseCode(200).setBody("""{"supplierId":"sup-1","balance":12500.50}""")
                    request.method == "GET" && path == "/api/suppliers/sup-1/transactions" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"t-1","supplierId":"sup-1","type":"ReturnCredit","amount":500.00,"txnDate":"2026-12-24","referenceNo":"RET-001","refId":"ret-1"}],"totalCount":1,"page":1,"pageSize":30}""",
                        )
                    request.method == "POST" && path == "/api/suppliers/sup-1/transactions" ->
                        MockResponse().setResponseCode(200).setBody("""{"id":"t-2"}""")
                    request.method == "POST" && path == "/api/purchases" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"purchaseId":"pur-1","newStockQty":10,"totalAmount":4100.00,"amountPaid":1500.00,"outstandingAmount":2600.00,"documentClassification":"INVOICED"}""",
                        )
                    request.method == "GET" && path == "/api/purchases" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"pur-1","productId":"prod-1","qty":4,"purchaseRate":1000.00,"totalAmount":4100.00,"amountPaid":1500.00,"outstandingAmount":2600.00,"documentClassification":"UNBILLED","rowVersion":3000000000}],"totalCount":1,"page":1,"pageSize":30}""",
                        )
                    request.method == "GET" && path == "/api/purchases/unbilled" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"pur-2","productId":"prod-1","qty":2,"purchaseRate":500.00,"totalAmount":1000.00,"documentClassification":"UNBILLED"}],"totalCount":1,"page":1,"pageSize":30}""",
                        )
                    request.method == "POST" && path == "/api/purchases/pur-2/reclassify-document" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"id":"pur-2","documentClassification":"INVOICED","supplierInvoiceNo":"INV-99","reclassificationReason":"Bill arrived"}""",
                        )
                    request.method == "POST" && path == "/api/purchases/pur-1/attachments" ->
                        MockResponse().setResponseCode(200).setBody("""{"id":"att-1","originalFileName":"inv.png"}""")
                    request.method == "GET" && path == "/api/purchases/pur-1/attachments" ->
                        MockResponse().setResponseCode(200).setBody("""[{"id":"att-1","originalFileName":"inv.png"}]""")
                    request.method == "POST" && path == "/api/supplier-returns" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"returnId":"ret-2","returnNumber":"RET-002","totalAmount":900.00}""",
                        )
                    request.method == "GET" && path == "/api/supplier-returns" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"ret-cash","branchId":"branch-1","returnNumber":"RET-CASH","returnDate":"2026-12-24","supplierId":"sup-1","supplierName":"Apex Distributors","totalQty":1,"totalAmount":900.00,"settlementType":"CashRefund","reason":"Damaged"}],"totalCount":1,"page":1,"pageSize":30}""",
                        )
                    request.method == "GET" && path == "/api/supplier-returns/ret-2/note.pdf" ->
                        MockResponse().setResponseCode(200)
                            .addHeader("Content-Type", "application/pdf")
                            .setBody(okio.Buffer().write(validPdf))
                    request.method == "POST" && path == "/api/supplier-returns/ret-2/note/archive" ->
                        MockResponse().setResponseCode(200).setBody("""{"id":"att-ret-1","originalFileName":"return-RET-002.pdf"}""")
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        // Suppliers
        assertEquals("Apex Distributors", (repository.listSuppliers() as AppResult.Success).value.items.first().name)
        assertEquals("sup-1", (repository.getSupplierById("sup-1") as AppResult.Success).value.id)
        assertEquals("sup-2", (repository.createSupplier("Beta Traders") as AppResult.Success).value)
        assertTrue(repository.updateSupplier("sup-1", "Apex Updated") is AppResult.Success)
        assertEquals(BigDecimal("12500.50"), (repository.getSupplierPayable("sup-1") as AppResult.Success).value.balance)
        assertEquals("ret-1", (repository.getSupplierTransactions("sup-1", type = "ReturnCredit") as AppResult.Success).value.items.first().refId)
        assertEquals(
            "t-2",
            (repository.recordSupplierTransaction(
                supplierId = "sup-1",
                type = SupplierTransactionTypes.PAYMENT,
                amount = BigDecimal("2500"),
                paymentMode = SupplierPaymentModes.CASH,
                branchId = "branch-1",
                idempotencyKey = "idem-txn-1",
            ) as AppResult.Success).value,
        )

        // Purchases (incl. rowVersion > Int.MAX_VALUE decoded safely)
        val stockInRes = repository.stockInPurchase(
            branchId = "branch-1",
            command = StockInCommand(
                productId = "prod-1",
                qty = BigDecimal("4"),
                purchaseRate = BigDecimal("1000.00"),
                supplierId = "sup-1",
                purchaseDate = "2026-12-24",
                supplierInvoiceNo = "INV-1",
                freight = BigDecimal("200.00"),
                purchaseDiscount = BigDecimal("100.00"),
                amountPaid = BigDecimal("1500.00"),
                paymentMode = SupplierPaymentModes.CASH,
                documentClassification = PurchaseDocumentClassifications.INVOICED,
            ),
            idempotencyKey = "idem-pur-1",
        )
        assertTrue(stockInRes is AppResult.Success)
        val allPurchases = (repository.listPurchases() as AppResult.Success).value
        assertEquals(3_000_000_000L, allPurchases.items.first().rowVersion)
        assertNull(allPurchases.items.first().toExpectedRowVersionIntOrNull())

        val unbilled = (repository.listPurchases(documentClassification = PurchaseDocumentClassifications.UNBILLED) as AppResult.Success).value
        assertEquals("pur-2", unbilled.items.first().id)

        val reclass = (repository.reclassifyPurchaseDocument("pur-2", "INV-99", "Bill arrived", expectedRowVersion = 5) as AppResult.Success).value
        assertEquals("INVOICED", reclass.documentClassification)

        val uploaded = (repository.uploadPurchaseAttachment("pur-1", "inv.png", "image/png", pngBytes) as AppResult.Success).value
        assertEquals("att-1", uploaded.id)
        val attachments = (repository.listPurchaseAttachments("pur-1") as AppResult.Success).value
        assertEquals(1, attachments.size)

        // Invalid magic bytes rejected client-side before hitting network
        val badUpload = repository.uploadPurchaseAttachment("pur-1", "fake.png", "image/png", "not-png".toByteArray())
        assertTrue(badUpload is AppResult.Failure)
        assertEquals("attachment_magic_bytes_mismatch", (badUpload as AppResult.Failure).error.code)

        // Supplier Returns
        val createdReturn = (repository.createSupplierReturn(
            branchId = "branch-1",
            supplierId = "sup-1",
            returnDate = "2026-12-24",
            lines = listOf(
                ReturnLineInput(
                    productId = "prod-1",
                    itemName = "Widget",
                    qty = BigDecimal("1"),
                    purchasePrice = BigDecimal("900.00"),
                    returnRate = BigDecimal("900.00"),
                ),
            ),
            settlementType = SupplierReturnSettlementTypes.CASH_REFUND,
            reason = "Damaged",
            idempotencyKey = "idem-ret-1",
        ) as AppResult.Success).value
        assertEquals("RET-002", createdReturn.returnNumber)

        val listedReturns = (repository.listSupplierReturns(supplierId = "sup-1") as AppResult.Success).value
        assertEquals(1, listedReturns.totalCount)
        assertEquals("CashRefund", listedReturns.items.first().settlementType)
        assertEquals("ret-cash", listedReturns.items.first().id)

        val pdfBytes = (repository.downloadReturnNotePdf("ret-2") as AppResult.Success).value
        assertTrue(pdfBytes.contentEquals(validPdf))
        val archived = (repository.archiveReturnNotePdf("ret-2") as AppResult.Success).value
        assertEquals("att-ret-1", archived.id)

        // Verify idempotency keys & branch headers
        val txnReq = recorded.first { it.method == "POST" && it.requestUrl?.encodedPath == "/api/suppliers/sup-1/transactions" }
        assertEquals("idem-txn-1", txnReq.getHeader("Idempotency-Key"))
        assertEquals("branch-1", txnReq.getHeader("X-Branch-Id"))
        val purReq = recorded.first { it.method == "POST" && it.requestUrl?.encodedPath == "/api/purchases" }
        assertEquals("idem-pur-1", purReq.getHeader("Idempotency-Key"))
        assertEquals("branch-1", purReq.getHeader("X-Branch-Id"))
    }

    @Test
    fun downloadReturnNotePdf_rejectsNonPdfPayload() = runBlocking {
        server.enqueue(MockResponse().setResponseCode(200).setBody("<html>not a pdf</html>"))
        val res = repository.downloadReturnNotePdf("ret-bad")
        assertTrue(res is AppResult.Failure)
        assertEquals("invalid_pdf_response", (res as AppResult.Failure).error.code)
    }

    @Test
    fun viewModel_handlesApprovalRequired_andPreservesIdempotencyKeyOnUncertainFailure() = runBlocking {
        val txnPostAttempts = AtomicInteger(0)
        val seenKeys = CopyOnWriteArrayList<String>()

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    request.method == "GET" && path == "/api/suppliers" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"sup-1","name":"Apex"}],"totalCount":1,"page":1,"pageSize":30}""",
                        )
                    request.method == "GET" && path == "/api/purchases" ->
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                    request.method == "GET" && path == "/api/cash/accounts" ->
                        MockResponse().setResponseCode(200).setBody("""[]""")
                    request.method == "GET" && path == "/api/approvals" ->
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":50}""")
                    request.method == "POST" && path == "/api/suppliers/sup-1/transactions" -> {
                        request.getHeader("Idempotency-Key")?.let(seenKeys::add)
                        when (txnPostAttempts.incrementAndGet()) {
                            1 -> MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Transient"}""")
                            2 -> MockResponse().setResponseCode(422).setBody(
                                """{"code":"supplier_payment_approval_required","title":"Owner approval required"}""",
                            )
                            else -> MockResponse().setResponseCode(200).setBody("""{"id":"txn-ok"}""")
                        }
                    }
                    request.method == "POST" && path == "/api/approvals" ->
                        MockResponse().setResponseCode(201).setBody("""{"id":"app-1","operationType":"SupplierPaymentThreshold"}""")
                    else -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                }
            }
        }

        val vm = SuppliersViewModel(repository, catalogueRepository, sessionVault, networkMonitor, clock, barcodeRepository)
        createdViewModels += vm
        withTimeout(5_000) {
            vm.uiState.first { it.suppliers.isNotEmpty() }
        }
        val supplier = vm.uiState.value.suppliers.first()
        vm.openRecordTransactionDialog(supplier)
        vm.updateTransactionDraft { it.copy(amountText = "50000") }

        // Attempt 1: 500 server error -> preserves idempotency key & marks unresolved
        vm.submitTransaction()
        val afterFirst = withTimeout(5_000) {
            vm.uiState.first { it.transactionDraft?.isSubmitting == false && it.transactionDraft?.error != null }
        }
        val keyAfter500 = afterFirst.transactionDraft!!.idempotencyKey
        assertTrue(afterFirst.transactionDraft!!.hasUnresolvedAttempt)

        // Edits are locked while unresolved attempt is pending
        vm.updateTransactionDraft { it.copy(amountText = "99999") }
        assertEquals("50000", vm.uiState.value.transactionDraft!!.amountText)

        // Dismissing & reopening restores the unresolved attempt and original key
        vm.dismissTransactionDialog()
        assertNull(vm.uiState.value.transactionDraft)
        assertEquals(keyAfter500, vm.uiState.value.unresolvedTransactionsBySupplier[supplier.id]?.idempotencyKey)
        vm.openRecordTransactionDialog(supplier)
        assertEquals(keyAfter500, vm.uiState.value.transactionDraft!!.idempotencyKey)
        assertEquals("50000", vm.uiState.value.transactionDraft!!.amountText)

        // Attempt 2: 422 approval required -> rotates key (pre-commit rejection) & enables approval button
        vm.submitTransaction()
        val afterSecond = withTimeout(5_000) {
            vm.uiState.first { it.transactionDraft?.needsOwnerApproval == true && it.transactionDraft?.isSubmitting == false }
        }
        assertEquals(keyAfter500, seenKeys[0])
        assertEquals(keyAfter500, seenKeys[1])
        assertNotEquals(keyAfter500, afterSecond.transactionDraft!!.idempotencyKey)

        // Request owner approval
        vm.requestApprovalForTransactionDraft()
        withTimeout(5_000) {
            vm.uiState.first { it.transactionDraft?.isRequestingApproval == false && it.transactionDraft?.error == null }
        }
        assertTrue(vm.uiState.value.transactionDraft?.needsOwnerApproval == true)
    }

    @Test
    fun viewModel_cashRefundReturnAppearsInSessionList_andPurchaseValidationEnforcesInvoiceNo() = runBlocking {
        db.productDao().replaceAllWithSync(
            listOf(
                ProductCacheEntity(
                    id = "prod-1",
                    name = "Phone X",
                    category = "Phones",
                    sellPrice = BigDecimal("15000.00"),
                    purchasePrice = BigDecimal("12000.00"),
                    gstRate = BigDecimal("18.00"),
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

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    request.method == "GET" && path == "/api/suppliers" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"sup-1","name":"Apex"}],"totalCount":1,"page":1,"pageSize":30}""",
                        )
                    request.method == "POST" && path == "/api/supplier-returns" ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"returnId":"ret-cash-1","returnNumber":"RET-CASH-1","totalAmount":12000.00}""",
                        )
                    request.method == "GET" && path == "/api/supplier-returns" ->
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                    request.method == "GET" && path == "/api/suppliers/sup-1/transactions" ->
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                    else -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                }
            }
        }

        val vm = SuppliersViewModel(repository, catalogueRepository, sessionVault, networkMonitor, clock, barcodeRepository)
        createdViewModels += vm
        withTimeout(5_000) {
            vm.uiState.first { it.suppliers.isNotEmpty() && it.products.isNotEmpty() }
        }

        // Purchase validation: INVOICED requires invoice number
        vm.openNewPurchaseDialog()
        vm.updatePurchaseDraft {
            it.copy(documentClassification = PurchaseDocumentClassifications.INVOICED, supplierInvoiceNo = "")
        }
        vm.submitPurchase()
        assertEquals("supplier_invoice_no_required", vm.uiState.value.purchaseFormDraft?.error?.code)
        vm.dismissPurchaseDialog()

        // CashRefund return appears immediately in visibleReturns even when ledger returns empty
        vm.selectTab(SuppliersTab.RETURNS)
        vm.openCreateReturnDialog("sup-1")
        vm.updateReturnDraft {
            it.copy(settlementType = SupplierReturnSettlementTypes.CASH_REFUND)
        }
        vm.updateReturnLine(vm.uiState.value.returnDraft!!.lines.first().localId) {
            it.copy(itemName = "Phone X", qtyText = "1", returnRateText = "12000")
        }
        vm.submitSupplierReturn()
        val afterReturn = withTimeout(5_000) {
            vm.uiState.first { it.returnDraft == null && it.visibleReturns.isNotEmpty() }
        }
        assertEquals("RET-CASH-1", afterReturn.visibleReturns.first().returnNumber)
        assertTrue(afterReturn.visibleReturns.first().isSessionCreated)
    }

    @Test
    fun repository_paginatesAllSupplierPaymentApprovals_andPinsAttachmentBranch() = runBlocking {
        val seenUploadBranches = CopyOnWriteArrayList<String?>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    request.method == "GET" && path == "/api/approvals" -> {
                        val page = request.requestUrl?.queryParameter("page")?.toIntOrNull() ?: 1
                        if (page == 1) {
                            MockResponse().setResponseCode(200).setBody(
                                """{"items":[{"id":"app-1","operationType":"SupplierPaymentThreshold"}],"totalCount":2,"page":1,"pageSize":1}""",
                            )
                        } else {
                            MockResponse().setResponseCode(200).setBody(
                                """{"items":[{"id":"app-2","operationType":"SupplierPaymentThreshold"}],"totalCount":2,"page":2,"pageSize":1}""",
                            )
                        }
                    }
                    request.method == "POST" && path == "/api/purchases/pur-9/attachments" -> {
                        seenUploadBranches.add(request.getHeader("X-Branch-Id"))
                        MockResponse().setResponseCode(200).setBody("""{"id":"att-9","originalFileName":"inv.png"}""")
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val approvals = (repository.listAllSupplierPaymentApprovals(pageSize = 1) as AppResult.Success).value
        assertEquals(listOf("app-1", "app-2"), approvals.map { it.id })

        val pngBytes = byteArrayOf(0x89.toByte(), 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00)
        assertTrue(repository.uploadPurchaseAttachment("pur-9", "inv.png", "image/png", pngBytes, branchId = "branch-origin") is AppResult.Success)
        assertEquals(listOf("branch-origin"), seenUploadBranches)
    }

    @Test
    fun viewModel_staleReclassifyRefreshesPurchaseAndRotatesKey_andFilterChangeClearsOldRows() = runBlocking {
        val reclassKeys = CopyOnWriteArrayList<String>()
        val reclassVersions = CopyOnWriteArrayList<String>()
        val purchaseListCalls = AtomicInteger(0)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    request.method == "GET" && path == "/api/suppliers" ->
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                    request.method == "GET" && path == "/api/cash/accounts" ->
                        MockResponse().setResponseCode(200).setBody("""[]""")
                    request.method == "GET" && path == "/api/approvals" ->
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}""")
                    request.method == "GET" && path == "/api/purchases" -> {
                        val cls = request.requestUrl?.queryParameter("DocumentClassification")
                        if (cls == "INVOICED") {
                            MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Boom"}""")
                        } else {
                            val v = if (purchaseListCalls.incrementAndGet() == 1) 3 else 9
                            MockResponse().setResponseCode(200).setBody(
                                """{"items":[{"id":"pur-1","branchId":"branch-1","productId":"prod-1","qty":1,"purchaseRate":100.00,"purchaseDate":"2026-12-24","documentClassification":"UNBILLED","rowVersion":$v}],"totalCount":5,"page":1,"pageSize":30}""",
                            )
                        }
                    }
                    request.method == "GET" && path == "/api/purchases/unbilled" ->
                        MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Boom"}""")
                    request.method == "POST" && path == "/api/purchases/pur-1/reclassify-document" -> {
                        request.getHeader("Idempotency-Key")?.let(reclassKeys::add)
                        reclassVersions.add(request.body.readUtf8())
                        if (reclassKeys.size == 1) {
                            MockResponse().setResponseCode(409).setBody("""{"code":"purchase_stale_state","title":"Stale"}""")
                        } else {
                            MockResponse().setResponseCode(200).setBody("""{"id":"pur-1","documentClassification":"INVOICED","supplierInvoiceNo":"INV-77","reclassificationReason":"Arrived","rowVersion":10}""")
                        }
                    }
                    else -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                }
            }
        }

        val vm = SuppliersViewModel(repository, catalogueRepository, sessionVault, networkMonitor, clock, barcodeRepository)
        createdViewModels += vm
        val loaded = withTimeout(5_000) { vm.uiState.first { it.purchases.isNotEmpty() } }
        val purchase = loaded.purchases.first()
        assertTrue(loaded.purchasesHasMore)

        // Stale reclassification refreshes rowVersion (3 -> 9) and rotates idempotencyKey
        vm.openReclassifyDialog(purchase)
        vm.updateReclassifyDraft { it.copy(supplierInvoiceNo = "INV-77", reason = "Arrived") }
        vm.submitReclassify()
        val afterStale = withTimeout(5_000) {
            vm.uiState.first { it.reclassifyDraft?.isSubmitting == false && it.reclassifyDraft?.error?.code == "purchase_stale_state" }
        }
        assertEquals(9L, afterStale.reclassifyDraft!!.purchase.rowVersion)
        assertNotEquals(reclassKeys[0], afterStale.reclassifyDraft!!.idempotencyKey)
        vm.submitReclassify()
        withTimeout(5_000) { vm.uiState.first { it.reclassifyDraft == null } }
        assertTrue(reclassVersions[1].contains("\"expectedRowVersion\":9"))

        // Switching filter to failing INVOICED clears old rows and disables pagination
        vm.setPurchaseClassificationFilter(PurchaseClassificationFilter.INVOICED)
        val afterFilterFail = withTimeout(5_000) {
            vm.uiState.first { !it.isLoadingPurchases && it.purchasesError != null }
        }
        assertTrue(afterFilterFail.purchases.isEmpty())
        assertFalse(afterFilterFail.purchasesHasMore)
    }

    @Test
    fun composeScreen_rendersCopyDetailsOnErrorBanner() {
        composeRule.setContent {
            MuhaasibTheme {
                SuppliersAndPurchasesScreen(
                    state = SuppliersUiState(
                        activeTab = SuppliersTab.PURCHASES,
                        purchaseClassificationFilter = PurchaseClassificationFilter.ALL,
                        purchasesError = ApiError(
                            code = "purchases_failed",
                            message = "Could not load purchases.",
                            correlationId = "corr-86",
                        ),
                    ),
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
                    onSubmitReclassify = {},
                    onSelectReturnsSupplier = {},
                    onRefreshReturns = {},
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

        composeRule.onNodeWithText("Could not load purchases.").assertIsDisplayed()
        composeRule.onNodeWithText(context.getString(R.string.error_copy_details)).assertIsDisplayed()
    }
}
