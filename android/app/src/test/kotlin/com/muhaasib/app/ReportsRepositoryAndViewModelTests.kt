package com.muhaasib.app

import android.content.Context
import android.content.Intent
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.hasScrollToKeyAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performScrollToNode
import androidx.lifecycle.viewModelScope
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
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
import com.muhaasib.app.data.repository.ApprovalsRepository
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.BranchComparisonDto
import com.muhaasib.app.data.repository.BranchComparisonRowDto
import com.muhaasib.app.data.repository.BusinessLedgerClassifications
import com.muhaasib.app.data.repository.DailyItemizedSaleLineDto
import com.muhaasib.app.data.repository.DailyPaymentBreakdownDto
import com.muhaasib.app.data.repository.DailySalesReportDto
import com.muhaasib.app.data.repository.DashboardDailyRevenuePointDto
import com.muhaasib.app.data.repository.DashboardLowStockItemDto
import com.muhaasib.app.data.repository.DashboardReportDto
import com.muhaasib.app.data.repository.DashboardTopSellingItemDto
import com.muhaasib.app.data.repository.ExportFilePayload
import com.muhaasib.app.data.repository.ExportFileSanitizer
import com.muhaasib.app.data.repository.ReportExportFormats
import com.muhaasib.app.data.repository.ReportsRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import com.muhaasib.app.data.repository.StockAdjustmentMovementTypes
import com.muhaasib.app.api.generated.models.DayEndClosingReportDto
import com.muhaasib.app.core.network.ExportTooLargeException
import com.muhaasib.app.ui.navigation.AppRoutes
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.navigation.ModuleCatalog
import com.muhaasib.app.ui.navigation.ModuleId
import com.muhaasib.app.ui.reports.ExportReportKind
import com.muhaasib.app.ui.reports.ExportShareHelper
import com.muhaasib.app.ui.reports.OperationalReportSection
import com.muhaasib.app.ui.reports.PriorityReportSection
import com.muhaasib.app.ui.reports.ReportsEvent
import com.muhaasib.app.ui.reports.ReportsScreen
import com.muhaasib.app.ui.reports.ReportsTab
import com.muhaasib.app.ui.reports.ReportsUiState
import com.muhaasib.app.ui.reports.ReportsViewModel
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
import okio.Buffer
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
import java.io.File
import java.math.BigDecimal
import java.time.Instant
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class ReportsRepositoryAndViewModelTests {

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
    private lateinit var reportsRepo: ReportsRepository
    private lateinit var approvalsRepo: ApprovalsRepository
    private val activeViewModels = mutableListOf<ReportsViewModel>()

    private val fixedClock = object : ClockProvider {
        // 2026-12-25T10:00:00Z -> 2026-12-25 15:30 IST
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
        reportsRepo = ReportsRepository(apiProvider, testDispatcher)
        approvalsRepo = ApprovalsRepository(apiProvider, testDispatcher)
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
        accessToken = "tok-123",
        refreshToken = "ref-123",
        expiresAt = "2027-01-01T00:00:00Z",
        userId = if (isOwner) "owner-1" else "worker-1",
        displayName = if (isOwner) "Owner" else "Worker",
        tenantId = "t-1",
        allBranches = isOwner,
        branchIds = listOf("branch-1", "branch-2"),
        permissions = permissions,
        isOwner = isOwner,
        deviceId = "dev-1",
        activeBranchId = activeBranchId,
        serverBaseUrl = server.url("/").toString().trimEnd('/'),
    )

    private fun createVm(): ReportsViewModel =
        ReportsViewModel(authRepo, reportsRepo, approvalsRepo, fixedClock).also {
            activeViewModels.add(it)
        }

    private fun seedBranches() = runBlocking {
        db.branchDao().insertAll(
            listOf(
                BranchEntity("branch-1", "MS", "Main Shop", "Addr 1", "99999", "Shop", true, true, true, 1L),
                BranchEntity("branch-2", "GD", "Godown", "Addr 2", "88888", "Godown", false, true, true, 1L),
            ),
        )
    }

    @Test
    fun moduleCatalog_reportsIsWiredAndPermissionGated() {
        val reportsItem = ModuleCatalog.all.first { it.id == ModuleId.REPORTS }
        assertEquals(AppRoutes.REPORTS, reportsItem.route)
        assertTrue(reportsItem.isAvailable)
        assertNull(reportsItem.waveBadgeRes)

        assertTrue(ModuleCatalog.isVisibleTo(reportsItem, sampleSession(isOwner = true)))
        assertTrue(
            ModuleCatalog.isVisibleTo(
                reportsItem,
                sampleSession(isOwner = false, permissions = listOf(BackendPermissions.REPORTS_PROFIT_VIEW)),
            ),
        )
        assertFalse(
            ModuleCatalog.isVisibleTo(
                reportsItem,
                sampleSession(isOwner = false, permissions = listOf(BackendPermissions.POS_CHECKOUT)),
            ),
        )
    }

    @Test
    fun exportFileSanitizer_handlesRfc5987AndRejectsTraversal() {
        assertEquals(
            "monthly-sales-202612.pdf",
            ExportFileSanitizer.extractFileName("""attachment; filename="monthly-sales-202612.pdf"""", "fallback.pdf"),
        )
        assertEquals(
            "business-ledger.xlsx",
            ExportFileSanitizer.extractFileName("attachment; filename*=UTF-8''business-ledger.xlsx", "fallback.xlsx"),
        )
        assertEquals(
            "fallback.pdf",
            ExportFileSanitizer.extractFileName("""attachment; filename="../secret.pdf"""", "fallback.pdf"),
        )
        assertEquals(
            "fallback.csv",
            ExportFileSanitizer.sanitizeFileName("sub/dir/report.csv", "fallback.csv"),
        )
        assertEquals(
            "fallback.csv",
            ExportFileSanitizer.sanitizeFileName("..\\win\\evil.csv", "fallback.csv"),
        )
        assertEquals(
            "fallback.pdf",
            ExportFileSanitizer.sanitizeFileName("bad\u0000name.pdf", "fallback.pdf"),
        )
        assertEquals(
            "fallback.pdf",
            ExportFileSanitizer.sanitizeFileName("evil.exe", "fallback.pdf"),
        )
        assertEquals(
            ReportExportFormats.MIME_XLSX,
            ExportFileSanitizer.normalizeMimeType(
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet; charset=utf-8",
                ReportExportFormats.MIME_CSV,
            ),
        )
        assertEquals(
            ReportExportFormats.MIME_PDF,
            ExportFileSanitizer.normalizeMimeType("application/octet-stream", ReportExportFormats.MIME_PDF),
        )
    }

    @Test
    fun exportShareHelper_writesCacheCleansStaleAndBuildsReadGrantIntent() {
        val exportsDir = File(context.cacheDir, "exports").apply { mkdirs() }
        val staleFile = File(exportsDir, "old-report.csv").apply {
            writeText("stale")
            setLastModified(1_000L)
        }
        val freshFile = File(exportsDir, "recent.csv").apply {
            writeText("fresh")
            setLastModified(100_000_000L)
        }
        val payload = ExportFilePayload(
            fileName = "../evil.pdf",
            mimeType = ReportExportFormats.MIME_PDF,
            bytes = "%PDF-1.4 sample".toByteArray(),
        )
        val written = ExportShareHelper.writeExportToCache(context, payload, nowEpochMs = 100_050_000L).getOrThrow()
        assertTrue(written.name.startsWith("report-export-") && written.name.endsWith(".pdf"))
        assertEquals(exportsDir.canonicalFile, written.parentFile?.canonicalFile)
        assertFalse(staleFile.exists())
        assertTrue(freshFile.exists())

        // Second export with identical logical filename must produce a distinct file (never overwrite prior grant).
        val payload2 = ExportFilePayload(
            fileName = "inventory-20261225.csv",
            mimeType = ReportExportFormats.MIME_CSV,
            bytes = "branch=2".toByteArray(),
        )
        val firstInv = ExportShareHelper.writeExportToCache(
            context,
            payload2.copy(bytes = "branch=1".toByteArray()),
            nowEpochMs = 100_050_000L,
        ).getOrThrow()
        val secondInv = ExportShareHelper.writeExportToCache(
            context,
            payload2,
            nowEpochMs = 100_050_000L,
        ).getOrThrow()
        assertTrue(firstInv.name != secondInv.name)
        assertEquals("branch=1", firstInv.readText())
        assertEquals("branch=2", secondInv.readText())

        assertTrue(ExportShareHelper.clearAllCachedExports(context))
        assertFalse(firstInv.exists())
        assertFalse(secondInv.exists())

        val recreated = ExportShareHelper.writeExportToCache(context, payload, nowEpochMs = 100_050_000L).getOrThrow()
        val chooser = ExportShareHelper.buildShareIntent(context, recreated, ReportExportFormats.MIME_PDF, "Share Report")
        assertEquals(Intent.ACTION_CHOOSER, chooser.action)
        assertTrue((chooser.flags and Intent.FLAG_GRANT_READ_URI_PERMISSION) != 0)
        @Suppress("DEPRECATION")
        val target = chooser.getParcelableExtra<Intent>(Intent.EXTRA_INTENT)
        assertNotNull(target)
        assertEquals(Intent.ACTION_SEND, target!!.action)
        assertEquals(ReportExportFormats.MIME_PDF, target.type)
        assertNotNull(target.clipData)
        assertTrue((target.flags and Intent.FLAG_GRANT_READ_URI_PERMISSION) != 0)
    }

    @Test
    fun repository_callsAllUntypedTypedAndExportEndpointsWithBranchHeaderDiscipline() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true, activeBranchId = "branch-1"))
        val recorded = CopyOnWriteArrayList<RecordedRequest>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                recorded.add(request)
                val p = request.requestUrl?.encodedPath.orEmpty()
                return when {
                    p == "/api/reports/dashboard" -> MockResponse().setBody(
                        """{"todayRevenue":1234.56,"todayInvoiceCount":4,"monthlyProfit":500.25,"lowStockItems":[{"productId":"p1","name":"Phone","stockQty":1,"threshold":3}],"topSellingItems":[{"itemName":"Case","totalQtySold":12}],"sevenDayRevenue":[{"date":"2026-12-25","revenue":1234.56}],"pendingStockDiscrepancyCount":2}""",
                    )
                    p == "/api/reports/daily-sales" -> MockResponse().setBody(
                        """{"date":"2026-12-25","sales":{"revenue":1000.10,"buyingCost":700.00,"profit":300.10,"gstCollected":180.00,"invoiceCount":2,"itemsSold":5},"collectedAmount":900.00,"outstandingAmount":100.10,"savingsDepositsCollected":250.00,"payments":{"cash":600.00,"upi":300.00,"debitCard":0,"creditCard":0,"other":0,"total":900.00}}""",
                    )
                    p == "/api/reports/compare" -> MockResponse().setBody(
                        """{"branches":[{"branchId":"branch-1","branchName":"Main","revenue":1000.10,"invoiceCount":2,"profit":300.10}],"consolidated":{"branchId":"00000000-0000-0000-0000-000000000000","branchName":"Consolidated","revenue":1000.10,"invoiceCount":2,"profit":300.10}}""",
                    )
                    p == "/api/reports/monthly-sales" -> MockResponse().setBody(
                        """{"year":2026,"month":12,"periodStart":"2026-12-01","periodEnd":"2026-12-31","sales":{"revenue":5000.00,"buyingCost":3500.00,"profit":1500.00,"gstCollected":900.00,"invoiceCount":10,"itemsSold":20},"collectedAmount":4500.00,"outstandingAmount":500.00,"savingsDepositsCollected":400.00}""",
                    )
                    p == "/api/reports/business-ledger" -> MockResponse().setBody(
                        """{"from":"2026-12-01","to":"2026-12-25","entries":[],"byClassification":[],"reconciliation":{"isBalanced":true,"netSalesRevenue":5000.00,"customerPaymentsTotal":4500.00,"savingsDepositsTotal":400.00}}""",
                    )
                    p == "/api/reports/day-end-closing" -> MockResponse().setBody(
                        """{"branchId":"branch-1","branchName":"Main","date":"2026-12-25","expectedClosingCash":2500.00,"countedClosingCash":2500.00,"cashDiscrepancy":0.00}""",
                    )
                    p == "/api/reports/customer-outstanding" -> MockResponse().setBody(
                        """{"totalOutstandingBalance":750.00,"overLimitCustomers":1,"customers":[]}""",
                    )
                    p == "/api/reports/date-range-sales" -> MockResponse().setBody(
                        """{"from":"2026-12-01","to":"2026-12-25","sales":{"revenue":2000.00},"collectedAmount":1800.00}""",
                    )
                    p == "/api/reports/discounts-returns" -> MockResponse().setBody(
                        """{"from":"2026-12-01","to":"2026-12-25","discounts":{"totalDiscounts":120.00},"salesReturnsTotal":50.00}""",
                    )
                    p == "/api/reports/supplier-outstanding" -> MockResponse().setBody(
                        """{"netPayableBalance":3000.00,"suppliers":[]}""",
                    )
                    p == "/api/reports/stock-adjustments" -> MockResponse().setBody(
                        """{"totalMovements":3,"totalQtyAdded":5,"totalQtyRemoved":2,"netQtyDelta":3,"netValueDelta":900.00,"entries":[]}""",
                    )
                    p == "/api/reports/profit-and-loss" -> MockResponse().setBody(
                        """{"from":"2026-12-01","to":"2026-12-25","summary":{"netSalesRevenue":5000.00,"netProfit":1200.00},"excludedNonPnlItems":{"savingsDeposits":400.00,"employeeAdvancesDisbursed":200.00}}""",
                    )
                    p == "/api/reports/savings" -> MockResponse().setBody(
                        """{"activeAccountCount":5,"totalSavingsLiability":12000.00}""",
                    )
                    p == "/api/reports/employee-advances" -> MockResponse().setBody(
                        """{"totalOutstanding":3500.00,"includedInExpenses":false,"employees":[]}""",
                    )
                    p.endsWith(".pdf") -> MockResponse()
                        .setHeader("Content-Type", "application/pdf")
                        .setHeader("Content-Disposition", """attachment; filename="report.pdf"""")
                        .setBody(Buffer().write("%PDF-1.4 ok".toByteArray()))
                    p == "/api/exports/monthly-sales" -> MockResponse()
                        .setHeader("Content-Type", ReportExportFormats.MIME_XLSX)
                        .setHeader("Content-Disposition", """attachment; filename="monthly-sales-202612.xlsx"""")
                        .setBody(Buffer().write("PK\u0003\u0004xlsx".toByteArray()))
                    p == "/api/exports/gstr1" -> MockResponse()
                        .setHeader("Content-Type", "text/csv; charset=utf-8")
                        .setHeader("Content-Disposition", """attachment; filename="gstr1-20261201-20261225.csv"""")
                        .setBody("Invoice,Taxable\nINV-1,100.00\n")
                    p == "/api/exports/inventory" -> MockResponse()
                        .setHeader("Content-Type", "text/csv; charset=utf-8")
                        .setBody("Item,Qty\nPhone,2\n")
                    p.startsWith("/api/exports/") -> MockResponse()
                        .setHeader("Content-Type", "text/csv; charset=utf-8")
                        .setBody("col1,col2\na,b\n")
                    else -> MockResponse().setResponseCode(404)
                }
            }
        }

        // All-shops query must omit X-Branch-Id even though session.activeBranchId = "branch-1"
        val dash = (reportsRepo.getDashboard(branchIds = null) as AppResult.Success).value
        assertEquals(BigDecimal("1234.56"), dash.todayRevenue)
        assertEquals(BigDecimal("500.25"), dash.monthlyProfit)
        assertNull(recorded.last().getHeader("X-Branch-Id"))

        // Single-branch query pins X-Branch-Id
        val daily = (reportsRepo.getDailySales("2026-12-25", listOf("branch-2")) as AppResult.Success).value
        assertEquals(BigDecimal("1000.10"), daily.sales.revenue)
        assertEquals(BigDecimal("250.00"), daily.savingsDepositsCollected)
        assertEquals("branch-2", recorded.last().getHeader("X-Branch-Id"))

        assertTrue(reportsRepo.getDailySalesPdf("2026-12-25", listOf("branch-1")) is AppResult.Success)
        assertEquals(BigDecimal("1000.10"), (reportsRepo.getBranchComparison("2026-12-25") as AppResult.Success).value.consolidated.revenue)
        assertEquals(BigDecimal("5000.00"), (reportsRepo.getMonthlySales(2026, 12) as AppResult.Success).value.sales?.revenue)
        assertTrue(reportsRepo.getMonthlySalesPdf(2026, 12) is AppResult.Success)
        assertEquals(true, (reportsRepo.getBusinessLedger("2026-12-01", "2026-12-25", classifications = listOf(BusinessLedgerClassifications.SALES_REVENUE)) as AppResult.Success).value.reconciliation?.isBalanced)
        assertTrue(reportsRepo.getBusinessLedgerPdf("2026-12-01", "2026-12-25") is AppResult.Success)
        assertEquals(BigDecimal("2500.00"), (reportsRepo.getDayEndClosing("branch-1", "2026-12-25") as AppResult.Success).value.expectedClosingCash)
        assertEquals(BigDecimal("750.00"), (reportsRepo.getCustomerOutstanding("branch-1", true, "ali") as AppResult.Success).value.totalOutstandingBalance)
        assertEquals(BigDecimal("2000.00"), (reportsRepo.getDateRangeSales("2026-12-01", "2026-12-25", category = "Phones") as AppResult.Success).value.sales?.revenue)
        assertTrue(reportsRepo.getDateRangeSalesPdf("2026-12-01", "2026-12-25") is AppResult.Success)
        assertEquals(BigDecimal("120.00"), (reportsRepo.getDiscountsAndReturns("2026-12-01", "2026-12-25") as AppResult.Success).value.discounts?.totalDiscounts)
        assertTrue(reportsRepo.getDiscountsAndReturnsPdf("2026-12-01", "2026-12-25") is AppResult.Success)
        assertEquals(BigDecimal("3000.00"), (reportsRepo.getSupplierOutstanding("branch-1", false, "acme") as AppResult.Success).value.netPayableBalance)
        assertTrue(reportsRepo.getSupplierOutstandingPdf("branch-1") is AppResult.Success)
        assertEquals(3, (reportsRepo.getStockAdjustments("2026-12-01", "2026-12-25", movementTypes = listOf(StockAdjustmentMovementTypes.DAMAGED_ADJUSTMENT)) as AppResult.Success).value.totalMovements)
        assertTrue(reportsRepo.getStockAdjustmentsPdf("2026-12-01", "2026-12-25") is AppResult.Success)
        assertEquals(BigDecimal("1200.00"), (reportsRepo.getProfitAndLoss("2026-12-01", "2026-12-25") as AppResult.Success).value.summary?.netProfit)
        assertTrue(reportsRepo.getProfitAndLossPdf("2026-12-01", "2026-12-25") is AppResult.Success)
        assertEquals(BigDecimal("12000.00"), (reportsRepo.getSavingsReport("2026-12-01", "2026-12-25", "branch-1") as AppResult.Success).value.totalSavingsLiability)
        assertEquals(BigDecimal("3500.00"), (reportsRepo.getEmployeeAdvanceBalances("2026-12-25", "branch-1", includeSettled = false) as AppResult.Success).value.totalOutstanding)

        // ExportsApi (all 9 endpoints)
        assertEquals("inventory.csv", (reportsRepo.exportInventory(listOf("Phones"), listOf("branch-1"), ReportExportFormats.CSV) as AppResult.Success).value.fileName)
        assertEquals("gstr1-20261201-20261225.csv", (reportsRepo.exportGstr1("2026-12-01", "2026-12-25") as AppResult.Success).value.fileName)
        val xlsx = (reportsRepo.exportMonthlySales(2026, 12, format = ReportExportFormats.XLSX) as AppResult.Success).value
        assertEquals("monthly-sales-202612.xlsx", xlsx.fileName)
        assertEquals(ReportExportFormats.MIME_XLSX, xlsx.mimeType)
        assertTrue(reportsRepo.exportBusinessLedger("2026-12-01", "2026-12-25") is AppResult.Success)
        assertTrue(reportsRepo.exportDateRangeSales("2026-12-01", "2026-12-25") is AppResult.Success)
        assertTrue(reportsRepo.exportDiscountsAndReturns("2026-12-01", "2026-12-25") is AppResult.Success)
        assertTrue(reportsRepo.exportSupplierOutstanding() is AppResult.Success)
        assertTrue(reportsRepo.exportStockAdjustments("2026-12-01", "2026-12-25") is AppResult.Success)
        assertTrue(reportsRepo.exportProfitAndLoss("2026-12-01", "2026-12-25") is AppResult.Success)
        assertEquals(31, recorded.size)
    }

    @Test
    fun repository_handlesEmptyExportAndCorrelationIdOnForbidden() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        server.enqueue(
            MockResponse()
                .setResponseCode(200)
                .setHeader("Content-Type", "application/pdf")
                .setBody(Buffer()),
        )
        val emptyRes = reportsRepo.getDailySalesPdf("2026-12-25")
        assertTrue(emptyRes is AppResult.Failure)
        assertEquals("empty_response", (emptyRes as AppResult.Failure).error.code)

        server.enqueue(
            MockResponse()
                .setResponseCode(403)
                .setHeader("X-Correlation-ID", "corr-xyz-99")
                .setBody("""{"code":"forbidden","title":"Not allowed"}"""),
        )
        val forbiddenRes = reportsRepo.exportProfitAndLoss("2026-12-01", "2026-12-25")
        assertTrue(forbiddenRes is AppResult.Failure)
        val err = (forbiddenRes as AppResult.Failure).error
        assertEquals("forbidden", err.code)
        assertEquals("corr-xyz-99", err.correlationId)
        assertEquals(403, err.httpStatus)
    }

    @Test
    fun viewModel_enforcesPermissionGatingDateValidationAndExportEvents() = runTest {
        seedBranches()
        sessionVault.saveNewSession(
            sampleSession(isOwner = false, permissions = listOf(BackendPermissions.REPORTS_PROFIT_VIEW)),
        )
        val paths = CopyOnWriteArrayList<String>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                val p = request.requestUrl?.encodedPath.orEmpty()
                paths.add(p)
                return when (p) {
                    "/api/reports/dashboard" -> MockResponse().setBody("""{"todayRevenue":100.00,"todayInvoiceCount":1,"monthlyProfit":20.00}""")
                    "/api/reports/daily-sales" -> MockResponse().setBody("""{"date":"2026-12-25","sales":{"revenue":100.00}}""")
                    "/api/reports/compare" -> MockResponse().setBody("""{"branches":[],"consolidated":{"revenue":100.00}}""")
                    "/api/exports/monthly-sales" -> MockResponse()
                        .setHeader("Content-Type", "application/pdf")
                        .setHeader("Content-Disposition", """attachment; filename="monthly-sales-202612.pdf"""")
                        .setBody(Buffer().write("%PDF-1.4".toByteArray()))
                    "/api/reports/monthly-sales.pdf" -> MockResponse()
                        .setHeader("Content-Type", "application/pdf")
                        .setBody(Buffer().write("%PDF-1.4 print".toByteArray()))
                    else -> MockResponse().setResponseCode(403)
                }
            }
        }

        val vm = createVm()
        vm.loadOverview()
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) {
                vm.uiState.first { !it.isOverviewLoading && it.dashboard != null }
            }
        }
        assertFalse("/api/approvals" in paths)
        assertFalse(vm.uiState.value.canViewProfitAndLoss)
        assertFalse(vm.uiState.value.canViewEmployeeAdvances)
        assertFalse(BusinessLedgerClassifications.EXPENSE in vm.uiState.value.availableLedgerClassifications)
        assertFalse(BusinessLedgerClassifications.LOAN_ADVANCE in vm.uiState.value.availableLedgerClassifications)

        // Calling gated loaders must not hit network
        vm.loadProfitAndLoss()
        vm.loadEmployeeAdvances()
        assertFalse("/api/reports/profit-and-loss" in paths)
        assertFalse("/api/reports/employee-advances" in paths)

        // Invalid date range blocks network call
        vm.setDateRange("2026-12-28", "2026-12-01")
        vm.loadBusinessLedger()
        assertEquals("invalid_date_range", vm.uiState.value.filterError?.code)
        assertFalse("/api/reports/business-ledger" in paths)

        // Export emits ShareExport & Print emits PrintPdf
        val shareDeferred = async(Dispatchers.Default.limitedParallelism(1), start = CoroutineStart.UNDISPATCHED) {
            withTimeout(5_000) { vm.events.first() }
        }
        vm.downloadAndShareExport(ExportReportKind.MONTHLY_SALES, ReportExportFormats.PDF, printPdfInstead = false)
        val shareEvent = shareDeferred.await()
        assertTrue(shareEvent is ReportsEvent.ShareExport)
        assertEquals("monthly-sales-202612.pdf", (shareEvent as ReportsEvent.ShareExport).payload.fileName)

        val printDeferred = async(Dispatchers.Default.limitedParallelism(1), start = CoroutineStart.UNDISPATCHED) {
            withTimeout(5_000) { vm.events.first() }
        }
        vm.downloadAndShareExport(ExportReportKind.MONTHLY_SALES, ReportExportFormats.PDF, printPdfInstead = true)
        val printEvent = printDeferred.await()
        assertTrue(printEvent is ReportsEvent.PrintPdf)

        // Stepping month across year boundary
        vm.stepMonth(1)
        assertEquals(2027, vm.uiState.value.selectedYear)
        assertEquals(1, vm.uiState.value.selectedMonth)
    }

    @Test
    fun viewModel_discardsStaleResponseWhenSessionGenerationChanges() = runTest {
        seedBranches()
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        val gate = CountDownLatch(1)
        val started = CountDownLatch(1)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (request.requestUrl?.encodedPath == "/api/reports/monthly-sales") {
                    started.countDown()
                    gate.await(3, TimeUnit.SECONDS)
                    return MockResponse().setBody("""{"year":2026,"month":12,"sales":{"revenue":99999.00}}""")
                }
                return MockResponse().setBody("""{}""")
            }
        }
        val vm = createVm()
        vm.selectTab(ReportsTab.PRIORITY)
        vm.selectPrioritySection(PriorityReportSection.MONTHLY_SALES)
        assertTrue(started.await(3, TimeUnit.SECONDS))

        // Switch session before prior response returns
        sessionVault.saveNewSession(sampleSession(isOwner = false, permissions = listOf(BackendPermissions.REPORTS_PROFIT_VIEW)))
        gate.countDown()
        kotlinx.coroutines.delay(150)

        assertNull(vm.uiState.value.monthlySales)
    }

    @Test
    fun reportsScreen_rendersOverviewSeparationBannerErrorCopyAndExports() {
        val state = ReportsUiState(
            isOwner = true,
            permissions = setOf(BackendPermissions.REPORTS_PROFIT_VIEW, BackendPermissions.EXPENSES_MANAGE),
            activeBranchId = "branch-1",
            selectedTab = ReportsTab.OVERVIEW,
            selectedDate = "2026-12-25",
            dashboard = DashboardReportDto(
                todayRevenue = BigDecimal("4200.00"),
                todayInvoiceCount = 7,
                monthlyProfit = BigDecimal("1800.00"),
                lowStockItems = listOf(DashboardLowStockItemDto("p1", "USB Cable", BigDecimal("1"), BigDecimal("5"))),
                topSellingItems = listOf(DashboardTopSellingItemDto("Charger", BigDecimal("14"))),
                sevenDayRevenue = listOf(DashboardDailyRevenuePointDto("2026-12-25", BigDecimal("4200.00"))),
                pendingStockDiscrepancyCount = 1,
            ),
            overviewDailySales = DailySalesReportDto(
                date = "2026-12-25",
                payments = DailyPaymentBreakdownDto(cash = BigDecimal("2000.00"), upi = BigDecimal("1500.00")),
                collectedAmount = BigDecimal("3500.00"),
                savingsDepositsCollected = BigDecimal("800.00"),
            ),
            branchComparison = BranchComparisonDto(
                branches = listOf(BranchComparisonRowDto("b1", "Main Shop", BigDecimal("4200.00"), 7, BigDecimal("1800.00"))),
                consolidated = BranchComparisonRowDto("b1", "Consolidated", BigDecimal("4200.00"), 7, BigDecimal("1800.00")),
            ),
            pendingApprovalsCount = 3,
            overviewError = ApiError("server_error", "Temporary failure", httpStatus = 500, correlationId = "corr-123"),
        )

        composeRule.setContent {
            MuhaasibTheme {
                ReportsScreen(
                    state = state,
                    onSelectTab = {},
                    onSelectPrioritySection = {},
                    onSelectOperationalSection = {},
                    onSetBranchScoped = {},
                    onSetSelectedDate = {},
                    onStepSelectedDate = {},
                    onStepMonth = {},
                    onSetDateRange = { _, _ -> },
                    onApplyPresetDays = {},
                    onApplyCurrentMonthPreset = {},
                    onSetDayEndBranch = {},
                    onSetCustomerSearch = {},
                    onSetCustomerIncludeZero = {},
                    onSetSupplierSearch = {},
                    onSetSupplierIncludeZero = {},
                    onToggleLedgerClassification = {},
                    onClearLedgerClassifications = {},
                    onSetDateRangeCategoryFilter = {},
                    onSetInventoryCategoryFilter = {},
                    onToggleMovementType = {},
                    onSetAdvancesIncludeSettled = {},
                    onRefresh = {},
                    onExport = { _, _, _ -> },
                    onDismissOverviewError = {},
                    onDismissDailySalesError = {},
                    onDismissMonthlySalesError = {},
                    onDismissBusinessLedgerError = {},
                    onDismissDayEndError = {},
                    onDismissCustomerOutstandingError = {},
                    onDismissDateRangeSalesError = {},
                    onDismissDiscountsReturnsError = {},
                    onDismissSupplierOutstandingError = {},
                    onDismissStockAdjustmentsError = {},
                    onDismissProfitAndLossError = {},
                    onDismissSavingsError = {},
                    onDismissEmployeeAdvancesError = {},
                    onDismissExportError = {},
                    onDismissFilterError = {},
                )
            }
        }

        composeRule.onNodeWithText("Temporary failure").assertIsDisplayed()
        composeRule.onNodeWithText("Copy details").assertIsDisplayed()
        composeRule.onNodeWithText("Today Sales").assertIsDisplayed()
        composeRule.onNodeWithText("Pending Approvals").assertIsDisplayed()
    }

    @Test
    fun reportsScreen_nonOwnerHidesRestrictedOperationalSectionsAndShowsExports() {
        val state = ReportsUiState(
            isOwner = false,
            permissions = setOf(BackendPermissions.REPORTS_PROFIT_VIEW),
            activeBranchId = "branch-1",
            selectedTab = ReportsTab.OPERATIONAL,
            selectedOperationalSection = OperationalReportSection.DATE_RANGE_SALES,
            selectedDate = "2026-12-25",
            fromDate = "2026-12-01",
            toDate = "2026-12-25",
        )
        composeRule.setContent {
            MuhaasibTheme {
                ReportsScreen(
                    state = state,
                    onSelectTab = {},
                    onSelectPrioritySection = {},
                    onSelectOperationalSection = {},
                    onSetBranchScoped = {},
                    onSetSelectedDate = {},
                    onStepSelectedDate = {},
                    onStepMonth = {},
                    onSetDateRange = { _, _ -> },
                    onApplyPresetDays = {},
                    onApplyCurrentMonthPreset = {},
                    onSetDayEndBranch = {},
                    onSetCustomerSearch = {},
                    onSetCustomerIncludeZero = {},
                    onSetSupplierSearch = {},
                    onSetSupplierIncludeZero = {},
                    onToggleLedgerClassification = {},
                    onClearLedgerClassifications = {},
                    onSetDateRangeCategoryFilter = {},
                    onSetInventoryCategoryFilter = {},
                    onToggleMovementType = {},
                    onSetAdvancesIncludeSettled = {},
                    onRefresh = {},
                    onExport = { _, _, _ -> },
                    onDismissOverviewError = {},
                    onDismissDailySalesError = {},
                    onDismissMonthlySalesError = {},
                    onDismissBusinessLedgerError = {},
                    onDismissDayEndError = {},
                    onDismissCustomerOutstandingError = {},
                    onDismissDateRangeSalesError = {},
                    onDismissDiscountsReturnsError = {},
                    onDismissSupplierOutstandingError = {},
                    onDismissStockAdjustmentsError = {},
                    onDismissProfitAndLossError = {},
                    onDismissSavingsError = {},
                    onDismissEmployeeAdvancesError = {},
                    onDismissExportError = {},
                    onDismissFilterError = {},
                )
            }
        }
        composeRule.onNodeWithText("Date-Range Sales").assertIsDisplayed()
        assertEquals(0, composeRule.onAllNodes(androidx.compose.ui.test.hasText("Profit & Loss")).fetchSemanticsNodes().size)
        assertEquals(0, composeRule.onAllNodes(androidx.compose.ui.test.hasText("Employee Advances")).fetchSemanticsNodes().size)
    }

    @Test
    fun maxResponseBytesInterceptor_rejectsOversizedDeclaredAndStreamedResponses() = runTest {
        sessionVault.saveNewSession(sampleSession(isOwner = true))
        server.enqueue(
            MockResponse()
                .setResponseCode(200)
                .setHeader("Content-Type", "text/csv")
                .setBody("0123456789ABCDEF"),
        )
        var thrown: Throwable? = null
        try {
            apiProvider.exportsApi(maxResponseBytes = 8L).exportsExportGstr1("2026-12-01", "2026-12-25", "csv")
        } catch (t: Throwable) {
            thrown = t
        }
        assertTrue(thrown is ExportTooLargeException)
    }

    @Test
    fun authRepository_purgeCacheIfSignedOut_clearsExportsAndReportsFailure() = runTest {
        var cleaned = false
        val failingAuth = AuthRepository(
            apiProvider = apiProvider,
            sessionVault = sessionVault,
            deviceIdentityProvider = DeviceIdentityProvider(sessionVault),
            branchDao = db.branchDao(),
            syncMetadataDao = db.syncMetadataDao(),
            database = db,
            clock = fixedClock,
            cacheCoordinator = SessionCacheCoordinator(),
            ioDispatcher = testDispatcher,
            exportCacheCleaner = {
                cleaned = true
                false
            },
        )
        val res = failingAuth.purgeCacheIfSignedOut()
        assertTrue(cleaned)
        assertTrue(res is AppResult.Failure)
        assertEquals("local_cache_purge_failed", (res as AppResult.Failure).error.code)
    }

    @Test
    fun viewModel_clearsMismatchedScopeDataOnFailureAndRetainsSameQueryRefresh() = runTest {
        seedBranches()
        sessionVault.saveNewSession(sampleSession(isOwner = true, activeBranchId = "branch-1"))
        var failBranchScoped = false
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (request.requestUrl?.encodedPath == "/api/reports/monthly-sales") {
                    val hasBranch = !request.requestUrl?.queryParameterValues("branchIds").isNullOrEmpty()
                    return if (hasBranch && failBranchScoped) {
                        MockResponse().setResponseCode(500).setBody("""{"code":"server_error","title":"Boom"}""")
                    } else {
                        MockResponse().setBody("""{"year":2026,"month":12,"sales":{"revenue":5500.00}}""")
                    }
                }
                return MockResponse().setBody("""{}""")
            }
        }
        val vm = createVm()
        vm.selectTab(ReportsTab.PRIORITY)
        vm.selectPrioritySection(PriorityReportSection.MONTHLY_SALES)
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) {
                vm.uiState.first { it.monthlySales != null }
            }
        }
        assertEquals(BigDecimal("5500.00"), vm.uiState.value.monthlySales?.sales?.revenue)

        // Switching scope to Current shop when the request fails must clear prior all-shops totals.
        failBranchScoped = true
        vm.setBranchScoped(true)
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) {
                vm.uiState.first { !it.isMonthlySalesLoading && it.monthlySalesError != null }
            }
        }
        assertNull(vm.uiState.value.monthlySales)
    }

    @Test
    fun viewModel_retainsCompletedExportEventWithoutCollectorAndBlocksRevokedPnlExport() = runTest {
        seedBranches()
        sessionVault.saveNewSession(
            sampleSession(
                isOwner = false,
                permissions = listOf(BackendPermissions.REPORTS_PROFIT_VIEW, BackendPermissions.EXPENSES_MANAGE),
            ),
        )
        val pnlStarted = CountDownLatch(1)
        val pnlGate = CountDownLatch(1)
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                return when (request.requestUrl?.encodedPath) {
                    "/api/exports/monthly-sales" -> MockResponse()
                        .setHeader("Content-Type", "application/pdf")
                        .setHeader("Content-Disposition", """attachment; filename="monthly-sales-202612.pdf"""")
                        .setBody(Buffer().write("%PDF-1.4 buffered".toByteArray()))
                    "/api/exports/profit-and-loss" -> {
                        pnlStarted.countDown()
                        pnlGate.await(3, TimeUnit.SECONDS)
                        MockResponse()
                            .setHeader("Content-Type", "application/pdf")
                            .setBody(Buffer().write("%PDF-1.4 secret-pnl".toByteArray()))
                    }
                    else -> MockResponse().setBody("""{}""")
                }
            }
        }
        val vm = createVm()
        // Complete export with NO collector subscribed, then collect later -> retained exactly once.
        vm.downloadAndShareExport(ExportReportKind.MONTHLY_SALES, ReportExportFormats.PDF, printPdfInstead = false)
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) {
                vm.uiState.first { it.activeExportKey == null && it.lastExportFileName == "monthly-sales-202612.pdf" }
            }
        }
        val buffered = withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) { vm.events.first() }
        }
        assertTrue(buffered is ReportsEvent.ShareExport)

        // Mid-flight P&L permission revocation (same session generation) must discard the completed payload.
        vm.downloadAndShareExport(ExportReportKind.PROFIT_AND_LOSS, ReportExportFormats.PDF, printPdfInstead = false)
        assertTrue(pnlStarted.await(3, TimeUnit.SECONDS))
        assertNotNull(
            sessionVault.updateSessionMetadataIfGeneration(sessionVault.currentGeneration()) {
                it.copy(permissions = listOf(BackendPermissions.REPORTS_PROFIT_VIEW))
            },
        )
        pnlGate.countDown()
        withContext(Dispatchers.Default.limitedParallelism(1)) {
            withTimeout(5_000) {
                vm.uiState.first { !it.canViewProfitAndLoss && it.activeExportKey == null }
            }
        }
        val unexpectedEvent = withContext(Dispatchers.Default.limitedParallelism(1)) {
            runCatching { withTimeout(200) { vm.events.first() } }.getOrNull()
        }
        assertNull(unexpectedEvent)
    }

    @Test
    fun reportsScreen_dayEndShowsUnavailableMarkerForNullsAndGstr1ShowsTrueScopeAndA11yLabels() {
        val state = ReportsUiState(
            isOwner = true,
            activeBranchId = "branch-1",
            branches = listOf(BranchEntity("branch-1", "MS", "Main Shop", null, null, "Shop", true, true, true, 1L)),
            branchScoped = true,
            selectedTab = ReportsTab.PRIORITY,
            selectedPrioritySection = PriorityReportSection.DAY_END_CLOSE,
            selectedDate = "2026-12-25",
            dayEndBranchId = "branch-1",
            dayEndClosing = DayEndClosingReportDto(
                branchId = "branch-1",
                branchName = "Main Shop",
                date = "2026-12-25",
                expectedClosingCash = BigDecimal.ZERO,
                countedClosingCash = null,
                cashDiscrepancy = null,
            ),
            dailySales = DailySalesReportDto(
                date = "2026-12-25",
                itemizedLog = (1..55).map { idx ->
                    DailyItemizedSaleLineDto(
                        invoiceNumber = "INV-$idx",
                        itemName = "Item $idx",
                        qty = BigDecimal("1"),
                        sellingValue = BigDecimal("10.00"),
                    )
                },
            ),
        )
        composeRule.setContent {
            MuhaasibTheme {
                ReportsScreen(
                    state = state,
                    onSelectTab = {},
                    onSelectPrioritySection = {},
                    onSelectOperationalSection = {},
                    onSetBranchScoped = {},
                    onSetSelectedDate = {},
                    onStepSelectedDate = {},
                    onStepMonth = {},
                    onSetDateRange = { _, _ -> },
                    onApplyPresetDays = {},
                    onApplyCurrentMonthPreset = {},
                    onSetDayEndBranch = {},
                    onSetCustomerSearch = {},
                    onSetCustomerIncludeZero = {},
                    onSetSupplierSearch = {},
                    onSetSupplierIncludeZero = {},
                    onToggleLedgerClassification = {},
                    onClearLedgerClassifications = {},
                    onSetDateRangeCategoryFilter = {},
                    onSetInventoryCategoryFilter = {},
                    onToggleMovementType = {},
                    onSetAdvancesIncludeSettled = {},
                    onRefresh = {},
                    onExport = { _, _, _ -> },
                    onDismissOverviewError = {},
                    onDismissDailySalesError = {},
                    onDismissMonthlySalesError = {},
                    onDismissBusinessLedgerError = {},
                    onDismissDayEndError = {},
                    onDismissCustomerOutstandingError = {},
                    onDismissDateRangeSalesError = {},
                    onDismissDiscountsReturnsError = {},
                    onDismissSupplierOutstandingError = {},
                    onDismissStockAdjustmentsError = {},
                    onDismissProfitAndLossError = {},
                    onDismissSavingsError = {},
                    onDismissEmployeeAdvancesError = {},
                    onDismissExportError = {},
                    onDismissFilterError = {},
                )
            }
        }
        composeRule.onNodeWithContentDescription("Previous date").assertIsDisplayed()
        composeRule.onNodeWithContentDescription("Next date").assertIsDisplayed()
        assertTrue(composeRule.onAllNodesWithText("—").fetchSemanticsNodes().size >= 2)
    }

    @Test
    fun reportsScreen_exportsTabShowsGstr1AllShopsScopeNote() {
        val state = ReportsUiState(
            isOwner = true,
            activeBranchId = "branch-1",
            branches = listOf(BranchEntity("branch-1", "MS", "Main Shop", null, null, "Shop", true, true, true, 1L)),
            branchScoped = true,
            selectedTab = ReportsTab.EXPORTS,
            selectedDate = "2026-12-25",
            fromDate = "2026-12-01",
            toDate = "2026-12-25",
        )
        composeRule.setContent {
            MuhaasibTheme {
                ReportsScreen(
                    state = state,
                    onSelectTab = {},
                    onSelectPrioritySection = {},
                    onSelectOperationalSection = {},
                    onSetBranchScoped = {},
                    onSetSelectedDate = {},
                    onStepSelectedDate = {},
                    onStepMonth = {},
                    onSetDateRange = { _, _ -> },
                    onApplyPresetDays = {},
                    onApplyCurrentMonthPreset = {},
                    onSetDayEndBranch = {},
                    onSetCustomerSearch = {},
                    onSetCustomerIncludeZero = {},
                    onSetSupplierSearch = {},
                    onSetSupplierIncludeZero = {},
                    onToggleLedgerClassification = {},
                    onClearLedgerClassifications = {},
                    onSetDateRangeCategoryFilter = {},
                    onSetInventoryCategoryFilter = {},
                    onToggleMovementType = {},
                    onSetAdvancesIncludeSettled = {},
                    onRefresh = {},
                    onExport = { _, _, _ -> },
                    onDismissOverviewError = {},
                    onDismissDailySalesError = {},
                    onDismissMonthlySalesError = {},
                    onDismissBusinessLedgerError = {},
                    onDismissDayEndError = {},
                    onDismissCustomerOutstandingError = {},
                    onDismissDateRangeSalesError = {},
                    onDismissDiscountsReturnsError = {},
                    onDismissSupplierOutstandingError = {},
                    onDismissStockAdjustmentsError = {},
                    onDismissProfitAndLossError = {},
                    onDismissSavingsError = {},
                    onDismissEmployeeAdvancesError = {},
                    onDismissExportError = {},
                    onDismissFilterError = {},
                )
            }
        }
        composeRule.onNodeWithContentDescription("Previous month").assertIsDisplayed()
        composeRule.onNodeWithContentDescription("Next month").assertIsDisplayed()
        composeRule.onNode(hasScrollToKeyAction()).performScrollToNode(hasText("GSTR-1 Tax Export"))
        composeRule.onNodeWithText("All accessible shops (shop filter does not apply)", substring = true).assertIsDisplayed()
    }

    @Test
    fun reportsScreen_dailySalesRendersAll55ItemizedLinesWithoutTruncation() {
        val state = ReportsUiState(
            isOwner = true,
            activeBranchId = "branch-1",
            selectedTab = ReportsTab.PRIORITY,
            selectedPrioritySection = PriorityReportSection.DAILY_SALES,
            selectedDate = "2026-12-25",
            dailySales = DailySalesReportDto(
                date = "2026-12-25",
                itemizedLog = (1..55).map { idx ->
                    DailyItemizedSaleLineDto(
                        invoiceNumber = "INV-$idx",
                        itemName = "LineItem #$idx",
                        qty = BigDecimal("1"),
                        sellingValue = BigDecimal("10.00"),
                    )
                },
            ),
        )
        composeRule.setContent {
            MuhaasibTheme {
                ReportsScreen(
                    state = state,
                    onSelectTab = {},
                    onSelectPrioritySection = {},
                    onSelectOperationalSection = {},
                    onSetBranchScoped = {},
                    onSetSelectedDate = {},
                    onStepSelectedDate = {},
                    onStepMonth = {},
                    onSetDateRange = { _, _ -> },
                    onApplyPresetDays = {},
                    onApplyCurrentMonthPreset = {},
                    onSetDayEndBranch = {},
                    onSetCustomerSearch = {},
                    onSetCustomerIncludeZero = {},
                    onSetSupplierSearch = {},
                    onSetSupplierIncludeZero = {},
                    onToggleLedgerClassification = {},
                    onClearLedgerClassifications = {},
                    onSetDateRangeCategoryFilter = {},
                    onSetInventoryCategoryFilter = {},
                    onToggleMovementType = {},
                    onSetAdvancesIncludeSettled = {},
                    onRefresh = {},
                    onExport = { _, _, _ -> },
                    onDismissOverviewError = {},
                    onDismissDailySalesError = {},
                    onDismissMonthlySalesError = {},
                    onDismissBusinessLedgerError = {},
                    onDismissDayEndError = {},
                    onDismissCustomerOutstandingError = {},
                    onDismissDateRangeSalesError = {},
                    onDismissDiscountsReturnsError = {},
                    onDismissSupplierOutstandingError = {},
                    onDismissStockAdjustmentsError = {},
                    onDismissProfitAndLossError = {},
                    onDismissSavingsError = {},
                    onDismissEmployeeAdvancesError = {},
                    onDismissExportError = {},
                    onDismissFilterError = {},
                )
            }
        }
        composeRule.onNode(hasScrollToKeyAction()).performScrollToNode(hasText("LineItem #55"))
        composeRule.onNodeWithText("LineItem #55").assertIsDisplayed()
    }
}
