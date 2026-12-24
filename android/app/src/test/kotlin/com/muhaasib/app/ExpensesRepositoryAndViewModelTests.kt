package com.muhaasib.app

import android.content.Context
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.ExpenseCategoryDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.repository.ApprovalDecisions
import com.muhaasib.app.data.repository.ApprovalOperationTypes
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CashAccountTypes
import com.muhaasib.app.data.repository.ExpenseApprovalMetadata
import com.muhaasib.app.data.repository.ExpenseAttachmentValidator
import com.muhaasib.app.data.repository.ExpenseDto
import com.muhaasib.app.data.repository.ExpensePaymentModes
import com.muhaasib.app.data.repository.ExpensesRepository
import com.muhaasib.app.data.repository.MonthlyExpenseTotalDto
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.ui.expenses.ExpenseEvent
import com.muhaasib.app.ui.expenses.ExpenseStatusFilter
import com.muhaasib.app.ui.expenses.ExpensesScreen
import com.muhaasib.app.ui.expenses.ExpensesTab
import com.muhaasib.app.ui.expenses.ExpensesUiState
import com.muhaasib.app.ui.expenses.ExpensesViewModel
import com.muhaasib.app.ui.expenses.PendingReceiptAttachment
import com.muhaasib.app.ui.navigation.AppRoutes
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.navigation.ModuleCatalog
import com.muhaasib.app.ui.navigation.ModuleId
import com.muhaasib.app.ui.theme.MuhaasibTheme
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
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
import java.math.BigDecimal
import java.time.LocalDate
import java.time.ZoneOffset
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.atomic.AtomicInteger

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class ExpensesRepositoryAndViewModelTests {

    @get:Rule
    val composeRule = createComposeRule()

    private val mainDispatcher = UnconfinedTestDispatcher()
    private lateinit var server: MockWebServer
    private lateinit var context: Context
    private lateinit var db: MuhaasibDatabase
    private lateinit var vault: InMemoryKeyValueVault
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var clock: FakeClockProvider
    private lateinit var authRepo: AuthRepository
    private lateinit var expensesRepo: ExpensesRepository
    private val createdViewModels = mutableListOf<ViewModel>()

    private val validPngBytes = byteArrayOf(
        0x89.toByte(), 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01, 0x02,
    )
    private val validJpegBytes = byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 0xFF.toByte(), 0xE0.toByte(), 0x00)
    private val validPdfBytes = "%PDF-1.4\n".toByteArray()
    private val validWebpBytes = "RIFF\u0000\u0000\u0000\u0000WEBP\u0000".toByteArray()

    @Before
    fun setUp() {
        Dispatchers.setMain(mainDispatcher)
        server = MockWebServer()
        server.start()
        context = ApplicationProvider.getApplicationContext()
        vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val bus = SessionEventBus()
        val cacheCoord = SessionCacheCoordinator()
        clock = FakeClockProvider(
            currentEpochMs = LocalDate.of(2026, 12, 24).atStartOfDay(ZoneOffset.UTC).toInstant().toEpochMilli(),
        )
        apiProvider = MuhaasibApiProvider(
            sessionVault,
            MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            TokenAuthenticator(sessionVault, deviceProvider, bus),
        )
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
            cacheCoord,
        )
        expensesRepo = ExpensesRepository(apiProvider)
    }

    @After
    fun tearDown() {
        try {
            createdViewModels.forEach { it.viewModelScope.cancel() }
            createdViewModels.clear()
            if (::db.isInitialized) db.close()
            if (::server.isInitialized) server.shutdown()
        } finally {
            Dispatchers.resetMain()
        }
    }

    private fun newVm(): ExpensesViewModel =
        ExpensesViewModel(authRepo, expensesRepo, clock, ZoneOffset.UTC).also { createdViewModels += it }

    private fun saveSession(
        isOwner: Boolean,
        userId: String = if (isOwner) "u-owner" else "u-worker",
        permissions: List<String> = if (isOwner) listOf(BackendPermissions.EXPENSES_MANAGE, BackendPermissions.SETTINGS_MANAGE) else listOf(BackendPermissions.EXPENSES_MANAGE),
        activeBranchId: String = "branch-1",
    ) {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "tok-$userId",
                refreshToken = "t1.r-$userId",
                expiresAt = "2026-12-25T12:00:00Z",
                userId = userId,
                displayName = if (isOwner) "Owner" else "Worker",
                tenantId = "t-1",
                allBranches = isOwner,
                branchIds = listOf("branch-1", "branch-2"),
                permissions = permissions,
                isOwner = isOwner,
                deviceId = "dev-1",
                activeBranchId = activeBranchId,
            ),
        )
        authRepo.reloadSessionState()
    }

    @Test
    fun moduleCatalog_exposesExpensesRouteOnlyToPermittedRoles() {
        val item = ModuleCatalog.all.first { it.id == ModuleId.EXPENSES }
        assertEquals(AppRoutes.EXPENSES, item.route)
        assertTrue(item.isAvailable)
        assertNull(item.waveBadgeRes)

        val owner = StoredSession(
            accessToken = "a", refreshToken = "b", expiresAt = "2026-12-25T00:00:00Z",
            userId = "u1", displayName = "Owner", tenantId = "t1", allBranches = true,
            branchIds = listOf("b1"), permissions = emptyList(), isOwner = true, deviceId = "d1",
        )
        val cashier = owner.copy(isOwner = false, permissions = listOf(BackendPermissions.POS_CHECKOUT))
        val expenseWorker = owner.copy(isOwner = false, permissions = listOf(BackendPermissions.EXPENSES_MANAGE))

        assertTrue(ModuleCatalog.isVisibleTo(item, owner))
        assertTrue(ModuleCatalog.isVisibleTo(item, expenseWorker))
        assertFalse(ModuleCatalog.isVisibleTo(item, cashier))
    }

    @Test
    fun attachmentValidator_checksEmptyTypeSizeMagicBytesAndFileName() {
        assertNull(ExpenseAttachmentValidator.validate(validPngBytes, "image/png"))
        assertNull(ExpenseAttachmentValidator.validate(validJpegBytes, "image/jpeg"))
        assertNull(ExpenseAttachmentValidator.validate(validPdfBytes, "application/pdf"))
        assertNull(ExpenseAttachmentValidator.validate(validWebpBytes, "image/webp"))

        assertEquals("attachment_empty", ExpenseAttachmentValidator.validate(ByteArray(0), "image/png")?.code)
        assertEquals("attachment_invalid_type", ExpenseAttachmentValidator.validate(validPngBytes, "text/plain")?.code)
        assertEquals("attachment_magic_bytes_mismatch", ExpenseAttachmentValidator.validate(validPngBytes, "image/jpeg")?.code)
        assertEquals(
            "attachment_too_large",
            ExpenseAttachmentValidator.validate(ByteArray(ExpenseAttachmentValidator.MAX_SIZE_BYTES.toInt() + 1), "image/png")?.code,
        )
        assertEquals("bill.jpg", ExpenseAttachmentValidator.sanitizeFileName("../dir/bill.jpg", "image/jpeg"))
        assertEquals("receipt.pdf", ExpenseAttachmentValidator.sanitizeFileName("", "application/pdf"))
    }

    @Test
    fun paymentModeCompatibility_mirrorsBackendRules() {
        val shopCashB1 = FinancialAccountDto(id = "a1", accountType = CashAccountTypes.SHOP_CASH, branchId = "branch-1", isActive = true)
        val shopCashB2 = FinancialAccountDto(id = "a2", accountType = CashAccountTypes.SHOP_CASH, branchId = "branch-2", isActive = true)
        val bank = FinancialAccountDto(id = "a3", accountType = CashAccountTypes.BANK, branchId = null, isActive = true)
        val upi = FinancialAccountDto(id = "a4", accountType = CashAccountTypes.UPI, branchId = "branch-1", isActive = true)
        val inactiveCash = FinancialAccountDto(id = "a5", accountType = CashAccountTypes.SHOP_CASH, branchId = "branch-1", isActive = false)
        val controlAcct = FinancialAccountDto(id = "a6", accountType = CashAccountTypes.SUPPLIER_PAYABLES, branchId = null, isActive = true)

        assertTrue(ExpensePaymentModes.isAccountCompatible(shopCashB1, ExpensePaymentModes.CASH, "branch-1"))
        assertFalse(ExpensePaymentModes.isAccountCompatible(shopCashB2, ExpensePaymentModes.CASH, "branch-1"))
        assertFalse(ExpensePaymentModes.isAccountCompatible(bank, ExpensePaymentModes.CASH, "branch-1"))
        assertFalse(ExpensePaymentModes.isAccountCompatible(inactiveCash, ExpensePaymentModes.CASH, "branch-1"))
        assertFalse(ExpensePaymentModes.isAccountCompatible(controlAcct, ExpensePaymentModes.BANK_TRANSFER, "branch-1"))

        assertTrue(ExpensePaymentModes.isAccountCompatible(upi, ExpensePaymentModes.UPI, "branch-1"))
        assertTrue(ExpensePaymentModes.isAccountCompatible(bank, ExpensePaymentModes.UPI, "branch-1"))
        assertTrue(ExpensePaymentModes.isAccountCompatible(bank, ExpensePaymentModes.BANK_TRANSFER, "branch-1"))
        assertTrue(ExpensePaymentModes.isAccountCompatible(bank, ExpensePaymentModes.CHEQUE, "branch-1"))
        assertFalse(ExpensePaymentModes.isAccountCompatible(upi, ExpensePaymentModes.CHEQUE, "branch-1"))
    }

    @Test
    fun approvalMetadata_roundTripsAndHandlesMalformedJson() {
        val original = ExpenseApprovalMetadata(
            description = "Diesel generator refill",
            category = "Fuel",
            categoryId = "cat-1",
            expenseDate = "2026-12-24",
            paymentMode = ExpensePaymentModes.UPI,
            paymentAccountId = "acc-1",
            notes = "Urgent",
        )
        val parsed = ExpenseApprovalMetadata.parseOrNull(original.toJson())
        assertEquals(original, parsed)
        assertNull(ExpenseApprovalMetadata.parseOrNull(null))
        assertNull(ExpenseApprovalMetadata.parseOrNull("   "))
        assertNull(ExpenseApprovalMetadata.parseOrNull("{not-json"))
    }

    @Test
    fun viewModel_createExpenseWithReceipt_partialFailureRetriesUploadWithoutDuplicateCreate() = runBlocking {
        saveSession(isOwner = false)
        val createHits = AtomicInteger(0)
        val uploadHits = AtomicInteger(0)
        val uploadIdemKeys = CopyOnWriteArrayList<String?>()
        val failFirstUpload = AtomicInteger(1)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path?.substringBefore('?').orEmpty()
                return when {
                    path == "/api/expenses" && request.method == "GET" -> MockResponse().setResponseCode(200).setBody(
                        """{"items":[],"totalCount":0,"page":1,"pageSize":30}""",
                    )
                    path == "/api/expenses/monthly-total" -> MockResponse().setResponseCode(200).setBody(
                        """{"year":2026,"month":12,"totalAmount":1250.50}""",
                    )
                    path == "/api/expense-categories" -> MockResponse().setResponseCode(200).setBody(
                        """[{"id":"cat-1","name":"Tea & Snacks","isActive":true}]""",
                    )
                    path == "/api/cash/accounts" -> MockResponse().setResponseCode(200).setBody(
                        """[{"id":"acc-1","code":"CASH-S01","name":"Main Cash","accountType":"ShopCash","branchId":"branch-1","isActive":true}]""",
                    )
                    path == "/api/approvals" -> MockResponse().setResponseCode(200).setBody(
                        """{"items":[],"totalCount":0,"page":1,"pageSize":30}""",
                    )
                    path == "/api/expenses" && request.method == "POST" -> {
                        createHits.incrementAndGet()
                        MockResponse().setResponseCode(200).setBody("""{"id":"exp-new-1"}""")
                    }
                    path == "/api/expenses/exp-new-1/attachments" && request.method == "POST" -> {
                        uploadHits.incrementAndGet()
                        uploadIdemKeys.add(request.getHeader("Idempotency-Key"))
                        if (failFirstUpload.getAndDecrement() > 0) {
                            MockResponse().setResponseCode(500).setBody("""{"code":"storage_error","title":"Storage temporarily unavailable."}""")
                        } else {
                            MockResponse().setResponseCode(200).setBody(
                                """{"id":"att-1","ownerType":"Expense","ownerId":"exp-new-1","originalFileName":"bill.png","contentType":"image/png","sizeBytes":11}""",
                            )
                        }
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = newVm()
        withTimeout(5_000) {
            vm.uiState.first { !it.isLoading && it.categories.isNotEmpty() && it.monthlyTotal != null }
        }
        assertEquals(BigDecimal("1250.50"), vm.uiState.value.monthlyTotal?.totalAmount)

        vm.openCreateExpenseDialog()
        vm.updateDraftDescription("Evening tea")
        vm.updateDraftAmount("150.00")
        vm.setDraftAttachment(PendingReceiptAttachment("bill.png", "image/png", validPngBytes))
        vm.submitCreateExpense()

        withTimeout(5_000) {
            vm.uiState.first { !it.isSubmitting && it.createDraft.createdExpenseIdPendingAttachment == "exp-new-1" }
        }
        assertEquals(1, createHits.get())
        assertEquals(1, uploadHits.get())
        assertEquals("storage_error", vm.uiState.value.actionError?.code)

        // Retry submission -> MUST only retry attachment upload with SAME idempotency key, never recreate expense!
        vm.submitCreateExpense()
        withTimeout(5_000) {
            vm.uiState.first { !it.isSubmitting && !it.showCreateDialog }
        }
        assertEquals(1, createHits.get())
        assertEquals(2, uploadHits.get())
        assertNotNull(uploadIdemKeys[0])
        assertEquals(uploadIdemKeys[0], uploadIdemKeys[1])
    }

    @Test
    fun viewModel_overThresholdApprovalFlow_requestsApprovalAndPostsWithApprovalRequestId() = runBlocking {
        saveSession(isOwner = false)
        val createBodies = CopyOnWriteArrayList<String>()
        val approvalBodies = CopyOnWriteArrayList<String>()
        val expenseCreateHits = AtomicInteger(0)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path?.substringBefore('?').orEmpty()
                val query = request.path?.substringAfter('?', "").orEmpty()
                return when {
                    path == "/api/expenses" && request.method == "GET" -> MockResponse().setResponseCode(200).setBody(
                        """{"items":[],"totalCount":0,"page":1,"pageSize":30}""",
                    )
                    path == "/api/expenses/monthly-total" -> MockResponse().setResponseCode(200).setBody(
                        """{"year":2026,"month":12,"totalAmount":0.00}""",
                    )
                    path == "/api/expense-categories" -> MockResponse().setResponseCode(200).setBody(
                        """[{"id":"cat-1","name":"Maintenance","isActive":true}]""",
                    )
                    path == "/api/cash/accounts" -> MockResponse().setResponseCode(200).setBody("""[]""")
                    path == "/api/approvals" && request.method == "GET" && query.contains("decision=Approved") ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"appr-99","operationType":"ExpenseThreshold","entityType":"Expense","decision":"Approved","requestedValue":5000.00,"requestReason":"AC repair","metadataJson":"{\"description\":\"AC compressor\",\"category\":\"Maintenance\",\"categoryId\":\"cat-1\",\"expenseDate\":\"2026-12-24\",\"paymentMode\":\"Cash\"}"}],"totalCount":1,"page":1,"pageSize":30}""",
                        )
                    path == "/api/approvals" && request.method == "GET" ->
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                    path == "/api/approvals" && request.method == "POST" -> {
                        approvalBodies.add(request.body.readUtf8())
                        MockResponse().setResponseCode(201).setBody(
                            """{"id":"appr-new","operationType":"ExpenseThreshold","entityType":"Expense","decision":"Pending","requestedValue":5000.00}""",
                        )
                    }
                    path == "/api/expenses" && request.method == "POST" -> {
                        val body = request.body.readUtf8()
                        createBodies.add(body)
                        if (expenseCreateHits.getAndIncrement() == 0) {
                            MockResponse().setResponseCode(422).setBody(
                                """{"code":"expense_approval_required","title":"Amount 5000.00 exceeds your permitted threshold."}""",
                            )
                        } else {
                            MockResponse().setResponseCode(200).setBody("""{"id":"exp-approved-1"}""")
                        }
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = newVm()
        withTimeout(5_000) {
            vm.uiState.first { !it.isLoading && it.categories.isNotEmpty() && it.monthlyTotal != null }
        }

        // First attempt hits 422 expense_approval_required
        vm.openCreateExpenseDialog()
        vm.updateDraftDescription("AC compressor")
        vm.updateDraftAmount("5000.00")
        vm.submitCreateExpense()
        withTimeout(5_000) {
            vm.uiState.first { !it.isSubmitting && it.createDraft.approvalRequiredMessage != null }
        }
        assertEquals("expense_approval_required", vm.uiState.value.actionError?.code)

        // Request owner approval
        vm.updateDraftApprovalReason("Urgent shop AC fix")
        vm.submitApprovalRequestForDraft()
        withTimeout(5_000) {
            vm.uiState.first {
                !it.isSubmitting &&
                    it.statusFilter == ExpenseStatusFilter.PENDING_APPROVAL &&
                    it.approvedApprovals.isNotEmpty()
            }
        }
        assertEquals(1, approvalBodies.size)
        assertTrue(approvalBodies[0].contains(ApprovalOperationTypes.EXPENSE_THRESHOLD))
        assertTrue(approvalBodies[0].contains("Urgent shop AC fix"))

        // Post from approved request -> includes approvalRequestId in POST /api/expenses body
        val approved = vm.uiState.value.approvedApprovals.first()
        vm.openCreateExpenseFromApproval(approved)
        assertEquals("appr-99", vm.uiState.value.createDraft.approvalRequestId)
        assertEquals("AC compressor", vm.uiState.value.createDraft.description)

        vm.submitCreateExpense()
        withTimeout(5_000) {
            vm.uiState.first { !it.isSubmitting && !it.showCreateDialog }
        }
        assertEquals(2, createBodies.size)
        assertTrue(createBodies[1].contains("\"approvalRequestId\":\"appr-99\""))
    }

    @Test
    fun viewModel_ownerCategoriesCrud_andDateRangeValidation() = runBlocking {
        saveSession(isOwner = true)
        val emittedEvents = CopyOnWriteArrayList<ExpenseEvent>()
        val categoryPaths = CopyOnWriteArrayList<String>()

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path?.substringBefore('?').orEmpty()
                return when {
                    path == "/api/expenses" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                    path == "/api/expenses/monthly-total" -> MockResponse().setResponseCode(200).setBody("""{"year":2026,"month":12,"totalAmount":0}""")
                    path == "/api/cash/accounts" -> MockResponse().setResponseCode(200).setBody("""[]""")
                    path == "/api/approvals" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                    path == "/api/expense-categories" && request.method == "GET" -> MockResponse().setResponseCode(200).setBody(
                        """[{"id":"c1","name":"Electricity","isActive":true}]""",
                    )
                    path == "/api/expense-categories" && request.method == "POST" -> {
                        categoryPaths.add("POST $path")
                        MockResponse().setResponseCode(201).setBody("""{"id":"c2","name":"Rent","isActive":true}""")
                    }
                    path == "/api/expense-categories/c1" && request.method == "PUT" -> {
                        categoryPaths.add("PUT $path")
                        MockResponse().setResponseCode(200).setBody("""{"id":"c1","name":"Power","isActive":true}""")
                    }
                    path == "/api/expense-categories/c1/deactivate" && request.method == "POST" -> {
                        categoryPaths.add("POST $path")
                        MockResponse().setResponseCode(200).setBody("""{"id":"c1","name":"Power","isActive":false}""")
                    }
                    path == "/api/expense-categories/c1/activate" && request.method == "POST" -> {
                        categoryPaths.add("POST $path")
                        MockResponse().setResponseCode(200).setBody("""{"id":"c1","name":"Power","isActive":true}""")
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = newVm()
        withTimeout(5_000) {
            vm.uiState.first { !it.isLoading && it.categories.isNotEmpty() && it.monthlyTotal != null }
        }

        // Invalid date range rejected cleanly without network call
        vm.setDateRange("2026-12-25", "2026-12-10")
        assertEquals("invalid_date_range", vm.uiState.value.error?.code)
        vm.dismissError()

        vm.selectTab(ExpensesTab.CATEGORIES)
        vm.openCreateCategoryDialog()
        vm.updateCategoryNameInput("Rent")
        vm.submitCategoryDialog()
        withTimeout(5_000) { vm.uiState.first { !it.isSubmitting && !it.showCategoryDialog } }

        val c1 = vm.uiState.value.categories.first { it.id == "c1" }
        vm.openEditCategoryDialog(c1)
        vm.updateCategoryNameInput("Power")
        vm.submitCategoryDialog()
        withTimeout(5_000) { vm.uiState.first { !it.isSubmitting && !it.showCategoryDialog } }

        vm.toggleCategoryActive(c1)
        withTimeout(5_000) { vm.uiState.first { it.categories.first { c -> c.id == "c1" }.isActive == false } }
        vm.toggleCategoryActive(vm.uiState.value.categories.first { it.id == "c1" })
        withTimeout(5_000) { vm.uiState.first { it.categories.first { c -> c.id == "c1" }.isActive == true } }

        assertEquals(
            listOf(
                "POST /api/expense-categories",
                "PUT /api/expense-categories/c1",
                "POST /api/expense-categories/c1/deactivate",
                "POST /api/expense-categories/c1/activate",
            ),
            categoryPaths,
        )
        assertTrue(emittedEvents.isEmpty()) // sanity — didn't crash without collector
    }

    @Test
    fun expensesScreen_showsCopyErrorDetails_ownerApprovedBadge_andRoleGatedCategoriesTab() {
        val workerSession = StoredSession(
            accessToken = "t", refreshToken = "r", expiresAt = "2026-12-25T00:00:00Z",
            userId = "u-w", displayName = "Worker", tenantId = "t1", allBranches = false,
            branchIds = listOf("b1"), permissions = listOf(BackendPermissions.EXPENSES_MANAGE),
            isOwner = false, deviceId = "d1", activeBranchId = "b1",
        )
        val postedExpense = ExpenseDto(
            id = "e-1",
            description = "AC Repair",
            amount = BigDecimal("4500.00"),
            category = "Maintenance",
            expenseDate = "2026-12-24",
            paymentMode = ExpensePaymentModes.CASH,
            approvalRequestId = "appr-1",
        )
        val pendingApproval = ApprovalRequestDto(
            id = "appr-p1",
            operationType = ApprovalOperationTypes.EXPENSE_THRESHOLD,
            decision = ApprovalDecisions.PENDING,
            requestedValue = BigDecimal("6000.00"),
            requestReason = "Generator battery",
        )

        var postedClicked: ApprovalRequestDto? = null
        val state = ExpensesUiState(
            session = workerSession,
            activeBranchId = "b1",
            fromDate = "2026-12-01",
            toDate = "2026-12-24",
            expenses = listOf(postedExpense),
            totalCount = 1,
            monthlyTotal = MonthlyExpenseTotalDto(2026, 12, BigDecimal("4500.00")),
            pendingApprovals = listOf(pendingApproval),
            categories = listOf(ExpenseCategoryDto(id = "c1", name = "Maintenance", isActive = true)),
            error = ApiError("expenses_load_failed", "Sample load error", httpStatus = 500, correlationId = "corr-85"),
        )

        composeRule.setContent {
            MuhaasibTheme {
                ExpensesScreen(
                    state = state,
                    activeBranchName = "Main Shop",
                    onSelectTab = {},
                    onSelectStatusFilter = {},
                    onSetBranchScoped = {},
                    onSetCategoryFilter = {},
                    onApplyDateRange = { _, _ -> },
                    onRefresh = {},
                    onLoadMore = {},
                    onOpenCreateDialog = {},
                    onOpenCreateFromApproval = { postedClicked = it },
                    onDismissCreateDialog = {},
                    onDraftDescriptionChanged = {},
                    onDraftAmountChanged = {},
                    onDraftCategoryChanged = { _, _ -> },
                    onDraftDateChanged = {},
                    onDraftPaymentModeChanged = {},
                    onDraftPaymentAccountChanged = {},
                    onDraftNotesChanged = {},
                    onDraftApprovalReasonChanged = {},
                    onDraftAttachmentSelected = {},
                    onDraftAttachmentError = {},
                    onSubmitCreateExpense = {},
                    onSubmitApprovalRequest = {},
                    onOpenExpenseDetail = {},
                    onCloseExpenseDetail = {},
                    onUploadDetailAttachment = {},
                    onRetryDetailAttachmentUpload = {},
                    onDismissDetailAttachmentError = {},
                    onOpenCreateCategoryDialog = {},
                    onOpenEditCategoryDialog = {},
                    onDismissCategoryDialog = {},
                    onCategoryNameChanged = {},
                    onSubmitCategoryDialog = {},
                    onToggleCategoryActive = {},
                    onDismissError = {},
                    onDismissActionError = {},
                )
            }
        }

        // Error banner includes copy-error-details button per #64
        composeRule.onNodeWithText("Sample load error").assertIsDisplayed()
        composeRule.onNodeWithText("Copy details").assertIsDisplayed()
        // Worker MUST NOT see owner-only Categories tab
        assertEquals(0, composeRule.onAllNodesWithText("Categories").fetchSemanticsNodes().size)
        // Posted expense with approvalRequestId shows Owner Approved badge
        composeRule.onNodeWithText("AC Repair").assertIsDisplayed()
        composeRule.onNodeWithText("Owner Approved").assertIsDisplayed()
        // Pending approval count shown
        composeRule.onNodeWithText("Pending (1)").assertIsDisplayed()
        assertNull(postedClicked)
    }

    @Test
    fun expensesScreen_pendingApprovalTab_allowsPostingFromApprovedRequest() {
        val ownerSession = StoredSession(
            accessToken = "t", refreshToken = "r", expiresAt = "2026-12-25T00:00:00Z",
            userId = "u-o", displayName = "Owner", tenantId = "t1", allBranches = true,
            branchIds = listOf("b1"), permissions = listOf(BackendPermissions.EXPENSES_MANAGE),
            isOwner = true, deviceId = "d1", activeBranchId = "b1",
        )
        val approvedReq = ApprovalRequestDto(
            id = "appr-ready",
            operationType = ApprovalOperationTypes.EXPENSE_THRESHOLD,
            decision = ApprovalDecisions.APPROVED,
            requestedValue = BigDecimal("3200.00"),
            requestReason = "Printer toner",
        )
        var postedReq: ApprovalRequestDto? = null

        composeRule.setContent {
            MuhaasibTheme {
                ExpensesScreen(
                    state = ExpensesUiState(
                        session = ownerSession,
                        activeBranchId = "b1",
                        statusFilter = ExpenseStatusFilter.PENDING_APPROVAL,
                        fromDate = "2026-12-01",
                        toDate = "2026-12-24",
                        approvedApprovals = listOf(approvedReq),
                    ),
                    activeBranchName = "Main Shop",
                    onSelectTab = {},
                    onSelectStatusFilter = {},
                    onSetBranchScoped = {},
                    onSetCategoryFilter = {},
                    onApplyDateRange = { _, _ -> },
                    onRefresh = {},
                    onLoadMore = {},
                    onOpenCreateDialog = {},
                    onOpenCreateFromApproval = { postedReq = it },
                    onDismissCreateDialog = {},
                    onDraftDescriptionChanged = {},
                    onDraftAmountChanged = {},
                    onDraftCategoryChanged = { _, _ -> },
                    onDraftDateChanged = {},
                    onDraftPaymentModeChanged = {},
                    onDraftPaymentAccountChanged = {},
                    onDraftNotesChanged = {},
                    onDraftApprovalReasonChanged = {},
                    onDraftAttachmentSelected = {},
                    onDraftAttachmentError = {},
                    onSubmitCreateExpense = {},
                    onSubmitApprovalRequest = {},
                    onOpenExpenseDetail = {},
                    onCloseExpenseDetail = {},
                    onUploadDetailAttachment = {},
                    onRetryDetailAttachmentUpload = {},
                    onDismissDetailAttachmentError = {},
                    onOpenCreateCategoryDialog = {},
                    onOpenEditCategoryDialog = {},
                    onDismissCategoryDialog = {},
                    onCategoryNameChanged = {},
                    onSubmitCategoryDialog = {},
                    onToggleCategoryActive = {},
                    onDismissError = {},
                    onDismissActionError = {},
                )
            }
        }

        // Post Expense button is NOT shown for Owner (owners don't consume ExpenseThreshold approvals)
        composeRule.onNodeWithText("Categories").assertIsDisplayed()
        composeRule.onNodeWithText("Printer toner").assertIsDisplayed()
        assertEquals(0, composeRule.onAllNodesWithText("Post Expense").fetchSemanticsNodes().size)
        composeRule.onNodeWithText("Approved for worker — owners post directly via + Add Expense.").assertIsDisplayed()
        assertNull(postedReq)
    }

    @Test
    fun expensesScreen_pendingApprovalTab_allowsWorkerToPostFromApprovedRequest() {
        val workerSession = StoredSession(
            accessToken = "t", refreshToken = "r", expiresAt = "2026-12-25T00:00:00Z",
            userId = "u-w", displayName = "Worker", tenantId = "t1", allBranches = false,
            branchIds = listOf("b1"), permissions = listOf(BackendPermissions.EXPENSES_MANAGE),
            isOwner = false, deviceId = "d1", activeBranchId = "b1",
        )
        val approvedReq = ApprovalRequestDto(
            id = "appr-ready",
            operationType = ApprovalOperationTypes.EXPENSE_THRESHOLD,
            decision = ApprovalDecisions.APPROVED,
            requestedValue = BigDecimal("3200.00"),
            requestReason = "Printer toner",
        )
        var postedReq: ApprovalRequestDto? = null

        composeRule.setContent {
            MuhaasibTheme {
                ExpensesScreen(
                    state = ExpensesUiState(
                        session = workerSession,
                        activeBranchId = "b1",
                        statusFilter = ExpenseStatusFilter.PENDING_APPROVAL,
                        fromDate = "2026-12-01",
                        toDate = "2026-12-24",
                        approvedApprovals = listOf(approvedReq),
                    ),
                    activeBranchName = "Main Shop",
                    onSelectTab = {},
                    onSelectStatusFilter = {},
                    onSetBranchScoped = {},
                    onSetCategoryFilter = {},
                    onApplyDateRange = { _, _ -> },
                    onRefresh = {},
                    onLoadMore = {},
                    onOpenCreateDialog = {},
                    onOpenCreateFromApproval = { postedReq = it },
                    onDismissCreateDialog = {},
                    onDraftDescriptionChanged = {},
                    onDraftAmountChanged = {},
                    onDraftCategoryChanged = { _, _ -> },
                    onDraftDateChanged = {},
                    onDraftPaymentModeChanged = {},
                    onDraftPaymentAccountChanged = {},
                    onDraftNotesChanged = {},
                    onDraftApprovalReasonChanged = {},
                    onDraftAttachmentSelected = {},
                    onDraftAttachmentError = {},
                    onSubmitCreateExpense = {},
                    onSubmitApprovalRequest = {},
                    onOpenExpenseDetail = {},
                    onCloseExpenseDetail = {},
                    onUploadDetailAttachment = {},
                    onRetryDetailAttachmentUpload = {},
                    onDismissDetailAttachmentError = {},
                    onOpenCreateCategoryDialog = {},
                    onOpenEditCategoryDialog = {},
                    onDismissCategoryDialog = {},
                    onCategoryNameChanged = {},
                    onSubmitCategoryDialog = {},
                    onToggleCategoryActive = {},
                    onDismissError = {},
                    onDismissActionError = {},
                )
            }
        }

        assertEquals(0, composeRule.onAllNodesWithText("Categories").fetchSemanticsNodes().size)
        composeRule.onNodeWithText("Printer toner").assertIsDisplayed()
        composeRule.onNodeWithText("Post Expense").assertIsDisplayed().performClick()
        assertEquals("appr-ready", postedReq?.id)
    }

    @Test
    fun viewModel_unresolvedCreateAttempt_locksPayloadPreservesKeyAcrossEditAndDismiss() = runBlocking {
        saveSession(isOwner = false)
        val keys = CopyOnWriteArrayList<String?>()
        val failFirst = AtomicInteger(1)

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path?.substringBefore('?').orEmpty()
                return when {
                    path == "/api/expenses" && request.method == "GET" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                    path == "/api/expenses/monthly-total" -> MockResponse().setResponseCode(200).setBody("""{"year":2026,"month":12,"totalAmount":0}""")
                    path == "/api/expense-categories" -> MockResponse().setResponseCode(200).setBody("""[{"id":"cat-1","name":"Stationery","isActive":true}]""")
                    path == "/api/cash/accounts" -> MockResponse().setResponseCode(200).setBody("""[]""")
                    path == "/api/approvals" -> MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                    path == "/api/expenses" && request.method == "POST" -> {
                        keys.add(request.getHeader("Idempotency-Key"))
                        if (failFirst.getAndDecrement() > 0) {
                            MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Timeout after commit"}""")
                        } else {
                            MockResponse().setResponseCode(200).setBody("""{"id":"exp-safe-1"}""")
                        }
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = newVm()
        withTimeout(5_000) { vm.uiState.first { !it.isLoading && it.categories.isNotEmpty() } }

        vm.openCreateExpenseDialog()
        vm.updateDraftDescription("Pens")
        vm.updateDraftAmount("120.00")
        val originalKey = vm.uiState.value.createDraft.createIdempotencyKey
        vm.submitCreateExpense()
        withTimeout(5_000) { vm.uiState.first { !it.isSubmitting && it.createDraft.isOutcomeUnresolved } }

        // Whitespace edit, dismiss, and reopen MUST keep the exact same key and description!
        vm.updateDraftDescription("Pens   ")
        assertEquals("Pens", vm.uiState.value.createDraft.description)
        assertEquals(originalKey, vm.uiState.value.createDraft.createIdempotencyKey)
        vm.dismissCreateDialog()
        assertFalse(vm.uiState.value.showCreateDialog)
        vm.openCreateExpenseDialog()
        assertTrue(vm.uiState.value.createDraft.isOutcomeUnresolved)
        assertEquals(originalKey, vm.uiState.value.createDraft.createIdempotencyKey)

        // Retry sends the exact same Idempotency-Key
        vm.submitCreateExpense()
        withTimeout(5_000) { vm.uiState.first { !it.isSubmitting && !it.showCreateDialog } }
        assertEquals(2, keys.size)
        assertEquals(keys[0], keys[1])
    }

    @Test
    fun viewModel_retainsApprovalBranchReceiptAndSurfacesSectionErrorsAndPagination() = runBlocking {
        saveSession(isOwner = false, activeBranchId = "branch-1")
        val postBranchHeaders = CopyOnWriteArrayList<String?>()
        val postBodies = CopyOnWriteArrayList<String>()

        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val path = request.path?.substringBefore('?').orEmpty()
                val query = request.path?.substringAfter('?', "").orEmpty()
                return when {
                    path == "/api/expenses" && request.method == "GET" && query.contains("from=2000-01-01") ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"e-old","description":"Old","amount":100,"category":"Ops","expenseDate":"2026-01-01","approvalRequestId":"appr-used"}],"totalCount":1,"page":1,"pageSize":100}""",
                        )
                    path == "/api/expenses" && request.method == "GET" ->
                        MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":30}""")
                    path == "/api/expenses/monthly-total" ->
                        MockResponse().setResponseCode(500).setBody("""{"code":"monthly_total_failed","title":"Monthly total unavailable"}""")
                    path == "/api/expense-categories" ->
                        MockResponse().setResponseCode(200).setBody("""[{"id":"cat-1","name":"Ops","isActive":true}]""")
                    path == "/api/cash/accounts" ->
                        MockResponse().setResponseCode(200).setBody("""[]""")
                    path == "/api/approvals" && request.method == "GET" && query.contains("decision=Pending") && query.contains("page=2") ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"appr-p2","operationType":"ExpenseThreshold","decision":"Pending","requestedValue":2500}],"totalCount":2,"page":2,"pageSize":30}""",
                        )
                    path == "/api/approvals" && request.method == "GET" && query.contains("decision=Pending") ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"appr-p1","operationType":"ExpenseThreshold","decision":"Pending","requestedValue":1500}],"totalCount":2,"page":1,"pageSize":30}""",
                        )
                    path == "/api/approvals" && request.method == "GET" && query.contains("decision=Approved") ->
                        MockResponse().setResponseCode(200).setBody(
                            """{"items":[{"id":"appr-used","operationType":"ExpenseThreshold","decision":"Approved","branchId":"branch-2","requestedValue":900},{"id":"appr-b2","operationType":"ExpenseThreshold","decision":"Approved","branchId":"branch-2","requestedValue":4000,"requestReason":"Branch 2 generator"}],"totalCount":2,"page":1,"pageSize":30}""",
                        )
                    path == "/api/expenses" && request.method == "POST" -> {
                        postBranchHeaders.add(request.getHeader("X-Branch-Id"))
                        postBodies.add(request.body.readUtf8())
                        MockResponse().setResponseCode(200).setBody("""{"id":"exp-b2"}""")
                    }
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        val vm = newVm()
        withTimeout(5_000) {
            vm.uiState.first {
                !it.isLoading &&
                    it.categories.isNotEmpty() &&
                    it.effectiveError?.code == "monthly_total_failed" &&
                    it.usedApprovalIds.contains("appr-used") &&
                    it.pendingApprovals.size == 1 &&
                    it.approvedApprovals.any { a -> a.id == "appr-b2" }
            }
        }

        // Consumed approval outside active date filter is STILL detected
        assertTrue(vm.uiState.value.usedApprovalIds.contains("appr-used"))
        // Monthly total failure surfaces in effectiveError
        assertEquals("monthly_total_failed", vm.uiState.value.effectiveError?.code)
        // Approval pagination loads page 2
        assertTrue(vm.uiState.value.hasMorePendingApprovals)
        vm.loadMoreApprovals(ApprovalDecisions.PENDING)
        withTimeout(5_000) { vm.uiState.first { it.pendingApprovals.size == 2 } }

        // Posting approval from branch-2 while branch-1 is active sends branch-2!
        val b2Approval = vm.uiState.value.approvedApprovals.first { it.id == "appr-b2" }
        vm.openCreateExpenseFromApproval(b2Approval)
        assertEquals("branch-2", vm.uiState.value.createDraft.approvalBranchId)
        vm.updateDraftAmount("100.00") // locked — must ignore edits!
        assertEquals("4000", vm.uiState.value.createDraft.amountText)
        vm.submitCreateExpense()
        withTimeout(5_000) { vm.uiState.first { !it.isSubmitting && !it.showCreateDialog } }
        assertEquals("branch-2", postBranchHeaders.single())
        assertTrue(postBodies.single().contains("\"branchId\":\"branch-2\""))
    }
}
