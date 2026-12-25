package com.muhaasib.app.ui.reports

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.CompleteBusinessLedgerDto
import com.muhaasib.app.api.generated.models.CustomerOutstandingReportDto
import com.muhaasib.app.api.generated.models.DateRangeSalesReportDto
import com.muhaasib.app.api.generated.models.DayEndClosingReportDto
import com.muhaasib.app.api.generated.models.DiscountsAndReturnsReportDto
import com.muhaasib.app.api.generated.models.EmployeeAdvanceBalancesReportDto
import com.muhaasib.app.api.generated.models.MonthlySalesReportDto
import com.muhaasib.app.api.generated.models.ProfitAndLossReportDto
import com.muhaasib.app.api.generated.models.SavingsReportDto
import com.muhaasib.app.api.generated.models.StockAdjustmentsReportDto
import com.muhaasib.app.api.generated.models.SupplierOutstandingReportDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.ApprovalsRepository
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.BranchComparisonDto
import com.muhaasib.app.data.repository.BusinessLedgerClassifications
import com.muhaasib.app.data.repository.DailySalesReportDto
import com.muhaasib.app.data.repository.DashboardReportDto
import com.muhaasib.app.data.repository.ExportFilePayload
import com.muhaasib.app.data.repository.ReportExportFormats
import com.muhaasib.app.data.repository.ReportsRepository
import com.muhaasib.app.ui.navigation.BackendPermissions
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.async
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.time.Instant
import java.time.LocalDate
import java.time.YearMonth
import java.time.ZoneId
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicLong
import javax.inject.Inject

enum class ReportsTab {
    OVERVIEW,
    PRIORITY,
    OPERATIONAL,
    EXPORTS,
}

enum class PriorityReportSection {
    DAILY_SALES,
    MONTHLY_SALES,
    BUSINESS_LEDGER,
    DAY_END_CLOSE,
    CUSTOMER_OUTSTANDING,
}

enum class OperationalReportSection {
    DATE_RANGE_SALES,
    DISCOUNTS_RETURNS,
    SUPPLIER_OUTSTANDING,
    STOCK_ADJUSTMENTS,
    PROFIT_AND_LOSS,
    SAVINGS,
    EMPLOYEE_ADVANCES,
}

enum class ExportReportKind {
    DAILY_SALES_PDF,
    MONTHLY_SALES,
    BUSINESS_LEDGER,
    DATE_RANGE_SALES,
    DISCOUNTS_RETURNS,
    SUPPLIER_OUTSTANDING,
    STOCK_ADJUSTMENTS,
    PROFIT_AND_LOSS,
    INVENTORY,
    GSTR1,
}

sealed interface ReportsEvent {
    data class ShareExport(val payload: ExportFilePayload) : ReportsEvent
    data class PrintPdf(val jobName: String, val bytes: ByteArray) : ReportsEvent
}

data class ReportsUiState(
    val isOwner: Boolean = false,
    val permissions: Set<String> = emptySet(),
    val branches: List<BranchEntity> = emptyList(),
    val activeBranchId: String? = null,
    val branchScoped: Boolean = false,
    val selectedTab: ReportsTab = ReportsTab.OVERVIEW,
    val selectedPrioritySection: PriorityReportSection = PriorityReportSection.DAILY_SALES,
    val selectedOperationalSection: OperationalReportSection = OperationalReportSection.DATE_RANGE_SALES,

    // Filters
    val selectedDate: String = "",
    val selectedYear: Int = 2026,
    val selectedMonth: Int = 1,
    val fromDate: String = "",
    val toDate: String = "",
    val dayEndBranchId: String? = null,
    val customerSearch: String = "",
    val customerIncludeZero: Boolean = false,
    val supplierSearch: String = "",
    val supplierIncludeZero: Boolean = false,
    val selectedLedgerClassifications: Set<String> = emptySet(),
    val dateRangeCategoryFilter: String = "",
    val selectedMovementTypes: Set<String> = emptySet(),
    val advancesIncludeSettled: Boolean = true,
    val inventoryCategoryFilter: String = "",

    // Overview
    val dashboard: DashboardReportDto? = null,
    val overviewDailySales: DailySalesReportDto? = null,
    val branchComparison: BranchComparisonDto? = null,
    val pendingApprovalsCount: Int? = null,
    val isOverviewLoading: Boolean = false,
    val overviewError: ApiError? = null,

    // Priority
    val dailySales: DailySalesReportDto? = null,
    val isDailySalesLoading: Boolean = false,
    val dailySalesError: ApiError? = null,

    val monthlySales: MonthlySalesReportDto? = null,
    val isMonthlySalesLoading: Boolean = false,
    val monthlySalesError: ApiError? = null,

    val businessLedger: CompleteBusinessLedgerDto? = null,
    val isBusinessLedgerLoading: Boolean = false,
    val businessLedgerError: ApiError? = null,

    val dayEndClosing: DayEndClosingReportDto? = null,
    val isDayEndLoading: Boolean = false,
    val dayEndError: ApiError? = null,

    val customerOutstanding: CustomerOutstandingReportDto? = null,
    val isCustomerOutstandingLoading: Boolean = false,
    val customerOutstandingError: ApiError? = null,

    // Operational & P&L
    val dateRangeSales: DateRangeSalesReportDto? = null,
    val isDateRangeSalesLoading: Boolean = false,
    val dateRangeSalesError: ApiError? = null,

    val discountsAndReturns: DiscountsAndReturnsReportDto? = null,
    val isDiscountsReturnsLoading: Boolean = false,
    val discountsReturnsError: ApiError? = null,

    val supplierOutstanding: SupplierOutstandingReportDto? = null,
    val isSupplierOutstandingLoading: Boolean = false,
    val supplierOutstandingError: ApiError? = null,

    val stockAdjustments: StockAdjustmentsReportDto? = null,
    val isStockAdjustmentsLoading: Boolean = false,
    val stockAdjustmentsError: ApiError? = null,

    val profitAndLoss: ProfitAndLossReportDto? = null,
    val isProfitAndLossLoading: Boolean = false,
    val profitAndLossError: ApiError? = null,

    val savingsReport: SavingsReportDto? = null,
    val isSavingsLoading: Boolean = false,
    val savingsError: ApiError? = null,

    val employeeAdvancesReport: EmployeeAdvanceBalancesReportDto? = null,
    val isEmployeeAdvancesLoading: Boolean = false,
    val employeeAdvancesError: ApiError? = null,

    // Exports & global filter validation
    val activeExportKey: String? = null,
    val exportError: ApiError? = null,
    val filterError: ApiError? = null,
    val lastExportFileName: String? = null,
) {
    val canViewReports: Boolean
        get() = isOwner || BackendPermissions.REPORTS_PROFIT_VIEW in permissions

    val canViewExpenses: Boolean
        get() = isOwner || BackendPermissions.EXPENSES_MANAGE in permissions

    val canViewLiabilities: Boolean
        get() = isOwner || "liabilities:manage" in permissions

    val canViewPurchases: Boolean
        get() = isOwner || BackendPermissions.PURCHASES_MANAGE in permissions

    val canViewCost: Boolean
        get() = isOwner || BackendPermissions.REPORTS_PROFIT_VIEW in permissions || "inventory:cost:view" in permissions

    val canViewProfitAndLoss: Boolean
        get() = isOwner || (BackendPermissions.REPORTS_PROFIT_VIEW in permissions && BackendPermissions.EXPENSES_MANAGE in permissions)

    val canViewEmployeeAdvances: Boolean
        get() = isOwner

    val availableLedgerClassifications: List<String>
        get() = BusinessLedgerClassifications.ordered.filter { code ->
            when (code) {
                BusinessLedgerClassifications.EXPENSE -> canViewExpenses
                BusinessLedgerClassifications.LOAN_ADVANCE -> isOwner || canViewLiabilities
                else -> true
            }
        }
}

@HiltViewModel
class ReportsViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val reportsRepository: ReportsRepository,
    private val approvalsRepository: ApprovalsRepository,
    private val clock: ClockProvider,
) : ViewModel() {

    private val businessZone: ZoneId = ZoneId.of("Asia/Kolkata")
    private val requestSeq = ConcurrentHashMap<String, AtomicLong>()
    // Tracks the canonical applied query key for every loaded report section so stale results are never shown under changed filters.
    private val loadedQueryKeys = ConcurrentHashMap<String, String>()
    private var observedGeneration: Long? = null
    @Volatile
    private var inFlightExportKind: ExportReportKind? = null

    private val todayLocalDate: LocalDate
        get() = Instant.ofEpochMilli(clock.nowEpochMs()).atZone(businessZone).toLocalDate()

    private val _uiState = MutableStateFlow(buildInitialState())
    val uiState: StateFlow<ReportsUiState> = _uiState

    // Single-consumer buffered queue retains completed export actions if the user leaves Reports mid-download.
    private val _events = Channel<ReportsEvent>(capacity = Channel.UNLIMITED)
    val events: Flow<ReportsEvent> = _events.receiveAsFlow()

    init {
        viewModelScope.launch {
            combine(
                authRepository.session,
                authRepository.sessionGeneration,
                authRepository.observeBranches(),
            ) { session, generation, branches ->
                Triple(session, generation, branches)
            }.collect { (session, generation, branches) ->
                val generationChanged = observedGeneration != null && observedGeneration != generation
                observedGeneration = generation
                if (session == null) {
                    clearAllTrackingAndEvents()
                    _uiState.value = buildInitialState()
                    return@collect
                }

                val perms = session.permissions.toSet()
                val prevState = _uiState.value
                val previousBranchId = prevState.activeBranchId
                val nextActiveBranch = session.activeBranchId
                val nextDayEndBranch = when {
                    generationChanged -> nextActiveBranch ?: branches.firstOrNull()?.id
                    prevState.dayEndBranchId != null && branches.any { it.id == prevState.dayEndBranchId } ->
                        prevState.dayEndBranchId
                    else -> nextActiveBranch ?: branches.firstOrNull()?.id
                }

                if (generationChanged) {
                    clearAllTrackingAndEvents()
                    _uiState.value = buildInitialState().copy(
                        isOwner = session.isOwner,
                        permissions = perms,
                        branches = branches,
                        activeBranchId = nextActiveBranch,
                        dayEndBranchId = nextDayEndBranch,
                    )
                } else {
                    val canReports = session.isOwner || BackendPermissions.REPORTS_PROFIT_VIEW in perms
                    val canPnl = session.isOwner || (
                        BackendPermissions.REPORTS_PROFIT_VIEW in perms &&
                            BackendPermissions.EXPENSES_MANAGE in perms
                        )
                    val canAdvances = session.isOwner
                    val canExpenses = session.isOwner || BackendPermissions.EXPENSES_MANAGE in perms
                    val canLiabilities = session.isOwner || "liabilities:manage" in perms

                    if (!canReports) {
                        clearAllTrackingAndEvents()
                    } else {
                        if (!canPnl) {
                            nextSeq(KEY_PNL)
                            loadedQueryKeys.remove(KEY_PNL)
                            if (inFlightExportKind == ExportReportKind.PROFIT_AND_LOSS) {
                                nextSeq(KEY_EXPORT)
                                inFlightExportKind = null
                            }
                        }
                        if (!canAdvances) {
                            nextSeq(KEY_ADVANCES)
                            loadedQueryKeys.remove(KEY_ADVANCES)
                        }
                    }

                    val ledgerRestricted =
                        (!canExpenses && prevState.canViewExpenses) ||
                            (!canLiabilities && prevState.canViewLiabilities)
                    if (ledgerRestricted) {
                        nextSeq(KEY_LEDGER)
                        loadedQueryKeys.remove(KEY_LEDGER)
                    }

                    _uiState.update { state ->
                        val prunedClasses = state.selectedLedgerClassifications.filter { code ->
                            when (code) {
                                BusinessLedgerClassifications.EXPENSE -> canExpenses
                                BusinessLedgerClassifications.LOAN_ADVANCE -> session.isOwner || canLiabilities
                                else -> true
                            }
                        }.toSet()
                        state.copy(
                            isOwner = session.isOwner,
                            permissions = perms,
                            branches = branches,
                            activeBranchId = nextActiveBranch,
                            dayEndBranchId = nextDayEndBranch,
                            selectedLedgerClassifications = prunedClasses,
                            profitAndLoss = if (!canPnl) null else state.profitAndLoss,
                            isProfitAndLossLoading = if (!canPnl) false else state.isProfitAndLossLoading,
                            employeeAdvancesReport = if (!canAdvances) null else state.employeeAdvancesReport,
                            isEmployeeAdvancesLoading = if (!canAdvances) false else state.isEmployeeAdvancesLoading,
                            businessLedger = if (ledgerRestricted) null else state.businessLedger,
                            activeExportKey = if (
                                !canReports || (!canPnl && inFlightExportKind == null && state.activeExportKey?.startsWith("${ExportReportKind.PROFIT_AND_LOSS.name}:") == true)
                            ) {
                                null
                            } else {
                                state.activeExportKey
                            },
                        )
                    }
                }

                val becameBranchChanged = previousBranchId != null && previousBranchId != nextActiveBranch
                if (generationChanged || (becameBranchChanged && _uiState.value.branchScoped)) {
                    refreshActiveSection()
                }
            }
        }
    }

    private fun clearAllTrackingAndEvents() {
        requestSeq.values.forEach { it.incrementAndGet() }
        loadedQueryKeys.clear()
        inFlightExportKind = null
        drainPendingEvents()
    }

    private fun drainPendingEvents() {
        while (_events.tryReceive().isSuccess) {
            // Discard queued events from a retired or de-authorized session.
        }
    }

    private fun buildInitialState(): ReportsUiState {
        val today = todayLocalDate
        val monthStart = today.withDayOfMonth(1)
        return ReportsUiState(
            selectedDate = today.toString(),
            selectedYear = today.year,
            selectedMonth = today.monthValue,
            fromDate = monthStart.toString(),
            toDate = today.toString(),
        )
    }

    private fun nextSeq(key: String): Long =
        requestSeq.computeIfAbsent(key) { AtomicLong(0L) }.incrementAndGet()

    private fun isCurrent(key: String, seq: Long, expectedGeneration: Long): Boolean =
        requestSeq[key]?.get() == seq && authRepository.sessionSnapshotWithGeneration().first == expectedGeneration

    private fun scopedBranchIds(state: ReportsUiState): List<String>? =
        if (state.branchScoped && !state.activeBranchId.isNullOrBlank()) {
            listOf(state.activeBranchId)
        } else {
            null
        }

    private fun scopedSingleBranchId(state: ReportsUiState): String? =
        if (state.branchScoped && !state.activeBranchId.isNullOrBlank()) {
            state.activeBranchId
        } else {
            null
        }

    private fun branchKey(branchIds: List<String>?): String =
        branchIds?.sorted()?.joinToString(",").orEmpty().ifEmpty { "ALL" }

    private fun singleBranchKey(branchId: String?): String =
        branchId?.trim()?.takeIf { it.isNotEmpty() } ?: "ALL"

    private fun validateIsoDate(raw: String, fieldLabel: String): String? {
        val trimmed = raw.trim()
        val parsed = runCatching { LocalDate.parse(trimmed) }.getOrNull()
        if (parsed == null) {
            _uiState.update {
                it.copy(filterError = ApiError("invalid_date", "Enter a valid $fieldLabel date (YYYY-MM-DD)."))
            }
            return null
        }
        return parsed.toString()
    }

    private fun validateDateRange(fromRaw: String, toRaw: String): Pair<String, String>? {
        val from = validateIsoDate(fromRaw, "start") ?: return null
        val to = validateIsoDate(toRaw, "end") ?: return null
        if (LocalDate.parse(from).isAfter(LocalDate.parse(to))) {
            _uiState.update {
                it.copy(filterError = ApiError("invalid_date_range", "Start date must be on or before end date."))
            }
            return null
        }
        _uiState.update { it.copy(filterError = null) }
        return from to to
    }

    // --- Navigation & Filter Controls ---

    fun selectTab(tab: ReportsTab) {
        _uiState.update { it.copy(selectedTab = tab, filterError = null) }
        refreshActiveSection()
    }

    fun selectPrioritySection(section: PriorityReportSection) {
        _uiState.update { it.copy(selectedPrioritySection = section, filterError = null) }
        refreshPrioritySection(section)
    }

    fun selectOperationalSection(section: OperationalReportSection) {
        _uiState.update { it.copy(selectedOperationalSection = section, filterError = null) }
        refreshOperationalSection(section)
    }

    fun setBranchScoped(scoped: Boolean) {
        val changed = _uiState.value.branchScoped != scoped
        _uiState.update { it.copy(branchScoped = scoped) }
        if (changed) {
            // Invalidate all branch-scoped sections immediately so switching tabs never flashes prior scope totals.
            invalidateBranchScopedCache()
        }
        refreshActiveSection()
    }

    private fun invalidateBranchScopedCache() {
        val keys = listOf(
            KEY_OVERVIEW,
            KEY_DAILY_SALES,
            KEY_MONTHLY_SALES,
            KEY_LEDGER,
            KEY_CUSTOMER_OUTSTANDING,
            KEY_DATE_RANGE_SALES,
            KEY_DISCOUNTS_RETURNS,
            KEY_SUPPLIER_OUTSTANDING,
            KEY_STOCK_ADJUSTMENTS,
            KEY_PNL,
            KEY_SAVINGS,
            KEY_ADVANCES,
        )
        keys.forEach {
            nextSeq(it)
            loadedQueryKeys.remove(it)
        }
        _uiState.update {
            it.copy(
                dashboard = null,
                overviewDailySales = null,
                pendingApprovalsCount = null,
                dailySales = null,
                monthlySales = null,
                businessLedger = null,
                customerOutstanding = null,
                dateRangeSales = null,
                discountsAndReturns = null,
                supplierOutstanding = null,
                stockAdjustments = null,
                profitAndLoss = null,
                savingsReport = null,
                employeeAdvancesReport = null,
            )
        }
    }

    fun setSelectedDate(dateText: String) {
        _uiState.update { it.copy(selectedDate = dateText.trim(), filterError = null) }
    }

    fun stepSelectedDate(deltaDays: Long) {
        val base = runCatching { LocalDate.parse(_uiState.value.selectedDate) }.getOrElse { todayLocalDate }
        val next = base.plusDays(deltaDays).toString()
        _uiState.update { it.copy(selectedDate = next, filterError = null) }
        refreshActiveSection()
    }

    fun stepMonth(deltaMonths: Long) {
        val current = YearMonth.of(_uiState.value.selectedYear, _uiState.value.selectedMonth)
        val next = current.plusMonths(deltaMonths)
        _uiState.update {
            it.copy(selectedYear = next.year, selectedMonth = next.monthValue, filterError = null)
        }
        refreshActiveSection()
    }

    fun setDateRange(fromText: String, toText: String) {
        _uiState.update { it.copy(fromDate = fromText.trim(), toDate = toText.trim(), filterError = null) }
    }

    fun applyQuickPresetDays(daysBack: Long) {
        val today = todayLocalDate
        val from = today.minusDays(daysBack).toString()
        _uiState.update { it.copy(fromDate = from, toDate = today.toString(), filterError = null) }
        refreshActiveSection()
    }

    fun applyCurrentMonthPreset() {
        val today = todayLocalDate
        _uiState.update {
            it.copy(
                fromDate = today.withDayOfMonth(1).toString(),
                toDate = today.toString(),
                filterError = null,
            )
        }
        refreshActiveSection()
    }

    fun setDayEndBranch(branchId: String) {
        _uiState.update { it.copy(dayEndBranchId = branchId) }
        if (_uiState.value.selectedTab == ReportsTab.PRIORITY &&
            _uiState.value.selectedPrioritySection == PriorityReportSection.DAY_END_CLOSE
        ) {
            loadDayEndClosing()
        }
    }

    fun setCustomerSearch(query: String) {
        _uiState.update { it.copy(customerSearch = query) }
    }

    fun setCustomerIncludeZero(include: Boolean) {
        _uiState.update { it.copy(customerIncludeZero = include) }
        loadCustomerOutstanding()
    }

    fun setSupplierSearch(query: String) {
        _uiState.update { it.copy(supplierSearch = query) }
    }

    fun setSupplierIncludeZero(include: Boolean) {
        _uiState.update { it.copy(supplierIncludeZero = include) }
        loadSupplierOutstanding()
    }

    fun toggleLedgerClassification(classification: String) {
        _uiState.update { state ->
            if (classification !in state.availableLedgerClassifications) return@update state
            val next = if (classification in state.selectedLedgerClassifications) {
                state.selectedLedgerClassifications - classification
            } else {
                state.selectedLedgerClassifications + classification
            }
            state.copy(selectedLedgerClassifications = next)
        }
        loadBusinessLedger()
    }

    fun clearLedgerClassifications() {
        _uiState.update { it.copy(selectedLedgerClassifications = emptySet()) }
        loadBusinessLedger()
    }

    fun setDateRangeCategoryFilter(category: String) {
        _uiState.update { it.copy(dateRangeCategoryFilter = category) }
    }

    fun setInventoryCategoryFilter(category: String) {
        _uiState.update { it.copy(inventoryCategoryFilter = category) }
    }

    fun toggleMovementType(movementType: String) {
        _uiState.update { state ->
            val next = if (movementType in state.selectedMovementTypes) {
                state.selectedMovementTypes - movementType
            } else {
                state.selectedMovementTypes + movementType
            }
            state.copy(selectedMovementTypes = next)
        }
        loadStockAdjustments()
    }

    fun setAdvancesIncludeSettled(include: Boolean) {
        _uiState.update { it.copy(advancesIncludeSettled = include) }
        loadEmployeeAdvances()
    }

    fun refreshActiveSection() {
        val state = _uiState.value
        when (state.selectedTab) {
            ReportsTab.OVERVIEW -> loadOverview()
            ReportsTab.PRIORITY -> refreshPrioritySection(state.selectedPrioritySection)
            ReportsTab.OPERATIONAL -> refreshOperationalSection(state.selectedOperationalSection)
            ReportsTab.EXPORTS -> Unit
        }
    }

    private fun refreshPrioritySection(section: PriorityReportSection) {
        when (section) {
            PriorityReportSection.DAILY_SALES -> loadDailySales()
            PriorityReportSection.MONTHLY_SALES -> loadMonthlySales()
            PriorityReportSection.BUSINESS_LEDGER -> loadBusinessLedger()
            PriorityReportSection.DAY_END_CLOSE -> loadDayEndClosing()
            PriorityReportSection.CUSTOMER_OUTSTANDING -> loadCustomerOutstanding()
        }
    }

    private fun refreshOperationalSection(section: OperationalReportSection) {
        when (section) {
            OperationalReportSection.DATE_RANGE_SALES -> loadDateRangeSales()
            OperationalReportSection.DISCOUNTS_RETURNS -> loadDiscountsAndReturns()
            OperationalReportSection.SUPPLIER_OUTSTANDING -> loadSupplierOutstanding()
            OperationalReportSection.STOCK_ADJUSTMENTS -> loadStockAdjustments()
            OperationalReportSection.PROFIT_AND_LOSS -> loadProfitAndLoss()
            OperationalReportSection.SAVINGS -> loadSavingsReport()
            OperationalReportSection.EMPLOYEE_ADVANCES -> loadEmployeeAdvances()
        }
    }

    // --- Section Loaders (all keep results strictly bound to their applied query key) ---

    fun loadOverview() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        val validDate = validateIsoDate(state.selectedDate, "report") ?: return
        val branchIds = scopedBranchIds(state)
        val queryKey = "date=$validDate|branch=${branchKey(branchIds)}|owner=${session.isOwner}"
        val sameQuery = loadedQueryKeys[KEY_OVERVIEW] == queryKey
        val seq = nextSeq(KEY_OVERVIEW)
        _uiState.update {
            it.copy(
                isOverviewLoading = true,
                overviewError = null,
                filterError = null,
                dashboard = if (sameQuery) it.dashboard else null,
                overviewDailySales = if (sameQuery) it.overviewDailySales else null,
                branchComparison = if (sameQuery) it.branchComparison else null,
                pendingApprovalsCount = if (sameQuery) it.pendingApprovalsCount else null,
            )
        }

        viewModelScope.launch {
            coroutineScope {
                val dashDeferred = async { reportsRepository.getDashboard(branchIds = branchIds, expectedGeneration = gen) }
                val dailyDeferred = async { reportsRepository.getDailySales(date = validDate, branchIds = branchIds, expectedGeneration = gen) }
                val compareDeferred = async { reportsRepository.getBranchComparison(date = validDate, expectedGeneration = gen) }
                val approvalsDeferred = if (session.isOwner) {
                    async {
                        approvalsRepository.getPendingCount(
                            branchId = scopedSingleBranchId(state),
                            expectedGeneration = gen,
                        )
                    }
                } else {
                    null
                }

                val dashRes = dashDeferred.await()
                val dailyRes = dailyDeferred.await()
                val compareRes = compareDeferred.await()
                val approvalsRes = approvalsDeferred?.await()

                if (!isCurrent(KEY_OVERVIEW, seq, gen)) return@coroutineScope

                val firstError = (dashRes as? AppResult.Failure)?.error
                    ?: (dailyRes as? AppResult.Failure)?.error
                    ?: (compareRes as? AppResult.Failure)?.error
                    ?: (approvalsRes as? AppResult.Failure)?.error

                val anySucceeded = dashRes is AppResult.Success ||
                    dailyRes is AppResult.Success ||
                    compareRes is AppResult.Success ||
                    approvalsRes is AppResult.Success
                if (anySucceeded) {
                    loadedQueryKeys[KEY_OVERVIEW] = queryKey
                }

                _uiState.update { current ->
                    current.copy(
                        isOverviewLoading = false,
                        dashboard = (dashRes as? AppResult.Success)?.value ?: if (sameQuery) current.dashboard else null,
                        overviewDailySales = (dailyRes as? AppResult.Success)?.value ?: if (sameQuery) current.overviewDailySales else null,
                        branchComparison = (compareRes as? AppResult.Success)?.value ?: if (sameQuery) current.branchComparison else null,
                        pendingApprovalsCount = when (approvalsRes) {
                            is AppResult.Success -> approvalsRes.value
                            null -> null
                            else -> if (sameQuery) current.pendingApprovalsCount else null
                        },
                        overviewError = firstError,
                    )
                }
            }
        }
    }

    fun loadDailySales() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        val validDate = validateIsoDate(state.selectedDate, "report") ?: return
        val branchIds = scopedBranchIds(state)
        val queryKey = "date=$validDate|branch=${branchKey(branchIds)}"
        val sameQuery = loadedQueryKeys[KEY_DAILY_SALES] == queryKey
        val seq = nextSeq(KEY_DAILY_SALES)
        _uiState.update {
            it.copy(
                isDailySalesLoading = true,
                dailySalesError = null,
                filterError = null,
                dailySales = if (sameQuery) it.dailySales else null,
            )
        }

        viewModelScope.launch {
            val result = reportsRepository.getDailySales(date = validDate, branchIds = branchIds, expectedGeneration = gen)
            if (!isCurrent(KEY_DAILY_SALES, seq, gen)) return@launch
            when (result) {
                is AppResult.Success -> {
                    loadedQueryKeys[KEY_DAILY_SALES] = queryKey
                    _uiState.update {
                        it.copy(isDailySalesLoading = false, dailySales = result.value, dailySalesError = null)
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isDailySalesLoading = false,
                        dailySales = if (sameQuery) it.dailySales else null,
                        dailySalesError = result.error,
                    )
                }
            }
        }
    }

    fun loadMonthlySales() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        val branchIds = scopedBranchIds(state)
        val queryKey = "year=${state.selectedYear}|month=${state.selectedMonth}|branch=${branchKey(branchIds)}"
        val sameQuery = loadedQueryKeys[KEY_MONTHLY_SALES] == queryKey
        val seq = nextSeq(KEY_MONTHLY_SALES)
        _uiState.update {
            it.copy(
                isMonthlySalesLoading = true,
                monthlySalesError = null,
                filterError = null,
                monthlySales = if (sameQuery) it.monthlySales else null,
            )
        }

        viewModelScope.launch {
            val result = reportsRepository.getMonthlySales(
                year = state.selectedYear,
                month = state.selectedMonth,
                branchIds = branchIds,
                expectedGeneration = gen,
            )
            if (!isCurrent(KEY_MONTHLY_SALES, seq, gen)) return@launch
            when (result) {
                is AppResult.Success -> {
                    loadedQueryKeys[KEY_MONTHLY_SALES] = queryKey
                    _uiState.update {
                        it.copy(isMonthlySalesLoading = false, monthlySales = result.value, monthlySalesError = null)
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isMonthlySalesLoading = false,
                        monthlySales = if (sameQuery) it.monthlySales else null,
                        monthlySalesError = result.error,
                    )
                }
            }
        }
    }

    fun loadBusinessLedger() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        val (from, to) = validateDateRange(state.fromDate, state.toDate) ?: return
        val branchIds = scopedBranchIds(state)
        val allowedSelected = state.selectedLedgerClassifications
            .filter { it in state.availableLedgerClassifications }
            .sorted()
            .takeIf { it.isNotEmpty() }
        val queryKey = "from=$from|to=$to|branch=${branchKey(branchIds)}|classes=${allowedSelected?.joinToString(",").orEmpty()}"
        val sameQuery = loadedQueryKeys[KEY_LEDGER] == queryKey
        val seq = nextSeq(KEY_LEDGER)
        _uiState.update {
            it.copy(
                isBusinessLedgerLoading = true,
                businessLedgerError = null,
                businessLedger = if (sameQuery) it.businessLedger else null,
            )
        }

        viewModelScope.launch {
            val result = reportsRepository.getBusinessLedger(
                from = from,
                to = to,
                branchIds = branchIds,
                classifications = allowedSelected,
                expectedGeneration = gen,
            )
            if (!isCurrent(KEY_LEDGER, seq, gen)) return@launch
            when (result) {
                is AppResult.Success -> {
                    loadedQueryKeys[KEY_LEDGER] = queryKey
                    _uiState.update {
                        it.copy(isBusinessLedgerLoading = false, businessLedger = result.value, businessLedgerError = null)
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isBusinessLedgerLoading = false,
                        businessLedger = if (sameQuery) it.businessLedger else null,
                        businessLedgerError = result.error,
                    )
                }
            }
        }
    }

    fun loadDayEndClosing() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        val targetBranchId = state.dayEndBranchId ?: state.activeBranchId ?: state.branches.firstOrNull()?.id
        if (targetBranchId.isNullOrBlank()) {
            loadedQueryKeys.remove(KEY_DAY_END)
            _uiState.update {
                it.copy(
                    isDayEndLoading = false,
                    dayEndClosing = null,
                    dayEndError = ApiError("branch_required", "Select a shop to view its day-end closing report."),
                )
            }
            return
        }
        val validDate = validateIsoDate(state.selectedDate, "report") ?: return
        val queryKey = "branch=$targetBranchId|date=$validDate"
        val sameQuery = loadedQueryKeys[KEY_DAY_END] == queryKey
        val seq = nextSeq(KEY_DAY_END)
        _uiState.update {
            it.copy(
                isDayEndLoading = true,
                dayEndError = null,
                filterError = null,
                dayEndClosing = if (sameQuery) it.dayEndClosing else null,
            )
        }

        viewModelScope.launch {
            val result = reportsRepository.getDayEndClosing(
                branchId = targetBranchId,
                date = validDate,
                expectedGeneration = gen,
            )
            if (!isCurrent(KEY_DAY_END, seq, gen)) return@launch
            when (result) {
                is AppResult.Success -> {
                    loadedQueryKeys[KEY_DAY_END] = queryKey
                    _uiState.update {
                        it.copy(isDayEndLoading = false, dayEndClosing = result.value, dayEndError = null)
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isDayEndLoading = false,
                        dayEndClosing = if (sameQuery) it.dayEndClosing else null,
                        dayEndError = result.error,
                    )
                }
            }
        }
    }

    fun loadCustomerOutstanding() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        val branchId = scopedSingleBranchId(state)
        val search = state.customerSearch.trim()
        val queryKey = "branch=${singleBranchKey(branchId)}|zero=${state.customerIncludeZero}|q=$search"
        val sameQuery = loadedQueryKeys[KEY_CUSTOMER_OUTSTANDING] == queryKey
        val seq = nextSeq(KEY_CUSTOMER_OUTSTANDING)
        _uiState.update {
            it.copy(
                isCustomerOutstandingLoading = true,
                customerOutstandingError = null,
                customerOutstanding = if (sameQuery) it.customerOutstanding else null,
            )
        }

        viewModelScope.launch {
            val result = reportsRepository.getCustomerOutstanding(
                branchId = branchId,
                includeZeroBalance = state.customerIncludeZero,
                search = search,
                expectedGeneration = gen,
            )
            if (!isCurrent(KEY_CUSTOMER_OUTSTANDING, seq, gen)) return@launch
            when (result) {
                is AppResult.Success -> {
                    loadedQueryKeys[KEY_CUSTOMER_OUTSTANDING] = queryKey
                    _uiState.update {
                        it.copy(
                            isCustomerOutstandingLoading = false,
                            customerOutstanding = result.value,
                            customerOutstandingError = null,
                        )
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isCustomerOutstandingLoading = false,
                        customerOutstanding = if (sameQuery) it.customerOutstanding else null,
                        customerOutstandingError = result.error,
                    )
                }
            }
        }
    }

    fun loadDateRangeSales() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        val (from, to) = validateDateRange(state.fromDate, state.toDate) ?: return
        val branchIds = scopedBranchIds(state)
        val category = state.dateRangeCategoryFilter.trim()
        val queryKey = "from=$from|to=$to|branch=${branchKey(branchIds)}|cat=$category"
        val sameQuery = loadedQueryKeys[KEY_DATE_RANGE_SALES] == queryKey
        val seq = nextSeq(KEY_DATE_RANGE_SALES)
        _uiState.update {
            it.copy(
                isDateRangeSalesLoading = true,
                dateRangeSalesError = null,
                dateRangeSales = if (sameQuery) it.dateRangeSales else null,
            )
        }

        viewModelScope.launch {
            val result = reportsRepository.getDateRangeSales(
                from = from,
                to = to,
                branchIds = branchIds,
                category = category,
                expectedGeneration = gen,
            )
            if (!isCurrent(KEY_DATE_RANGE_SALES, seq, gen)) return@launch
            when (result) {
                is AppResult.Success -> {
                    loadedQueryKeys[KEY_DATE_RANGE_SALES] = queryKey
                    _uiState.update {
                        it.copy(isDateRangeSalesLoading = false, dateRangeSales = result.value, dateRangeSalesError = null)
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isDateRangeSalesLoading = false,
                        dateRangeSales = if (sameQuery) it.dateRangeSales else null,
                        dateRangeSalesError = result.error,
                    )
                }
            }
        }
    }

    fun loadDiscountsAndReturns() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        val (from, to) = validateDateRange(state.fromDate, state.toDate) ?: return
        val branchIds = scopedBranchIds(state)
        val queryKey = "from=$from|to=$to|branch=${branchKey(branchIds)}"
        val sameQuery = loadedQueryKeys[KEY_DISCOUNTS_RETURNS] == queryKey
        val seq = nextSeq(KEY_DISCOUNTS_RETURNS)
        _uiState.update {
            it.copy(
                isDiscountsReturnsLoading = true,
                discountsReturnsError = null,
                discountsAndReturns = if (sameQuery) it.discountsAndReturns else null,
            )
        }

        viewModelScope.launch {
            val result = reportsRepository.getDiscountsAndReturns(
                from = from,
                to = to,
                branchIds = branchIds,
                expectedGeneration = gen,
            )
            if (!isCurrent(KEY_DISCOUNTS_RETURNS, seq, gen)) return@launch
            when (result) {
                is AppResult.Success -> {
                    loadedQueryKeys[KEY_DISCOUNTS_RETURNS] = queryKey
                    _uiState.update {
                        it.copy(
                            isDiscountsReturnsLoading = false,
                            discountsAndReturns = result.value,
                            discountsReturnsError = null,
                        )
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isDiscountsReturnsLoading = false,
                        discountsAndReturns = if (sameQuery) it.discountsAndReturns else null,
                        discountsReturnsError = result.error,
                    )
                }
            }
        }
    }

    fun loadSupplierOutstanding() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        val branchId = scopedSingleBranchId(state)
        val search = state.supplierSearch.trim()
        val queryKey = "branch=${singleBranchKey(branchId)}|zero=${state.supplierIncludeZero}|q=$search"
        val sameQuery = loadedQueryKeys[KEY_SUPPLIER_OUTSTANDING] == queryKey
        val seq = nextSeq(KEY_SUPPLIER_OUTSTANDING)
        _uiState.update {
            it.copy(
                isSupplierOutstandingLoading = true,
                supplierOutstandingError = null,
                supplierOutstanding = if (sameQuery) it.supplierOutstanding else null,
            )
        }

        viewModelScope.launch {
            val result = reportsRepository.getSupplierOutstanding(
                branchId = branchId,
                includeZeroBalance = state.supplierIncludeZero,
                search = search,
                expectedGeneration = gen,
            )
            if (!isCurrent(KEY_SUPPLIER_OUTSTANDING, seq, gen)) return@launch
            when (result) {
                is AppResult.Success -> {
                    loadedQueryKeys[KEY_SUPPLIER_OUTSTANDING] = queryKey
                    _uiState.update {
                        it.copy(
                            isSupplierOutstandingLoading = false,
                            supplierOutstanding = result.value,
                            supplierOutstandingError = null,
                        )
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isSupplierOutstandingLoading = false,
                        supplierOutstanding = if (sameQuery) it.supplierOutstanding else null,
                        supplierOutstandingError = result.error,
                    )
                }
            }
        }
    }

    fun loadStockAdjustments() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        val (from, to) = validateDateRange(state.fromDate, state.toDate) ?: return
        val branchIds = scopedBranchIds(state)
        val types = state.selectedMovementTypes.sorted().takeIf { it.isNotEmpty() }
        val queryKey = "from=$from|to=$to|branch=${branchKey(branchIds)}|types=${types?.joinToString(",").orEmpty()}"
        val sameQuery = loadedQueryKeys[KEY_STOCK_ADJUSTMENTS] == queryKey
        val seq = nextSeq(KEY_STOCK_ADJUSTMENTS)
        _uiState.update {
            it.copy(
                isStockAdjustmentsLoading = true,
                stockAdjustmentsError = null,
                stockAdjustments = if (sameQuery) it.stockAdjustments else null,
            )
        }

        viewModelScope.launch {
            val result = reportsRepository.getStockAdjustments(
                from = from,
                to = to,
                branchIds = branchIds,
                movementTypes = types,
                expectedGeneration = gen,
            )
            if (!isCurrent(KEY_STOCK_ADJUSTMENTS, seq, gen)) return@launch
            when (result) {
                is AppResult.Success -> {
                    loadedQueryKeys[KEY_STOCK_ADJUSTMENTS] = queryKey
                    _uiState.update {
                        it.copy(
                            isStockAdjustmentsLoading = false,
                            stockAdjustments = result.value,
                            stockAdjustmentsError = null,
                        )
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isStockAdjustmentsLoading = false,
                        stockAdjustments = if (sameQuery) it.stockAdjustments else null,
                        stockAdjustmentsError = result.error,
                    )
                }
            }
        }
    }

    fun loadProfitAndLoss() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        if (!state.canViewProfitAndLoss) {
            loadedQueryKeys.remove(KEY_PNL)
            _uiState.update {
                it.copy(
                    isProfitAndLossLoading = false,
                    profitAndLoss = null,
                    profitAndLossError = null,
                )
            }
            return
        }
        val (from, to) = validateDateRange(state.fromDate, state.toDate) ?: return
        val branchIds = scopedBranchIds(state)
        val queryKey = "from=$from|to=$to|branch=${branchKey(branchIds)}"
        val sameQuery = loadedQueryKeys[KEY_PNL] == queryKey
        val seq = nextSeq(KEY_PNL)
        _uiState.update {
            it.copy(
                isProfitAndLossLoading = true,
                profitAndLossError = null,
                profitAndLoss = if (sameQuery) it.profitAndLoss else null,
            )
        }

        viewModelScope.launch {
            val result = reportsRepository.getProfitAndLoss(
                from = from,
                to = to,
                branchIds = branchIds,
                expectedGeneration = gen,
            )
            if (!isCurrent(KEY_PNL, seq, gen)) return@launch
            if (!_uiState.value.canViewProfitAndLoss) {
                loadedQueryKeys.remove(KEY_PNL)
                _uiState.update { it.copy(isProfitAndLossLoading = false, profitAndLoss = null, profitAndLossError = null) }
                return@launch
            }
            when (result) {
                is AppResult.Success -> {
                    loadedQueryKeys[KEY_PNL] = queryKey
                    _uiState.update {
                        it.copy(isProfitAndLossLoading = false, profitAndLoss = result.value, profitAndLossError = null)
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isProfitAndLossLoading = false,
                        profitAndLoss = if (sameQuery) it.profitAndLoss else null,
                        profitAndLossError = result.error,
                    )
                }
            }
        }
    }

    fun loadSavingsReport() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        val (from, to) = validateDateRange(state.fromDate, state.toDate) ?: return
        val branchId = scopedSingleBranchId(state)
        val queryKey = "from=$from|to=$to|branch=${singleBranchKey(branchId)}"
        val sameQuery = loadedQueryKeys[KEY_SAVINGS] == queryKey
        val seq = nextSeq(KEY_SAVINGS)
        _uiState.update {
            it.copy(
                isSavingsLoading = true,
                savingsError = null,
                savingsReport = if (sameQuery) it.savingsReport else null,
            )
        }

        viewModelScope.launch {
            val result = reportsRepository.getSavingsReport(
                fromDate = from,
                toDate = to,
                branchId = branchId,
                expectedGeneration = gen,
            )
            if (!isCurrent(KEY_SAVINGS, seq, gen)) return@launch
            when (result) {
                is AppResult.Success -> {
                    loadedQueryKeys[KEY_SAVINGS] = queryKey
                    _uiState.update {
                        it.copy(isSavingsLoading = false, savingsReport = result.value, savingsError = null)
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isSavingsLoading = false,
                        savingsReport = if (sameQuery) it.savingsReport else null,
                        savingsError = result.error,
                    )
                }
            }
        }
    }

    fun loadEmployeeAdvances() {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        // Owner-only endpoint on backend; skip network call for non-owners to avoid unnecessary 403 errors.
        if (!state.canViewEmployeeAdvances) {
            loadedQueryKeys.remove(KEY_ADVANCES)
            _uiState.update {
                it.copy(
                    isEmployeeAdvancesLoading = false,
                    employeeAdvancesReport = null,
                    employeeAdvancesError = null,
                )
            }
            return
        }
        val asOf = validateIsoDate(state.selectedDate, "as-of") ?: return
        val branchId = scopedSingleBranchId(state)
        val queryKey = "asOf=$asOf|branch=${singleBranchKey(branchId)}|settled=${state.advancesIncludeSettled}"
        val sameQuery = loadedQueryKeys[KEY_ADVANCES] == queryKey
        val seq = nextSeq(KEY_ADVANCES)
        _uiState.update {
            it.copy(
                isEmployeeAdvancesLoading = true,
                employeeAdvancesError = null,
                filterError = null,
                employeeAdvancesReport = if (sameQuery) it.employeeAdvancesReport else null,
            )
        }

        viewModelScope.launch {
            val result = reportsRepository.getEmployeeAdvanceBalances(
                asOfDate = asOf,
                branchId = branchId,
                includeSettled = state.advancesIncludeSettled,
                expectedGeneration = gen,
            )
            if (!isCurrent(KEY_ADVANCES, seq, gen)) return@launch
            if (!_uiState.value.canViewEmployeeAdvances) {
                loadedQueryKeys.remove(KEY_ADVANCES)
                _uiState.update { it.copy(isEmployeeAdvancesLoading = false, employeeAdvancesReport = null, employeeAdvancesError = null) }
                return@launch
            }
            when (result) {
                is AppResult.Success -> {
                    loadedQueryKeys[KEY_ADVANCES] = queryKey
                    _uiState.update {
                        it.copy(
                            isEmployeeAdvancesLoading = false,
                            employeeAdvancesReport = result.value,
                            employeeAdvancesError = null,
                        )
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(
                        isEmployeeAdvancesLoading = false,
                        employeeAdvancesReport = if (sameQuery) it.employeeAdvancesReport else null,
                        employeeAdvancesError = result.error,
                    )
                }
            }
        }
    }

    // --- Export & Print Actions ---

    fun downloadAndShareExport(
        kind: ExportReportKind,
        format: String,
        printPdfInstead: Boolean = false,
    ) {
        val (gen, session) = authRepository.sessionSnapshotWithGeneration()
        if (session == null) return
        val state = _uiState.value
        if (!state.canViewReports) return
        if (state.activeExportKey != null) return

        val normalizedFormat = if (kind == ExportReportKind.DAILY_SALES_PDF) {
            ReportExportFormats.PDF
        } else {
            format.trim().lowercase()
        }

        val branchIds = scopedBranchIds(state)
        val allowedClasses = state.selectedLedgerClassifications
            .filter { it in state.availableLedgerClassifications }
            .takeIf { it.isNotEmpty() }

        val singleDate = if (kind == ExportReportKind.DAILY_SALES_PDF) {
            validateIsoDate(state.selectedDate, "report") ?: return
        } else {
            null
        }
        val period = if (kind in setOf(
                ExportReportKind.BUSINESS_LEDGER,
                ExportReportKind.DATE_RANGE_SALES,
                ExportReportKind.DISCOUNTS_RETURNS,
                ExportReportKind.STOCK_ADJUSTMENTS,
                ExportReportKind.PROFIT_AND_LOSS,
                ExportReportKind.GSTR1,
            )
        ) {
            validateDateRange(state.fromDate, state.toDate) ?: return
        } else {
            null
        }

        if (kind == ExportReportKind.PROFIT_AND_LOSS && !state.canViewProfitAndLoss) {
            _uiState.update {
                it.copy(
                    exportError = ApiError(
                        code = "forbidden",
                        message = "Profit & Loss export requires Owner access or both reports:profit:view and expenses:manage.",
                    ),
                )
            }
            return
        }

        val exportKey = "${kind.name}:$normalizedFormat:${if (printPdfInstead) "print" else "share"}"
        val seq = nextSeq(KEY_EXPORT)
        inFlightExportKind = kind
        _uiState.update { it.copy(activeExportKey = exportKey, exportError = null, filterError = null) }

        viewModelScope.launch {
            val result: AppResult<ExportFilePayload> = when (kind) {
                ExportReportKind.DAILY_SALES_PDF ->
                    reportsRepository.getDailySalesPdf(date = singleDate, branchIds = branchIds, expectedGeneration = gen)

                ExportReportKind.MONTHLY_SALES ->
                    if (printPdfInstead && normalizedFormat == ReportExportFormats.PDF) {
                        reportsRepository.getMonthlySalesPdf(state.selectedYear, state.selectedMonth, branchIds, gen)
                    } else {
                        reportsRepository.exportMonthlySales(state.selectedYear, state.selectedMonth, branchIds, normalizedFormat, gen)
                    }

                ExportReportKind.BUSINESS_LEDGER ->
                    if (printPdfInstead && normalizedFormat == ReportExportFormats.PDF) {
                        reportsRepository.getBusinessLedgerPdf(period!!.first, period.second, branchIds, allowedClasses, gen)
                    } else {
                        reportsRepository.exportBusinessLedger(period!!.first, period.second, branchIds, allowedClasses, normalizedFormat, gen)
                    }

                ExportReportKind.DATE_RANGE_SALES ->
                    if (printPdfInstead && normalizedFormat == ReportExportFormats.PDF) {
                        reportsRepository.getDateRangeSalesPdf(period!!.first, period.second, branchIds, state.dateRangeCategoryFilter, null, gen)
                    } else {
                        reportsRepository.exportDateRangeSales(period!!.first, period.second, branchIds, state.dateRangeCategoryFilter, null, normalizedFormat, gen)
                    }

                ExportReportKind.DISCOUNTS_RETURNS ->
                    if (printPdfInstead && normalizedFormat == ReportExportFormats.PDF) {
                        reportsRepository.getDiscountsAndReturnsPdf(period!!.first, period.second, branchIds, gen)
                    } else {
                        reportsRepository.exportDiscountsAndReturns(period!!.first, period.second, branchIds, normalizedFormat, gen)
                    }

                ExportReportKind.SUPPLIER_OUTSTANDING ->
                    if (printPdfInstead && normalizedFormat == ReportExportFormats.PDF) {
                        reportsRepository.getSupplierOutstandingPdf(scopedSingleBranchId(state), state.supplierIncludeZero, state.supplierSearch, gen)
                    } else {
                        reportsRepository.exportSupplierOutstanding(scopedSingleBranchId(state), state.supplierIncludeZero, state.supplierSearch, normalizedFormat, gen)
                    }

                ExportReportKind.STOCK_ADJUSTMENTS ->
                    if (printPdfInstead && normalizedFormat == ReportExportFormats.PDF) {
                        reportsRepository.getStockAdjustmentsPdf(
                            from = period!!.first,
                            to = period.second,
                            branchIds = branchIds,
                            movementTypes = state.selectedMovementTypes.toList().takeIf { it.isNotEmpty() },
                            expectedGeneration = gen,
                        )
                    } else {
                        reportsRepository.exportStockAdjustments(
                            from = period!!.first,
                            to = period.second,
                            branchIds = branchIds,
                            movementTypes = state.selectedMovementTypes.toList().takeIf { it.isNotEmpty() },
                            format = normalizedFormat,
                            expectedGeneration = gen,
                        )
                    }

                ExportReportKind.PROFIT_AND_LOSS ->
                    if (printPdfInstead && normalizedFormat == ReportExportFormats.PDF) {
                        reportsRepository.getProfitAndLossPdf(period!!.first, period.second, branchIds, gen)
                    } else {
                        reportsRepository.exportProfitAndLoss(period!!.first, period.second, branchIds, normalizedFormat, gen)
                    }

                ExportReportKind.INVENTORY ->
                    reportsRepository.exportInventory(
                        categories = state.inventoryCategoryFilter
                            .split(',')
                            .mapNotNull { it.trim().takeIf(String::isNotEmpty) }
                            .takeIf { it.isNotEmpty() },
                        branchIds = branchIds,
                        format = normalizedFormat,
                        expectedGeneration = gen,
                    )

                ExportReportKind.GSTR1 ->
                    reportsRepository.exportGstr1(
                        from = period!!.first,
                        to = period.second,
                        format = normalizedFormat,
                        expectedGeneration = gen,
                    )
            }

            if (!isCurrent(KEY_EXPORT, seq, gen)) return@launch
            inFlightExportKind = null

            // Re-evaluate live permissions after download completes in case access was revoked mid-flight.
            val latestState = _uiState.value
            if (!latestState.canViewReports || (kind == ExportReportKind.PROFIT_AND_LOSS && !latestState.canViewProfitAndLoss)) {
                _uiState.update {
                    it.copy(
                        activeExportKey = null,
                        lastExportFileName = null,
                        exportError = ApiError(
                            code = "forbidden",
                            message = "Permission changed while downloading. Export was discarded.",
                        ),
                    )
                }
                return@launch
            }

            when (result) {
                is AppResult.Success -> {
                    val payload = result.value
                    _uiState.update {
                        it.copy(
                            activeExportKey = null,
                            exportError = null,
                            lastExportFileName = payload.fileName,
                        )
                    }
                    if (printPdfInstead && payload.mimeType == ReportExportFormats.MIME_PDF) {
                        _events.trySend(ReportsEvent.PrintPdf(payload.fileName.removeSuffix(".pdf"), payload.bytes))
                    } else {
                        _events.trySend(ReportsEvent.ShareExport(payload))
                    }
                }
                is AppResult.Failure -> _uiState.update {
                    it.copy(activeExportKey = null, exportError = result.error)
                }
            }
        }
    }

    fun reportExportError(error: ApiError) {
        _uiState.update { it.copy(exportError = error) }
    }

    fun dismissOverviewError() = _uiState.update { it.copy(overviewError = null) }
    fun dismissDailySalesError() = _uiState.update { it.copy(dailySalesError = null) }
    fun dismissMonthlySalesError() = _uiState.update { it.copy(monthlySalesError = null) }
    fun dismissBusinessLedgerError() = _uiState.update { it.copy(businessLedgerError = null) }
    fun dismissDayEndError() = _uiState.update { it.copy(dayEndError = null) }
    fun dismissCustomerOutstandingError() = _uiState.update { it.copy(customerOutstandingError = null) }
    fun dismissDateRangeSalesError() = _uiState.update { it.copy(dateRangeSalesError = null) }
    fun dismissDiscountsReturnsError() = _uiState.update { it.copy(discountsReturnsError = null) }
    fun dismissSupplierOutstandingError() = _uiState.update { it.copy(supplierOutstandingError = null) }
    fun dismissStockAdjustmentsError() = _uiState.update { it.copy(stockAdjustmentsError = null) }
    fun dismissProfitAndLossError() = _uiState.update { it.copy(profitAndLossError = null) }
    fun dismissSavingsError() = _uiState.update { it.copy(savingsError = null) }
    fun dismissEmployeeAdvancesError() = _uiState.update { it.copy(employeeAdvancesError = null) }
    fun dismissExportError() = _uiState.update { it.copy(exportError = null) }
    fun dismissFilterError() = _uiState.update { it.copy(filterError = null) }

    companion object {
        private const val KEY_OVERVIEW = "overview"
        private const val KEY_DAILY_SALES = "daily_sales"
        private const val KEY_MONTHLY_SALES = "monthly_sales"
        private const val KEY_LEDGER = "ledger"
        private const val KEY_DAY_END = "day_end"
        private const val KEY_CUSTOMER_OUTSTANDING = "customer_outstanding"
        private const val KEY_DATE_RANGE_SALES = "date_range_sales"
        private const val KEY_DISCOUNTS_RETURNS = "discounts_returns"
        private const val KEY_SUPPLIER_OUTSTANDING = "supplier_outstanding"
        private const val KEY_STOCK_ADJUSTMENTS = "stock_adjustments"
        private const val KEY_PNL = "pnl"
        private const val KEY_SAVINGS = "savings"
        private const val KEY_ADVANCES = "advances"
        private const val KEY_EXPORT = "export"
    }
}
