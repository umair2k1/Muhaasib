package com.muhaasib.app.ui.reports

import androidx.compose.foundation.background
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.KeyboardArrowLeft
import androidx.compose.material.icons.automirrored.filled.KeyboardArrowRight
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.filled.Info
import androidx.compose.material.icons.filled.Print
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Share
import androidx.compose.material.icons.filled.Warning
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.PrimaryScrollableTabRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import kotlinx.coroutines.delay
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.BusinessLedgerClassificationSummaryDto
import com.muhaasib.app.api.generated.models.BusinessLedgerEntryDto
import com.muhaasib.app.api.generated.models.CustomerOutstandingRowDto
import com.muhaasib.app.api.generated.models.EmployeeAdvanceBalanceRowDto
import com.muhaasib.app.api.generated.models.ProfitAndLossMetricsDto
import com.muhaasib.app.api.generated.models.StockAdjustmentEntryDto
import com.muhaasib.app.api.generated.models.SupplierOutstandingRowDto
import com.muhaasib.app.data.repository.BusinessLedgerClassifications
import com.muhaasib.app.data.repository.DashboardDailyRevenuePointDto
import com.muhaasib.app.data.repository.ReportExportFormats
import com.muhaasib.app.data.repository.StockAdjustmentMovementTypes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLinearLoadingIndicator
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.formatIsolatedSignedDelta
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal
import java.math.RoundingMode
import java.time.Clock
import java.time.LocalDate
import java.time.Month
import java.time.ZoneId
import java.time.ZonedDateTime
import java.time.format.TextStyle
import java.util.Locale

internal val REPORTS_BUSINESS_ZONE: ZoneId = ZoneId.of("Asia/Kolkata")

internal fun formatReportDateLabel(
    dateText: String,
    locale: Locale,
    today: LocalDate,
    todayLabel: String,
    yesterdayLabel: String,
): String {
    val parsed = runCatching { LocalDate.parse(dateText.trim()) }.getOrNull() ?: return dateText
    return MuhaasibDateFormatters.friendlyDate(
        isoDate = parsed.toString(),
        locale = locale,
        zoneId = REPORTS_BUSINESS_ZONE,
        today = today,
        todayLabel = todayLabel,
        yesterdayLabel = yesterdayLabel,
    )
}

@Composable
private fun rememberBusinessToday(
    todayOverride: LocalDate? = null,
    zoneId: ZoneId = REPORTS_BUSINESS_ZONE,
): LocalDate {
    if (todayOverride != null) return todayOverride
    val clock = remember(zoneId) { Clock.system(zoneId) }
    var today by remember(clock) { mutableStateOf(LocalDate.now(clock)) }
    val lifecycleOwner = LocalLifecycleOwner.current

    DisposableEffect(lifecycleOwner, clock) {
        val observer = LifecycleEventObserver { _, event ->
            if (event == Lifecycle.Event.ON_RESUME) {
                today = LocalDate.now(clock)
            }
        }
        lifecycleOwner.lifecycle.addObserver(observer)
        onDispose { lifecycleOwner.lifecycle.removeObserver(observer) }
    }

    LaunchedEffect(today, clock) {
        val now = ZonedDateTime.now(clock)
        val nextMidnightMs = now.toLocalDate()
            .plusDays(1)
            .atStartOfDay(zoneId)
            .toInstant()
            .toEpochMilli()
        val waitMs = (nextMidnightMs - now.toInstant().toEpochMilli()).coerceAtLeast(1_000L)
        delay(waitMs)
        today = LocalDate.now(clock)
    }

    return today
}

@Composable
fun ReportsScreen(
    state: ReportsUiState,
    onSelectTab: (ReportsTab) -> Unit,
    onSelectPrioritySection: (PriorityReportSection) -> Unit,
    onSelectOperationalSection: (OperationalReportSection) -> Unit,
    onSetBranchScoped: (Boolean) -> Unit,
    onSetSelectedDate: (String) -> Unit,
    onStepSelectedDate: (Long) -> Unit,
    onStepMonth: (Long) -> Unit,
    onSetDateRange: (String, String) -> Unit,
    onApplyPresetDays: (Long) -> Unit,
    onApplyCurrentMonthPreset: () -> Unit,
    onSetDayEndBranch: (String) -> Unit,
    onSetCustomerSearch: (String) -> Unit,
    onSetCustomerIncludeZero: (Boolean) -> Unit,
    onSetSupplierSearch: (String) -> Unit,
    onSetSupplierIncludeZero: (Boolean) -> Unit,
    onToggleLedgerClassification: (String) -> Unit,
    onClearLedgerClassifications: () -> Unit,
    onSetDateRangeCategoryFilter: (String) -> Unit,
    onSetInventoryCategoryFilter: (String) -> Unit,
    onToggleMovementType: (String) -> Unit,
    onSetAdvancesIncludeSettled: (Boolean) -> Unit,
    onRefresh: () -> Unit,
    onExport: (ExportReportKind, String, Boolean) -> Unit,
    onDismissOverviewError: () -> Unit,
    onDismissDailySalesError: () -> Unit,
    onDismissMonthlySalesError: () -> Unit,
    onDismissBusinessLedgerError: () -> Unit,
    onDismissDayEndError: () -> Unit,
    onDismissCustomerOutstandingError: () -> Unit,
    onDismissDateRangeSalesError: () -> Unit,
    onDismissDiscountsReturnsError: () -> Unit,
    onDismissSupplierOutstandingError: () -> Unit,
    onDismissStockAdjustmentsError: () -> Unit,
    onDismissProfitAndLossError: () -> Unit,
    onDismissSavingsError: () -> Unit,
    onDismissEmployeeAdvancesError: () -> Unit,
    onDismissExportError: () -> Unit,
    onDismissFilterError: () -> Unit,
    modifier: Modifier = Modifier,
    todayOverride: LocalDate? = null,
) {
    val businessToday = rememberBusinessToday(todayOverride = todayOverride)
    Column(modifier = modifier.fillMaxSize()) {
        if (!state.canViewReports) {
            Box(
                modifier = Modifier
                    .fillMaxSize()
                    .padding(16.dp),
                contentAlignment = Alignment.Center,
            ) {
                Text(
                    text = stringResource(R.string.reports_permission_required),
                    style = MaterialTheme.typography.bodyLarge,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            return@Column
        }

        val tabs = ReportsTab.entries
        PrimaryScrollableTabRow(selectedTabIndex = tabs.indexOf(state.selectedTab), edgePadding = 12.dp) {
            tabs.forEach { tab ->
                val titleRes = when (tab) {
                    ReportsTab.OVERVIEW -> R.string.reports_tab_overview
                    ReportsTab.PRIORITY -> R.string.reports_tab_priority
                    ReportsTab.OPERATIONAL -> R.string.reports_tab_operational
                    ReportsTab.EXPORTS -> R.string.reports_tab_exports
                }
                Tab(
                    selected = state.selectedTab == tab,
                    onClick = { onSelectTab(tab) },
                    text = { Text(stringResource(titleRes), maxLines = 1) },
                )
            }
        }

        if (state.activeExportKey != null) {
            MuhaasibLinearLoadingIndicator()
        }

        // Branch scope bar + Refresh
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            if (state.activeBranchId != null) {
                FilterChip(
                    selected = !state.branchScoped,
                    onClick = { onSetBranchScoped(false) },
                    label = { Text(stringResource(R.string.reports_scope_all_shops)) },
                )
                FilterChip(
                    selected = state.branchScoped,
                    onClick = { onSetBranchScoped(true) },
                    label = { Text(stringResource(R.string.reports_scope_current_shop)) },
                )
            }
            Spacer(Modifier.weight(1f))
            IconButton(onClick = onRefresh) {
                Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
            }
        }

        if (state.filterError != null) {
            ApiErrorBanner(
                error = state.filterError,
                onDismiss = onDismissFilterError,
                screenContext = "Reports / Filters",
                modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp),
            )
        }
        if (state.exportError != null) {
            ApiErrorBanner(
                error = state.exportError,
                onDismiss = onDismissExportError,
                screenContext = "Reports / Exports",
                modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp),
            )
        }

        when (state.selectedTab) {
            ReportsTab.OVERVIEW -> OverviewTabContent(
                state = state,
                businessToday = businessToday,
                onStepSelectedDate = onStepSelectedDate,
                onRefresh = onRefresh,
                onExportDailyPdf = { onExport(ExportReportKind.DAILY_SALES_PDF, ReportExportFormats.PDF, false) },
                onDismissError = onDismissOverviewError,
            )

            ReportsTab.PRIORITY -> PriorityTabContent(
                state = state,
                onSelectSection = onSelectPrioritySection,
                onSetSelectedDate = onSetSelectedDate,
                onStepSelectedDate = onStepSelectedDate,
                onStepMonth = onStepMonth,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onSetDayEndBranch = onSetDayEndBranch,
                onSetCustomerSearch = onSetCustomerSearch,
                onSetCustomerIncludeZero = onSetCustomerIncludeZero,
                onToggleLedgerClassification = onToggleLedgerClassification,
                onClearLedgerClassifications = onClearLedgerClassifications,
                onRefresh = onRefresh,
                onExport = onExport,
                onDismissDailySalesError = onDismissDailySalesError,
                onDismissMonthlySalesError = onDismissMonthlySalesError,
                onDismissBusinessLedgerError = onDismissBusinessLedgerError,
                onDismissDayEndError = onDismissDayEndError,
                onDismissCustomerOutstandingError = onDismissCustomerOutstandingError,
            )

            ReportsTab.OPERATIONAL -> OperationalTabContent(
                state = state,
                onSelectSection = onSelectOperationalSection,
                onSetSelectedDate = onSetSelectedDate,
                onStepSelectedDate = onStepSelectedDate,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onSetSupplierSearch = onSetSupplierSearch,
                onSetSupplierIncludeZero = onSetSupplierIncludeZero,
                onSetDateRangeCategoryFilter = onSetDateRangeCategoryFilter,
                onToggleMovementType = onToggleMovementType,
                onSetAdvancesIncludeSettled = onSetAdvancesIncludeSettled,
                onRefresh = onRefresh,
                onExport = onExport,
                onDismissDateRangeSalesError = onDismissDateRangeSalesError,
                onDismissDiscountsReturnsError = onDismissDiscountsReturnsError,
                onDismissSupplierOutstandingError = onDismissSupplierOutstandingError,
                onDismissStockAdjustmentsError = onDismissStockAdjustmentsError,
                onDismissProfitAndLossError = onDismissProfitAndLossError,
                onDismissSavingsError = onDismissSavingsError,
                onDismissEmployeeAdvancesError = onDismissEmployeeAdvancesError,
            )

            ReportsTab.EXPORTS -> ExportsTabContent(
                state = state,
                onSetSelectedDate = onSetSelectedDate,
                onStepMonth = onStepMonth,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onSetInventoryCategoryFilter = onSetInventoryCategoryFilter,
                onExport = onExport,
            )
        }
    }
}

@Composable
private fun OverviewTabContent(
    state: ReportsUiState,
    businessToday: LocalDate,
    onStepSelectedDate: (Long) -> Unit,
    onRefresh: () -> Unit,
    onExportDailyPdf: () -> Unit,
    onDismissError: () -> Unit,
) {
    val dash = state.dashboard
    val daily = state.overviewDailySales
    val comparison = state.branchComparison

    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.overviewError != null) {
            item(key = "overview-error") {
                ApiErrorBanner(
                    error = state.overviewError,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Reports / Overview",
                )
            }
        }

        item(key = "overview-date") {
            DateStepperRow(
                dateText = state.selectedDate,
                onPrev = { onStepSelectedDate(-1) },
                onNext = { onStepSelectedDate(1) },
                prevContentDescription = stringResource(R.string.reports_cd_prev_date),
                nextContentDescription = stringResource(R.string.reports_cd_next_date),
                today = businessToday,
            )
        }

        if (state.isOverviewLoading && dash == null && daily == null) {
            item(key = "overview-loading") { LoadingRow() }
        }

        if (dash != null) {
            item(key = "overview-kpis") {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                        MetricCard(
                            label = stringResource(R.string.reports_today_revenue),
                            value = Formatters.currency(dash.todayRevenue),
                            subtext = stringResource(R.string.reports_invoices_count_format, dash.todayInvoiceCount),
                            modifier = Modifier.weight(1f),
                        )
                        MetricCard(
                            label = stringResource(R.string.reports_monthly_profit),
                            value = Formatters.currency(dash.monthlyProfit),
                            subtext = stringResource(R.string.reports_current_month_label),
                            modifier = Modifier.weight(1f),
                        )
                    }
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                        MetricCard(
                            label = stringResource(R.string.reports_low_stock_items),
                            value = dash.lowStockItems.size.toString(),
                            subtext = stringResource(R.string.reports_stock_discrepancies_format, dash.pendingStockDiscrepancyCount),
                            modifier = Modifier.weight(1f),
                        )
                        if (state.pendingApprovalsCount != null) {
                            MetricCard(
                                label = stringResource(R.string.reports_pending_approvals),
                                value = state.pendingApprovalsCount.toString(),
                                subtext = stringResource(R.string.reports_owner_action_label),
                                modifier = Modifier.weight(1f),
                            )
                        } else if (daily != null) {
                            MetricCard(
                                label = stringResource(R.string.reports_collected_today),
                                value = Formatters.currency(daily.collectedAmount),
                                subtext = stringResource(R.string.reports_outstanding_format, Formatters.currency(daily.outstandingAmount)),
                                modifier = Modifier.weight(1f),
                            )
                        }
                    }
                }
            }
        }

        if (daily != null) {
            item(key = "overview-cash-summary") {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(
                                text = stringResource(R.string.reports_cash_payment_summary),
                                style = MaterialTheme.typography.titleSmall,
                                fontWeight = FontWeight.SemiBold,
                            )
                            TextButton(
                                onClick = onExportDailyPdf,
                                enabled = state.activeExportKey == null,
                            ) {
                                Icon(Icons.Default.Share, contentDescription = null, modifier = Modifier.size(16.dp))
                                Spacer(Modifier.width(4.dp))
                                Text(stringResource(R.string.reports_format_pdf))
                            }
                        }
                        KeyValueRow(stringResource(R.string.reports_payment_cash), Formatters.currency(daily.payments.cash))
                        KeyValueRow(stringResource(R.string.reports_payment_upi), Formatters.currency(daily.payments.upi))
                        KeyValueRow(
                            stringResource(R.string.reports_payment_card),
                            Formatters.currency(daily.payments.debitCard + daily.payments.creditCard),
                        )
                        KeyValueRow(stringResource(R.string.reports_payment_other), Formatters.currency(daily.payments.other))
                        HorizontalDivider()
                        KeyValueRow(
                            stringResource(R.string.reports_collected_total),
                            Formatters.currency(daily.collectedAmount),
                            emphasize = true,
                        )
                        KeyValueRow(
                            stringResource(R.string.reports_savings_liability_note_label),
                            Formatters.currency(daily.savingsDepositsCollected),
                        )
                        AccountingNote(stringResource(R.string.reports_separation_banner))
                    }
                }
            }
        }

        if (dash != null && dash.sevenDayRevenue.isNotEmpty()) {
            item(key = "overview-chart") {
                SevenDayRevenueCard(points = dash.sevenDayRevenue, today = businessToday)
            }
        }

        if (comparison != null && comparison.branches.isNotEmpty()) {
            item(key = "overview-compare") {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Text(
                            text = stringResource(R.string.reports_branch_comparison),
                            style = MaterialTheme.typography.titleSmall,
                            fontWeight = FontWeight.SemiBold,
                        )
                        if (state.branchScoped) {
                            Text(
                                text = stringResource(R.string.reports_scope_note_all_accessible),
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        val maxBranchRev = comparison.branches.maxOfOrNull { it.revenue }
                            ?.takeIf { it > BigDecimal.ZERO } ?: BigDecimal.ONE
                        comparison.branches.forEach { row ->
                            val frac = row.revenue.divide(maxBranchRev, 4, RoundingMode.HALF_UP)
                                .toFloat()
                                .coerceIn(0f, 1f)
                            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                KeyValueRow(
                                    label = "${row.branchName} (${row.invoiceCount})",
                                    value = Formatters.currency(row.revenue),
                                )
                                Box(
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .height(6.dp)
                                        .clip(MuhaasibShapeTokens.Pill)
                                        .background(MaterialTheme.colorScheme.surfaceContainerHighest),
                                ) {
                                    if (frac > 0f) {
                                        Box(
                                            modifier = Modifier
                                                .fillMaxWidth(frac.coerceAtLeast(0.04f))
                                                .height(6.dp)
                                                .clip(MuhaasibShapeTokens.Pill)
                                                .background(MaterialTheme.colorScheme.primary),
                                        )
                                    }
                                }
                            }
                        }
                        val hideDuplicateConsolidated = comparison.branches.size == 1 &&
                            comparison.consolidated.branchName.equals(
                                comparison.branches.first().branchName,
                                ignoreCase = true,
                            )
                        if (!hideDuplicateConsolidated) {
                            HorizontalDivider()
                            KeyValueRow(
                                label = comparison.consolidated.branchName.ifBlank { stringResource(R.string.reports_consolidated_label) },
                                value = Formatters.currency(comparison.consolidated.revenue),
                                emphasize = true,
                            )
                        }
                    }
                }
            }
        }

        if (dash != null && dash.topSellingItems.isNotEmpty()) {
            item(key = "overview-top-items") {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Text(
                            text = stringResource(R.string.reports_top_selling_items),
                            style = MaterialTheme.typography.titleSmall,
                            fontWeight = FontWeight.SemiBold,
                        )
                        dash.topSellingItems.forEach { item ->
                            KeyValueRow(item.itemName, item.totalQtySold.toString())
                        }
                    }
                }
            }
        }

        if (dash != null && dash.lowStockItems.isNotEmpty()) {
            item(key = "overview-low-stock-header") {
                Text(
                    text = stringResource(R.string.reports_low_stock_alerts),
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.SemiBold,
                    modifier = Modifier.padding(top = 4.dp),
                )
            }
            items(dash.lowStockItems) { item ->
                Card(modifier = Modifier.fillMaxWidth()) {
                    Box(modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp)) {
                        KeyValueRow(
                            label = item.name,
                            value = stringResource(R.string.reports_stock_vs_threshold, item.stockQty, item.threshold),
                        )
                    }
                }
            }
        }

        item(key = "overview-spacer") { Spacer(Modifier.height(16.dp)) }
    }
}

@Composable
private fun PriorityTabContent(
    state: ReportsUiState,
    onSelectSection: (PriorityReportSection) -> Unit,
    onSetSelectedDate: (String) -> Unit,
    onStepSelectedDate: (Long) -> Unit,
    onStepMonth: (Long) -> Unit,
    onSetDateRange: (String, String) -> Unit,
    onApplyPresetDays: (Long) -> Unit,
    onApplyCurrentMonthPreset: () -> Unit,
    onSetDayEndBranch: (String) -> Unit,
    onSetCustomerSearch: (String) -> Unit,
    onSetCustomerIncludeZero: (Boolean) -> Unit,
    onToggleLedgerClassification: (String) -> Unit,
    onClearLedgerClassifications: () -> Unit,
    onRefresh: () -> Unit,
    onExport: (ExportReportKind, String, Boolean) -> Unit,
    onDismissDailySalesError: () -> Unit,
    onDismissMonthlySalesError: () -> Unit,
    onDismissBusinessLedgerError: () -> Unit,
    onDismissDayEndError: () -> Unit,
    onDismissCustomerOutstandingError: () -> Unit,
) {
    Column(modifier = Modifier.fillMaxSize()) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .horizontalScroll(rememberScrollState())
                .padding(horizontal = 12.dp, vertical = 4.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            PriorityReportSection.entries.forEach { sec ->
                val labelRes = when (sec) {
                    PriorityReportSection.DAILY_SALES -> R.string.reports_section_daily_sales
                    PriorityReportSection.MONTHLY_SALES -> R.string.reports_section_monthly_sales
                    PriorityReportSection.BUSINESS_LEDGER -> R.string.reports_section_business_ledger
                    PriorityReportSection.DAY_END_CLOSE -> R.string.reports_section_day_end
                    PriorityReportSection.CUSTOMER_OUTSTANDING -> R.string.reports_section_customer_outstanding
                }
                FilterChip(
                    selected = state.selectedPrioritySection == sec,
                    onClick = { onSelectSection(sec) },
                    label = { Text(stringResource(labelRes)) },
                )
            }
        }

        when (state.selectedPrioritySection) {
            PriorityReportSection.DAILY_SALES -> DailySalesSection(
                state = state,
                onStepDate = onStepSelectedDate,
                onSetDate = onSetSelectedDate,
                onRefresh = onRefresh,
                onExportPdf = { onExport(ExportReportKind.DAILY_SALES_PDF, ReportExportFormats.PDF, false) },
                onPrintPdf = { onExport(ExportReportKind.DAILY_SALES_PDF, ReportExportFormats.PDF, true) },
                onDismissError = onDismissDailySalesError,
            )

            PriorityReportSection.MONTHLY_SALES -> MonthlySalesSection(
                state = state,
                onStepMonth = onStepMonth,
                onRefresh = onRefresh,
                onExport = { fmt, print -> onExport(ExportReportKind.MONTHLY_SALES, fmt, print) },
                onDismissError = onDismissMonthlySalesError,
            )

            PriorityReportSection.BUSINESS_LEDGER -> BusinessLedgerSection(
                state = state,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onToggleClassification = onToggleLedgerClassification,
                onClearClassifications = onClearLedgerClassifications,
                onRefresh = onRefresh,
                onExport = { fmt, print -> onExport(ExportReportKind.BUSINESS_LEDGER, fmt, print) },
                onDismissError = onDismissBusinessLedgerError,
            )

            PriorityReportSection.DAY_END_CLOSE -> DayEndClosingSection(
                state = state,
                onSelectBranch = onSetDayEndBranch,
                onStepDate = onStepSelectedDate,
                onSetDate = onSetSelectedDate,
                onRefresh = onRefresh,
                onDismissError = onDismissDayEndError,
            )

            PriorityReportSection.CUSTOMER_OUTSTANDING -> CustomerOutstandingSection(
                state = state,
                onSearchChanged = onSetCustomerSearch,
                onIncludeZeroChanged = onSetCustomerIncludeZero,
                onRefresh = onRefresh,
                onDismissError = onDismissCustomerOutstandingError,
            )
        }
    }
}

@Composable
private fun OperationalTabContent(
    state: ReportsUiState,
    onSelectSection: (OperationalReportSection) -> Unit,
    onSetSelectedDate: (String) -> Unit,
    onStepSelectedDate: (Long) -> Unit,
    onSetDateRange: (String, String) -> Unit,
    onApplyPresetDays: (Long) -> Unit,
    onApplyCurrentMonthPreset: () -> Unit,
    onSetSupplierSearch: (String) -> Unit,
    onSetSupplierIncludeZero: (Boolean) -> Unit,
    onSetDateRangeCategoryFilter: (String) -> Unit,
    onToggleMovementType: (String) -> Unit,
    onSetAdvancesIncludeSettled: (Boolean) -> Unit,
    onRefresh: () -> Unit,
    onExport: (ExportReportKind, String, Boolean) -> Unit,
    onDismissDateRangeSalesError: () -> Unit,
    onDismissDiscountsReturnsError: () -> Unit,
    onDismissSupplierOutstandingError: () -> Unit,
    onDismissStockAdjustmentsError: () -> Unit,
    onDismissProfitAndLossError: () -> Unit,
    onDismissSavingsError: () -> Unit,
    onDismissEmployeeAdvancesError: () -> Unit,
) {
    val visibleSections = OperationalReportSection.entries.filter { sec ->
        when (sec) {
            OperationalReportSection.PROFIT_AND_LOSS -> state.canViewProfitAndLoss
            OperationalReportSection.EMPLOYEE_ADVANCES -> state.canViewEmployeeAdvances
            else -> true
        }
    }
    Column(modifier = Modifier.fillMaxSize()) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .horizontalScroll(rememberScrollState())
                .padding(horizontal = 12.dp, vertical = 4.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            visibleSections.forEach { sec ->
                val labelRes = when (sec) {
                    OperationalReportSection.DATE_RANGE_SALES -> R.string.reports_section_date_range_sales
                    OperationalReportSection.DISCOUNTS_RETURNS -> R.string.reports_section_discounts_returns
                    OperationalReportSection.SUPPLIER_OUTSTANDING -> R.string.reports_section_supplier_balances
                    OperationalReportSection.STOCK_ADJUSTMENTS -> R.string.reports_section_stock_adjustments
                    OperationalReportSection.PROFIT_AND_LOSS -> R.string.reports_section_pnl
                    OperationalReportSection.SAVINGS -> R.string.reports_section_savings
                    OperationalReportSection.EMPLOYEE_ADVANCES -> R.string.reports_section_employee_advances
                }
                FilterChip(
                    selected = state.selectedOperationalSection == sec,
                    onClick = { onSelectSection(sec) },
                    label = { Text(stringResource(labelRes)) },
                )
            }
        }

        when (state.selectedOperationalSection) {
            OperationalReportSection.DATE_RANGE_SALES -> DateRangeSalesSection(
                state = state,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onCategoryChanged = onSetDateRangeCategoryFilter,
                onRefresh = onRefresh,
                onExport = { fmt, print -> onExport(ExportReportKind.DATE_RANGE_SALES, fmt, print) },
                onDismissError = onDismissDateRangeSalesError,
            )

            OperationalReportSection.DISCOUNTS_RETURNS -> DiscountsReturnsSection(
                state = state,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onRefresh = onRefresh,
                onExport = { fmt, print -> onExport(ExportReportKind.DISCOUNTS_RETURNS, fmt, print) },
                onDismissError = onDismissDiscountsReturnsError,
            )

            OperationalReportSection.SUPPLIER_OUTSTANDING -> SupplierOutstandingSection(
                state = state,
                onSearchChanged = onSetSupplierSearch,
                onIncludeZeroChanged = onSetSupplierIncludeZero,
                onRefresh = onRefresh,
                onExport = { fmt, print -> onExport(ExportReportKind.SUPPLIER_OUTSTANDING, fmt, print) },
                onDismissError = onDismissSupplierOutstandingError,
            )

            OperationalReportSection.STOCK_ADJUSTMENTS -> StockAdjustmentsSection(
                state = state,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onToggleMovementType = onToggleMovementType,
                onRefresh = onRefresh,
                onExport = { fmt, print -> onExport(ExportReportKind.STOCK_ADJUSTMENTS, fmt, print) },
                onDismissError = onDismissStockAdjustmentsError,
            )

            OperationalReportSection.PROFIT_AND_LOSS -> if (state.canViewProfitAndLoss) {
                ProfitAndLossSection(
                    state = state,
                    onSetDateRange = onSetDateRange,
                    onApplyPresetDays = onApplyPresetDays,
                    onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                    onRefresh = onRefresh,
                    onExport = { fmt, print -> onExport(ExportReportKind.PROFIT_AND_LOSS, fmt, print) },
                    onDismissError = onDismissProfitAndLossError,
                )
            } else {
                EmptyReportMessage(stringResource(R.string.reports_pnl_permission_note))
            }

            OperationalReportSection.SAVINGS -> SavingsReportSection(
                state = state,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onRefresh = onRefresh,
                onDismissError = onDismissSavingsError,
            )

            OperationalReportSection.EMPLOYEE_ADVANCES -> if (state.canViewEmployeeAdvances) {
                EmployeeAdvancesReportSection(
                    state = state,
                    onStepDate = onStepSelectedDate,
                    onSetDate = onSetSelectedDate,
                    onIncludeSettledChanged = onSetAdvancesIncludeSettled,
                    onRefresh = onRefresh,
                    onDismissError = onDismissEmployeeAdvancesError,
                )
            } else {
                EmptyReportMessage(stringResource(R.string.reports_owner_only_note))
            }
        }
    }
}

@Composable
private fun DailySalesSection(
    state: ReportsUiState,
    onStepDate: (Long) -> Unit,
    onSetDate: (String) -> Unit,
    onRefresh: () -> Unit,
    onExportPdf: () -> Unit,
    onPrintPdf: () -> Unit,
    onDismissError: () -> Unit,
) {
    val report = state.dailySales
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.dailySalesError != null) {
            item {
                ApiErrorBanner(
                    error = state.dailySalesError,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Reports / Daily Sales",
                )
            }
        }
        item {
            DateInputWithStepper(
                dateText = state.selectedDate,
                onDateChanged = onSetDate,
                onStep = onStepDate,
                onApply = onRefresh,
            )
        }
        item {
            ExportActionBar(
                supportsCsv = false,
                supportsXlsx = false,
                supportsPdf = true,
                enabled = state.activeExportKey == null,
                onExport = { _, print -> if (print) onPrintPdf() else onExportPdf() },
            )
        }
        if (state.isDailySalesLoading && report == null) {
            item { LoadingRow() }
        }
        if (report != null) {
            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(stringResource(R.string.reports_sales_summary), style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                        KeyValueRow(stringResource(R.string.reports_revenue), Formatters.currency(report.sales.revenue), emphasize = true)
                        KeyValueRow(stringResource(R.string.reports_cost), Formatters.currency(report.sales.buyingCost))
                        KeyValueRow(stringResource(R.string.reports_profit), Formatters.currency(report.sales.profit))
                        KeyValueRow(stringResource(R.string.reports_gst_collected), Formatters.currency(report.sales.gstCollected))
                        KeyValueRow(stringResource(R.string.reports_invoices_label), report.sales.invoiceCount.toString())
                        KeyValueRow(stringResource(R.string.reports_items_sold), report.sales.itemsSold.toString())
                        HorizontalDivider()
                        KeyValueRow(stringResource(R.string.reports_collected_total), Formatters.currency(report.collectedAmount))
                        KeyValueRow(stringResource(R.string.reports_outstanding_label), Formatters.currency(report.outstandingAmount))
                        KeyValueRow(stringResource(R.string.reports_savings_liability_note_label), Formatters.currency(report.savingsDepositsCollected))
                        AccountingNote(stringResource(R.string.reports_separation_banner))
                    }
                }
            }
            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(stringResource(R.string.reports_inventory_snapshot), style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                        KeyValueRow(stringResource(R.string.reports_stock_volume), report.inventory.totalStockVolume.toString())
                        KeyValueRow(stringResource(R.string.reports_stock_worth_cost), Formatters.currency(report.inventory.stockWorthAtCost))
                        KeyValueRow(stringResource(R.string.reports_stock_worth_retail), Formatters.currency(report.inventory.retailValuation))
                        KeyValueRow(stringResource(R.string.reports_low_stock_items), report.inventory.lowStockCount.toString())
                        KeyValueRow(stringResource(R.string.reports_out_of_stock_items), report.inventory.outOfStockCount.toString())
                    }
                }
            }
            if (report.byCategory.isNotEmpty()) {
                item {
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Text(stringResource(R.string.reports_by_category), style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                            report.byCategory.filter { it.itemsSold > BigDecimal.ZERO || it.revenue > BigDecimal.ZERO }.forEach { cat ->
                                KeyValueRow("${cat.category} (${cat.itemsSold})", Formatters.currency(cat.revenue))
                            }
                        }
                    }
                }
            }
            if (report.itemizedLog.isNotEmpty()) {
                item {
                    Text(
                        stringResource(R.string.reports_itemized_sales_log),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )
                }
                items(report.itemizedLog) { line ->
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                                Text(line.itemName, fontWeight = FontWeight.Medium, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                                Text(Formatters.currency(line.sellingValue), fontWeight = FontWeight.SemiBold)
                            }
                            Text(
                                "${line.invoiceNumber} • ${line.customerName.ifBlank { "-" }} • x${line.qty}${line.paymentMode?.let { " • $it" }.orEmpty()}",
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                }
            }
        }
        item { Spacer(Modifier.height(16.dp)) }
    }
}

@Composable
private fun MonthlySalesSection(
    state: ReportsUiState,
    onStepMonth: (Long) -> Unit,
    onRefresh: () -> Unit,
    onExport: (String, Boolean) -> Unit,
    onDismissError: () -> Unit,
) {
    val report = state.monthlySales
    val activeLocale = LocalConfiguration.current.locales.let { locales ->
        if (locales.isEmpty) Locale.ENGLISH else locales.get(0)
    }
    val monthLabel = "${Month.of(state.selectedMonth).getDisplayName(TextStyle.FULL, activeLocale)} ${state.selectedYear}"
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.monthlySalesError != null) {
            item {
                ApiErrorBanner(
                    error = state.monthlySalesError,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Reports / Monthly Sales",
                )
            }
        }
        item {
            DateStepperRow(
                dateText = monthLabel,
                onPrev = { onStepMonth(-1) },
                onNext = { onStepMonth(1) },
                prevContentDescription = stringResource(R.string.reports_cd_prev_month),
                nextContentDescription = stringResource(R.string.reports_cd_next_month),
            )
        }
        item {
            ExportActionBar(
                supportsCsv = true,
                supportsXlsx = true,
                supportsPdf = true,
                enabled = state.activeExportKey == null,
                onExport = onExport,
            )
        }
        if (state.isMonthlySalesLoading && report == null) {
            item { LoadingRow() }
        }
        if (report != null) {
            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text("${report.periodStart.orEmpty()} → ${report.periodEnd.orEmpty()}", style = MaterialTheme.typography.labelMedium)
                        KeyValueRow(stringResource(R.string.reports_revenue), Formatters.currency(report.sales?.revenue), emphasize = true)
                        KeyValueRow(stringResource(R.string.reports_cost), Formatters.currency(report.sales?.buyingCost))
                        KeyValueRow(stringResource(R.string.reports_profit), Formatters.currency(report.sales?.profit))
                        KeyValueRow(stringResource(R.string.reports_gst_collected), Formatters.currency(report.sales?.gstCollected))
                        KeyValueRow(stringResource(R.string.reports_invoices_label), (report.sales?.invoiceCount ?: 0).toString())
                        KeyValueRow(stringResource(R.string.reports_collected_total), Formatters.currency(report.collectedAmount))
                        KeyValueRow(stringResource(R.string.reports_outstanding_label), Formatters.currency(report.outstandingAmount))
                        KeyValueRow(stringResource(R.string.reports_savings_liability_note_label), Formatters.currency(report.savingsDepositsCollected))
                        AccountingNote(stringResource(R.string.reports_separation_banner))
                    }
                }
            }
            if (!report.byBranch.isNullOrEmpty()) {
                item {
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Text(stringResource(R.string.reports_by_branch), style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                            report.byBranch.forEach { b ->
                                KeyValueRow("${b.branchName.orEmpty()} (${b.sales?.invoiceCount ?: 0})", Formatters.currency(b.sales?.revenue))
                            }
                        }
                    }
                }
            }
            if (!report.byProduct.isNullOrEmpty()) {
                item {
                    Text(
                        stringResource(R.string.reports_product_list_header_format, report.byProduct.size),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )
                }
                items(report.byProduct) { prod ->
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Row(
                            modifier = Modifier.fillMaxWidth().padding(10.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(prod.itemName.orEmpty(), fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                Text(
                                    stringResource(
                                        R.string.reports_product_subtitle_format,
                                        prod.category.orEmpty(),
                                        prod.qtySold ?: 0,
                                    ),
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                            Column(horizontalAlignment = Alignment.End) {
                                Text(Formatters.currency(prod.revenue), fontWeight = FontWeight.SemiBold)
                                if (state.canViewCost) {
                                    Text(
                                        stringResource(R.string.reports_profit_inline_format, Formatters.currency(prod.profit)),
                                        style = MaterialTheme.typography.labelSmall,
                                    )
                                }
                            }
                        }
                    }
                }
            }
        }
        item { Spacer(Modifier.height(16.dp)) }
    }
}

@Composable
private fun BusinessLedgerSection(
    state: ReportsUiState,
    onSetDateRange: (String, String) -> Unit,
    onApplyPresetDays: (Long) -> Unit,
    onApplyCurrentMonthPreset: () -> Unit,
    onToggleClassification: (String) -> Unit,
    onClearClassifications: () -> Unit,
    onRefresh: () -> Unit,
    onExport: (String, Boolean) -> Unit,
    onDismissError: () -> Unit,
) {
    val report = state.businessLedger
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.businessLedgerError != null) {
            item {
                ApiErrorBanner(
                    error = state.businessLedgerError,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Reports / Business Ledger",
                )
            }
        }
        item {
            DateRangeFilterCard(
                fromDate = state.fromDate,
                toDate = state.toDate,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onApply = onRefresh,
            )
        }
        item {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                FilterChip(
                    selected = state.selectedLedgerClassifications.isEmpty(),
                    onClick = onClearClassifications,
                    label = { Text(stringResource(R.string.reports_filter_all)) },
                )
                state.availableLedgerClassifications.forEach { code ->
                    FilterChip(
                        selected = code in state.selectedLedgerClassifications,
                        onClick = { onToggleClassification(code) },
                        label = { Text(formatLedgerClassification(code)) },
                    )
                }
            }
        }
        item {
            ExportActionBar(
                supportsCsv = true,
                supportsXlsx = true,
                supportsPdf = true,
                enabled = state.activeExportKey == null,
                onExport = onExport,
            )
        }
        if (state.isBusinessLedgerLoading && report == null) {
            item { LoadingRow() }
        }
        if (report != null) {
            val recon = report.reconciliation
            if (recon != null) {
                item {
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(stringResource(R.string.reports_reconciliation_title), style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                                StatusPill(
                                    text = stringResource(
                                        if (recon.isBalanced == true) R.string.reports_status_balanced else R.string.reports_status_check,
                                    ),
                                    tone = if (recon.isBalanced == true) StatusTone.SUCCESS else StatusTone.WARNING,
                                    showDot = true,
                                )
                            }
                            KeyValueRow(stringResource(R.string.reports_net_sales_revenue), Formatters.currency(recon.netSalesRevenue), emphasize = true)
                            KeyValueRow(stringResource(R.string.reports_customer_payments_received), Formatters.currency(recon.customerPaymentsTotal))
                            KeyValueRow(stringResource(R.string.reports_savings_liability_note_label), Formatters.currency(recon.savingsDepositsTotal))
                            KeyValueRow(stringResource(R.string.reports_internal_transfers), Formatters.currency(recon.internalTransfersTotal))
                            if (state.canViewExpenses) {
                                KeyValueRow(stringResource(R.string.reports_expenses_label), Formatters.currency(recon.expensesTotal))
                            }
                            if (state.isOwner || state.canViewLiabilities) {
                                KeyValueRow(stringResource(R.string.reports_advances_disbursed), Formatters.currency(recon.employeeAdvancesDisbursed))
                            }
                            AccountingNote(stringResource(R.string.reports_separation_banner))
                        }
                    }
                }
            }
            if (!report.byClassification.isNullOrEmpty()) {
                item {
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            Text(stringResource(R.string.reports_by_classification), style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                            report.byClassification.forEach { summary ->
                                ClassificationSummaryRow(summary)
                            }
                        }
                    }
                }
            }
            val entries = report.propertyEntries.orEmpty()
            if (entries.isNotEmpty()) {
                item {
                    Text(
                        stringResource(R.string.reports_ledger_entries_format, entries.size),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )
                }
                items(entries) { entry ->
                    LedgerEntryCard(entry)
                }
            }
        }
        item { Spacer(Modifier.height(16.dp)) }
    }
}

@Composable
private fun DayEndClosingSection(
    state: ReportsUiState,
    onSelectBranch: (String) -> Unit,
    onStepDate: (Long) -> Unit,
    onSetDate: (String) -> Unit,
    onRefresh: () -> Unit,
    onDismissError: () -> Unit,
) {
    val report = state.dayEndClosing
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.dayEndError != null) {
            item {
                ApiErrorBanner(
                    error = state.dayEndError,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Reports / Day-End Close",
                )
            }
        }
        if (state.branches.isNotEmpty()) {
            item {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    state.branches.forEach { branch ->
                        FilterChip(
                            selected = state.dayEndBranchId == branch.id,
                            onClick = { onSelectBranch(branch.id) },
                            label = { Text("${branch.name} (${branch.code})") },
                        )
                    }
                }
            }
        }
        item {
            DateInputWithStepper(
                dateText = state.selectedDate,
                onDateChanged = onSetDate,
                onStep = onStepDate,
                onApply = onRefresh,
            )
        }
        if (state.isDayEndLoading && report == null) {
            item { LoadingRow() }
        }
        if (report != null) {
            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(
                            "${report.branchName.orEmpty()} • ${report.date.orEmpty()} • ${report.sessionStatus ?: stringResource(R.string.reports_no_session)}",
                            style = MaterialTheme.typography.titleSmall,
                            fontWeight = FontWeight.SemiBold,
                        )
                        KeyValueRow(stringResource(R.string.reports_opening_cash), Formatters.currency(report.openingCash))
                        KeyValueRow(stringResource(R.string.reports_gross_sales_revenue), Formatters.currency(report.grossSalesRevenue))
                        KeyValueRow(stringResource(R.string.reports_returns_refunded), Formatters.currency(report.returnsRefundedAmount))
                        KeyValueRow(stringResource(R.string.reports_credit_given), Formatters.currency(report.creditGiven))
                        KeyValueRow(stringResource(R.string.reports_customer_payments_received), Formatters.currency(report.customerPaymentsReceived))
                        KeyValueRow(stringResource(R.string.reports_expenses_cash), Formatters.currency(report.expensesCash))
                        KeyValueRow(stringResource(R.string.reports_supplier_payments_cash), Formatters.currency(report.supplierPaymentsCash))
                        KeyValueRow(stringResource(R.string.reports_worker_cash_collected), Formatters.currency(report.workerCashCollectedTotal))
                        KeyValueRow(stringResource(R.string.reports_worker_cash_deposited_verified), Formatters.currency(report.workerCashDepositedVerified))
                        KeyValueRow(stringResource(R.string.reports_worker_cash_deposited_pending), Formatters.currency(report.workerCashDepositedPending))
                        KeyValueRow(stringResource(R.string.reports_savings_liability_note_label), Formatters.currency(report.savingsDepositsCollected))
                        HorizontalDivider()
                        KeyValueRow(stringResource(R.string.reports_expected_closing_cash), Formatters.currency(report.expectedClosingCash), emphasize = true)
                        KeyValueRow(
                            stringResource(R.string.reports_counted_closing_cash),
                            report.countedClosingCash?.let { Formatters.currency(it) } ?: stringResource(R.string.reports_value_unavailable),
                        )
                        KeyValueRow(
                            stringResource(R.string.reports_cash_discrepancy),
                            report.cashDiscrepancy?.let { Formatters.currency(it) } ?: stringResource(R.string.reports_value_unavailable),
                        )
                        if (!report.cashDiscrepancyReason.isNullOrBlank()) {
                            Text(report.cashDiscrepancyReason, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error)
                        }
                        KeyValueRow(
                            stringResource(R.string.reports_pending_stock_discrepancies_label),
                            (report.pendingStockDiscrepancyCount ?: 0).toString(),
                        )
                    }
                }
            }
            if (!report.workerCashSummary.isNullOrEmpty()) {
                item {
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            Text(stringResource(R.string.reports_worker_cash_summary), style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                            report.workerCashSummary.forEach { w ->
                                KeyValueRow(
                                    label = w.workerName.orEmpty(),
                                    value = stringResource(
                                        R.string.reports_worker_hand_format,
                                        Formatters.currency(w.currentCashInHand),
                                    ),
                                )
                            }
                        }
                    }
                }
            }
        }
        item { Spacer(Modifier.height(16.dp)) }
    }
}

@Composable
private fun CustomerOutstandingSection(
    state: ReportsUiState,
    onSearchChanged: (String) -> Unit,
    onIncludeZeroChanged: (Boolean) -> Unit,
    onRefresh: () -> Unit,
    onDismissError: () -> Unit,
) {
    val report = state.customerOutstanding
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.customerOutstandingError != null) {
            item {
                ApiErrorBanner(
                    error = state.customerOutstandingError,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Reports / Customer Outstanding",
                )
            }
        }
        item {
            SearchAndZeroToggle(
                searchText = state.customerSearch,
                includeZero = state.customerIncludeZero,
                onSearchChanged = onSearchChanged,
                onIncludeZeroChanged = onIncludeZeroChanged,
                onApply = onRefresh,
            )
        }
        if (state.isCustomerOutstandingLoading && report == null) {
            item { LoadingRow() }
        }
        if (report != null) {
            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        KeyValueRow(stringResource(R.string.reports_total_outstanding), Formatters.currency(report.totalOutstandingBalance), emphasize = true)
                        KeyValueRow(stringResource(R.string.reports_unpaid_bills), Formatters.currency(report.totalUnpaidBillsBalance))
                        KeyValueRow(stringResource(R.string.reports_unallocated_payments), Formatters.currency(report.totalUnallocatedPayments))
                        KeyValueRow(stringResource(R.string.reports_savings_settled), Formatters.currency(report.totalSavingsSettled))
                        KeyValueRow(stringResource(R.string.reports_over_limit_customers), (report.overLimitCustomers ?: 0).toString())
                    }
                }
            }
            items(report.customers.orEmpty()) { row ->
                CustomerOutstandingRowCard(row)
            }
        }
        item { Spacer(Modifier.height(16.dp)) }
    }
}

@Composable
private fun DateRangeSalesSection(
    state: ReportsUiState,
    onSetDateRange: (String, String) -> Unit,
    onApplyPresetDays: (Long) -> Unit,
    onApplyCurrentMonthPreset: () -> Unit,
    onCategoryChanged: (String) -> Unit,
    onRefresh: () -> Unit,
    onExport: (String, Boolean) -> Unit,
    onDismissError: () -> Unit,
) {
    val report = state.dateRangeSales
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.dateRangeSalesError != null) {
            item {
                ApiErrorBanner(
                    error = state.dateRangeSalesError,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Reports / Date-Range Sales",
                )
            }
        }
        item {
            DateRangeFilterCard(
                fromDate = state.fromDate,
                toDate = state.toDate,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onApply = onRefresh,
            )
        }
        item {
            OutlinedTextField(
                value = state.dateRangeCategoryFilter,
                onValueChange = onCategoryChanged,
                label = { Text(stringResource(R.string.reports_category_filter_optional)) },
                singleLine = true,
                modifier = Modifier.fillMaxWidth(),
            )
        }
        item {
            ExportActionBar(
                supportsCsv = true,
                supportsXlsx = true,
                supportsPdf = true,
                enabled = state.activeExportKey == null,
                onExport = onExport,
            )
        }
        if (state.isDateRangeSalesLoading && report == null) {
            item { LoadingRow() }
        }
        if (report != null) {
            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        KeyValueRow(stringResource(R.string.reports_revenue), Formatters.currency(report.sales?.revenue), emphasize = true)
                        KeyValueRow(stringResource(R.string.reports_profit), Formatters.currency(report.sales?.profit))
                        KeyValueRow(stringResource(R.string.reports_gst_collected), Formatters.currency(report.sales?.gstCollected))
                        KeyValueRow(stringResource(R.string.reports_collected_total), Formatters.currency(report.collectedAmount))
                        KeyValueRow(stringResource(R.string.reports_outstanding_label), Formatters.currency(report.outstandingAmount))
                        KeyValueRow(stringResource(R.string.reports_savings_liability_note_label), Formatters.currency(report.savingsDepositsCollected))
                    }
                }
            }
            if (!report.byBranch.isNullOrEmpty()) {
                item {
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Text(stringResource(R.string.reports_by_branch), style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                            report.byBranch.forEach { b ->
                                KeyValueRow(b.branchName.orEmpty(), Formatters.currency(b.sales?.revenue))
                            }
                        }
                    }
                }
            }
            val variants = report.byProductVariant.orEmpty()
            if (variants.isNotEmpty()) {
                item {
                    Text(
                        stringResource(R.string.reports_variant_list_header_format, variants.size),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )
                }
                items(variants) { v ->
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Row(
                            modifier = Modifier.fillMaxWidth().padding(10.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    listOfNotNull(v.itemName, v.variantName).joinToString(" — "),
                                    fontWeight = FontWeight.Medium,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                                Text(
                                    stringResource(
                                        R.string.reports_product_subtitle_format,
                                        v.category.orEmpty(),
                                        v.qtySold ?: 0,
                                    ),
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                            Text(Formatters.currency(v.revenue), fontWeight = FontWeight.SemiBold)
                        }
                    }
                }
            }
        }
        item { Spacer(Modifier.height(16.dp)) }
    }
}

@Composable
private fun DiscountsReturnsSection(
    state: ReportsUiState,
    onSetDateRange: (String, String) -> Unit,
    onApplyPresetDays: (Long) -> Unit,
    onApplyCurrentMonthPreset: () -> Unit,
    onRefresh: () -> Unit,
    onExport: (String, Boolean) -> Unit,
    onDismissError: () -> Unit,
) {
    val report = state.discountsAndReturns
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.discountsReturnsError != null) {
            item {
                ApiErrorBanner(
                    error = state.discountsReturnsError,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Reports / Discounts & Returns",
                )
            }
        }
        item {
            DateRangeFilterCard(
                fromDate = state.fromDate,
                toDate = state.toDate,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onApply = onRefresh,
            )
        }
        item {
            ExportActionBar(
                supportsCsv = true,
                supportsXlsx = true,
                supportsPdf = true,
                enabled = state.activeExportKey == null,
                onExport = onExport,
            )
        }
        if (state.isDiscountsReturnsLoading && report == null) {
            item { LoadingRow() }
        }
        if (report != null) {
            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(stringResource(R.string.reports_discounts_summary), style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                        KeyValueRow(stringResource(R.string.reports_line_discounts), Formatters.currency(report.discounts?.lineDiscountTotal))
                        KeyValueRow(stringResource(R.string.reports_regular_bill_discounts), Formatters.currency(report.discounts?.regularBillDiscountTotal))
                        KeyValueRow(stringResource(R.string.reports_savings_benefit_discounts), Formatters.currency(report.discounts?.savingsBenefitDiscountTotal))
                        KeyValueRow(stringResource(R.string.reports_total_discounts), Formatters.currency(report.discounts?.totalDiscounts), emphasize = true)
                        HorizontalDivider()
                        KeyValueRow(stringResource(R.string.reports_sales_returns_total), Formatters.currency(report.salesReturnsTotal))
                        KeyValueRow(stringResource(R.string.reports_void_reversals), Formatters.currency(report.voidReversalsTotal))
                        KeyValueRow(stringResource(R.string.reports_refunds_total), Formatters.currency(report.refundsTotal))
                        KeyValueRow(stringResource(R.string.reports_purchase_returns_total), Formatters.currency(report.purchaseReturnsTotal))
                    }
                }
            }
            val salesReturns = report.salesReturns.orEmpty()
            if (salesReturns.isNotEmpty()) {
                item {
                    Text(
                        stringResource(R.string.reports_sales_returns_header_format, salesReturns.size),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )
                }
                items(salesReturns) { sr ->
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Column(modifier = Modifier.padding(10.dp)) {
                            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                                Text(sr.returnType.orEmpty(), fontWeight = FontWeight.Medium)
                                Text(Formatters.currency(sr.amount), fontWeight = FontWeight.SemiBold)
                            }
                            Text(
                                "${sr.date.orEmpty()} • ${sr.customerName.orEmpty()} • ${sr.branchName.orEmpty()}",
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                }
            }
        }
        item { Spacer(Modifier.height(16.dp)) }
    }
}

@Composable
private fun SupplierOutstandingSection(
    state: ReportsUiState,
    onSearchChanged: (String) -> Unit,
    onIncludeZeroChanged: (Boolean) -> Unit,
    onRefresh: () -> Unit,
    onExport: (String, Boolean) -> Unit,
    onDismissError: () -> Unit,
) {
    val report = state.supplierOutstanding
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.supplierOutstandingError != null) {
            item {
                ApiErrorBanner(
                    error = state.supplierOutstandingError,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Reports / Supplier Balances",
                )
            }
        }
        item {
            SearchAndZeroToggle(
                searchText = state.supplierSearch,
                includeZero = state.supplierIncludeZero,
                onSearchChanged = onSearchChanged,
                onIncludeZeroChanged = onIncludeZeroChanged,
                onApply = onRefresh,
            )
        }
        item {
            ExportActionBar(
                supportsCsv = true,
                supportsXlsx = true,
                supportsPdf = true,
                enabled = state.activeExportKey == null,
                onExport = onExport,
            )
        }
        if (state.isSupplierOutstandingLoading && report == null) {
            item { LoadingRow() }
        }
        if (report != null) {
            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        KeyValueRow(stringResource(R.string.reports_net_payable), Formatters.currency(report.netPayableBalance), emphasize = true)
                        KeyValueRow(stringResource(R.string.reports_total_payable), Formatters.currency(report.totalOutstandingPayable))
                        KeyValueRow(stringResource(R.string.reports_advance_credit), Formatters.currency(report.totalAdvanceCredit))
                        KeyValueRow(stringResource(R.string.reports_total_purchases), Formatters.currency(report.totalPurchases))
                        KeyValueRow(stringResource(R.string.reports_total_payments), Formatters.currency(report.totalPayments))
                        KeyValueRow(stringResource(R.string.reports_purchase_returns_total), Formatters.currency(report.totalReturns))
                    }
                }
            }
            items(report.suppliers.orEmpty()) { sup ->
                SupplierOutstandingRowCard(sup)
            }
        }
        item { Spacer(Modifier.height(16.dp)) }
    }
}

@Composable
private fun StockAdjustmentsSection(
    state: ReportsUiState,
    onSetDateRange: (String, String) -> Unit,
    onApplyPresetDays: (Long) -> Unit,
    onApplyCurrentMonthPreset: () -> Unit,
    onToggleMovementType: (String) -> Unit,
    onRefresh: () -> Unit,
    onExport: (String, Boolean) -> Unit,
    onDismissError: () -> Unit,
) {
    val report = state.stockAdjustments
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.stockAdjustmentsError != null) {
            item {
                ApiErrorBanner(
                    error = state.stockAdjustmentsError,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Reports / Stock Adjustments",
                )
            }
        }
        item {
            DateRangeFilterCard(
                fromDate = state.fromDate,
                toDate = state.toDate,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onApply = onRefresh,
            )
        }
        item {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                StockAdjustmentMovementTypes.ordered.forEach { moveType ->
                    FilterChip(
                        selected = moveType in state.selectedMovementTypes,
                        onClick = { onToggleMovementType(moveType) },
                        label = { Text(formatMovementType(moveType)) },
                    )
                }
            }
        }
        item {
            ExportActionBar(
                supportsCsv = true,
                supportsXlsx = true,
                supportsPdf = true,
                enabled = state.activeExportKey == null,
                onExport = onExport,
            )
        }
        if (state.isStockAdjustmentsLoading && report == null) {
            item { LoadingRow() }
        }
        if (report != null) {
            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        KeyValueRow(stringResource(R.string.reports_total_movements), (report.totalMovements ?: 0).toString())
                        KeyValueRow(stringResource(R.string.reports_qty_added), "+${report.totalQtyAdded ?: 0}")
                        KeyValueRow(stringResource(R.string.reports_qty_removed), "-${report.totalQtyRemoved ?: 0}")
                        KeyValueRow(
                            stringResource(R.string.reports_net_qty_delta),
                            formatIsolatedSignedDelta(report.netQtyDelta ?: java.math.BigDecimal.ZERO),
                            emphasize = true,
                        )
                        if (state.canViewCost) {
                            KeyValueRow(stringResource(R.string.reports_net_value_delta), Formatters.currency(report.netValueDelta))
                        }
                    }
                }
            }
            val movements = report.propertyEntries.orEmpty()
            if (movements.isNotEmpty()) {
                item {
                    Text(
                        stringResource(R.string.reports_stock_movements_header_format, movements.size),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )
                }
                items(movements) { entry ->
                    StockAdjustmentEntryCard(entry, showCost = state.canViewCost)
                }
            }
        }
        item { Spacer(Modifier.height(16.dp)) }
    }
}

@Composable
private fun ProfitAndLossSection(
    state: ReportsUiState,
    onSetDateRange: (String, String) -> Unit,
    onApplyPresetDays: (Long) -> Unit,
    onApplyCurrentMonthPreset: () -> Unit,
    onRefresh: () -> Unit,
    onExport: (String, Boolean) -> Unit,
    onDismissError: () -> Unit,
) {
    val report = state.profitAndLoss
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.profitAndLossError != null) {
            item {
                ApiErrorBanner(
                    error = state.profitAndLossError,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Reports / Profit & Loss",
                )
            }
        }
        item {
            DateRangeFilterCard(
                fromDate = state.fromDate,
                toDate = state.toDate,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onApply = onRefresh,
            )
        }
        item {
            ExportActionBar(
                supportsCsv = true,
                supportsXlsx = true,
                supportsPdf = true,
                enabled = state.activeExportKey == null,
                onExport = onExport,
            )
        }
        if (state.isProfitAndLossLoading && report == null) {
            item { LoadingRow() }
        }
        if (report != null) {
            val metrics = report.summary
            if (metrics != null) {
                item {
                    PnlMetricsCard(title = stringResource(R.string.reports_section_pnl), metrics = metrics)
                }
            }
            if (!report.expensesByCategory.isNullOrEmpty()) {
                item {
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Text(stringResource(R.string.reports_expenses_by_category), style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                            report.expensesByCategory.forEach { exp ->
                                KeyValueRow(exp.category.orEmpty(), Formatters.currency(exp.amount))
                            }
                        }
                    }
                }
            }
            val excluded = report.excludedNonPnlItems
            if (excluded != null) {
                item {
                    Card(
                        modifier = Modifier.fillMaxWidth(),
                        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer),
                    ) {
                        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Text(
                                stringResource(R.string.reports_excluded_non_pnl_title),
                                style = MaterialTheme.typography.titleSmall,
                                fontWeight = FontWeight.SemiBold,
                            )
                            KeyValueRow(stringResource(R.string.reports_savings_liability_note_label), Formatters.currency(excluded.savingsDeposits))
                            KeyValueRow(stringResource(R.string.reports_advances_disbursed), Formatters.currency(excluded.employeeAdvancesDisbursed))
                            KeyValueRow(stringResource(R.string.reports_advances_repaid), Formatters.currency(excluded.employeeAdvancesRepaid))
                            KeyValueRow(stringResource(R.string.reports_internal_transfers), Formatters.currency(excluded.internalTransfers))
                            KeyValueRow(stringResource(R.string.reports_customer_payments_received), Formatters.currency(excluded.customerPaymentsReceived))
                            AccountingNote(stringResource(R.string.reports_separation_banner))
                        }
                    }
                }
            }
        }
        item { Spacer(Modifier.height(16.dp)) }
    }
}

@Composable
private fun SavingsReportSection(
    state: ReportsUiState,
    onSetDateRange: (String, String) -> Unit,
    onApplyPresetDays: (Long) -> Unit,
    onApplyCurrentMonthPreset: () -> Unit,
    onRefresh: () -> Unit,
    onDismissError: () -> Unit,
) {
    val report = state.savingsReport
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.savingsError != null) {
            item {
                ApiErrorBanner(
                    error = state.savingsError,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Reports / Savings",
                )
            }
        }
        item {
            DateRangeFilterCard(
                fromDate = state.fromDate,
                toDate = state.toDate,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onApply = onRefresh,
            )
        }
        if (state.isSavingsLoading && report == null) {
            item { LoadingRow() }
        }
        if (report != null) {
            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        KeyValueRow(stringResource(R.string.reports_total_savings_liability), Formatters.currency(report.totalSavingsLiability), emphasize = true)
                        KeyValueRow(stringResource(R.string.reports_active_accounts), (report.activeAccountCount ?: 0).toString())
                        KeyValueRow(stringResource(R.string.reports_deposits_cash), Formatters.currency(report.totalDepositsCash))
                        KeyValueRow(stringResource(R.string.reports_deposits_non_cash), Formatters.currency(report.totalDepositsNonCash))
                        KeyValueRow(stringResource(R.string.reports_redemptions), Formatters.currency(report.totalRedemptions))
                        KeyValueRow(stringResource(R.string.reports_withdrawals), Formatters.currency(report.totalWithdrawals))
                        KeyValueRow(stringResource(R.string.reports_udhaar_settlements), Formatters.currency(report.totalUdhaarSettlements))
                        KeyValueRow(stringResource(R.string.reports_bonuses), Formatters.currency(report.totalBonuses))
                        KeyValueRow(stringResource(R.string.reports_gifts_value), Formatters.currency(report.totalGiftValue))
                        AccountingNote(stringResource(R.string.reports_savings_not_revenue_note))
                    }
                }
            }
        }
        item { Spacer(Modifier.height(16.dp)) }
    }
}

@Composable
private fun EmployeeAdvancesReportSection(
    state: ReportsUiState,
    onStepDate: (Long) -> Unit,
    onSetDate: (String) -> Unit,
    onIncludeSettledChanged: (Boolean) -> Unit,
    onRefresh: () -> Unit,
    onDismissError: () -> Unit,
) {
    val report = state.employeeAdvancesReport
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.employeeAdvancesError != null) {
            item {
                ApiErrorBanner(
                    error = state.employeeAdvancesError,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Reports / Employee Advances",
                )
            }
        }
        item {
            DateInputWithStepper(
                dateText = state.selectedDate,
                onDateChanged = onSetDate,
                onStep = onStepDate,
                onApply = onRefresh,
            )
        }
        item {
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.fillMaxWidth()) {
                Text(stringResource(R.string.reports_include_settled), modifier = Modifier.weight(1f))
                Switch(checked = state.advancesIncludeSettled, onCheckedChange = onIncludeSettledChanged)
            }
        }
        if (state.isEmployeeAdvancesLoading && report == null) {
            item { LoadingRow() }
        }
        if (report != null) {
            item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        KeyValueRow(stringResource(R.string.reports_advances_outstanding), Formatters.currency(report.totalOutstanding), emphasize = true)
                        KeyValueRow(stringResource(R.string.reports_advances_disbursed), Formatters.currency(report.totalDisbursed))
                        KeyValueRow(stringResource(R.string.reports_advances_repaid), Formatters.currency(report.totalCashRepaid))
                        KeyValueRow(stringResource(R.string.reports_salary_deducted), Formatters.currency(report.totalSalaryDeducted))
                        AccountingNote(stringResource(R.string.reports_advances_not_expense_note))
                    }
                }
            }
            items(report.employees.orEmpty()) { emp ->
                EmployeeAdvanceRowCard(emp)
            }
        }
        item { Spacer(Modifier.height(16.dp)) }
    }
}

@Composable
private fun ExportsTabContent(
    state: ReportsUiState,
    onSetSelectedDate: (String) -> Unit,
    onStepMonth: (Long) -> Unit,
    onSetDateRange: (String, String) -> Unit,
    onApplyPresetDays: (Long) -> Unit,
    onApplyCurrentMonthPreset: () -> Unit,
    onSetInventoryCategoryFilter: (String) -> Unit,
    onExport: (ExportReportKind, String, Boolean) -> Unit,
) {
    val activeLocale = LocalConfiguration.current.locales.let { locales ->
        if (locales.isEmpty) Locale.ENGLISH else locales.get(0)
    }
    val monthLabel = "${Month.of(state.selectedMonth).getDisplayName(TextStyle.FULL, activeLocale)} ${state.selectedYear}"
    val activeShopLabel = state.branches.firstOrNull { it.id == state.activeBranchId }?.name
    val effectiveScopeLabel = if (state.branchScoped && !activeShopLabel.isNullOrBlank()) {
        stringResource(R.string.reports_export_scope_current_format, activeShopLabel)
    } else {
        stringResource(R.string.reports_export_scope_all_shops)
    }
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (!state.lastExportFileName.isNullOrBlank()) {
            item {
                Card(
                    modifier = Modifier.fillMaxWidth(),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.primaryContainer),
                ) {
                    Text(
                        text = stringResource(R.string.reports_last_exported_format, state.lastExportFileName),
                        style = MaterialTheme.typography.bodySmall,
                        modifier = Modifier.padding(10.dp),
                    )
                }
            }
        }
        item {
            DateRangeFilterCard(
                fromDate = state.fromDate,
                toDate = state.toDate,
                onSetDateRange = onSetDateRange,
                onApplyPresetDays = onApplyPresetDays,
                onApplyCurrentMonthPreset = onApplyCurrentMonthPreset,
                onApply = {},
                showApplyButton = false,
            )
        }
        item {
            Card(modifier = Modifier.fillMaxWidth()) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text(stringResource(R.string.reports_export_daily_title), style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                    Text(effectiveScopeLabel, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    OutlinedTextField(
                        value = state.selectedDate,
                        onValueChange = onSetSelectedDate,
                        label = { Text(stringResource(R.string.reports_date_label)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    ExportActionBar(
                        supportsCsv = false,
                        supportsXlsx = false,
                        supportsPdf = true,
                        enabled = state.activeExportKey == null,
                        onExport = { fmt, print -> onExport(ExportReportKind.DAILY_SALES_PDF, fmt, print) },
                    )
                }
            }
        }
        item {
            ExportCard(
                title = stringResource(R.string.reports_section_monthly_sales),
                subtitle = "$monthLabel • $effectiveScopeLabel",
                supportsCsv = true,
                supportsXlsx = true,
                supportsPdf = true,
                enabled = state.activeExportKey == null,
                onExport = { fmt, print -> onExport(ExportReportKind.MONTHLY_SALES, fmt, print) },
                headerAction = {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        IconButton(onClick = { onStepMonth(-1) }) {
                            Icon(Icons.AutoMirrored.Filled.KeyboardArrowLeft, contentDescription = stringResource(R.string.reports_cd_prev_month))
                        }
                        IconButton(onClick = { onStepMonth(1) }) {
                            Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, contentDescription = stringResource(R.string.reports_cd_next_month))
                        }
                    }
                },
            )
        }
        item {
            ExportCard(
                title = stringResource(R.string.reports_section_business_ledger),
                subtitle = "${state.fromDate} → ${state.toDate} • $effectiveScopeLabel",
                supportsCsv = true,
                supportsXlsx = true,
                supportsPdf = true,
                enabled = state.activeExportKey == null,
                onExport = { fmt, print -> onExport(ExportReportKind.BUSINESS_LEDGER, fmt, print) },
            )
        }
        item {
            ExportCard(
                title = stringResource(R.string.reports_section_date_range_sales),
                subtitle = "${state.fromDate} → ${state.toDate} • $effectiveScopeLabel",
                supportsCsv = true,
                supportsXlsx = true,
                supportsPdf = true,
                enabled = state.activeExportKey == null,
                onExport = { fmt, print -> onExport(ExportReportKind.DATE_RANGE_SALES, fmt, print) },
            )
        }
        item {
            ExportCard(
                title = stringResource(R.string.reports_section_discounts_returns),
                subtitle = "${state.fromDate} → ${state.toDate} • $effectiveScopeLabel",
                supportsCsv = true,
                supportsXlsx = true,
                supportsPdf = true,
                enabled = state.activeExportKey == null,
                onExport = { fmt, print -> onExport(ExportReportKind.DISCOUNTS_RETURNS, fmt, print) },
            )
        }
        item {
            ExportCard(
                title = stringResource(R.string.reports_section_supplier_balances),
                subtitle = "${stringResource(R.string.reports_export_supplier_subtitle)} • $effectiveScopeLabel",
                supportsCsv = true,
                supportsXlsx = true,
                supportsPdf = true,
                enabled = state.activeExportKey == null,
                onExport = { fmt, print -> onExport(ExportReportKind.SUPPLIER_OUTSTANDING, fmt, print) },
            )
        }
        item {
            ExportCard(
                title = stringResource(R.string.reports_section_stock_adjustments),
                subtitle = "${state.fromDate} → ${state.toDate} • $effectiveScopeLabel",
                supportsCsv = true,
                supportsXlsx = true,
                supportsPdf = true,
                enabled = state.activeExportKey == null,
                onExport = { fmt, print -> onExport(ExportReportKind.STOCK_ADJUSTMENTS, fmt, print) },
            )
        }
        if (state.canViewProfitAndLoss) {
            item {
                ExportCard(
                    title = stringResource(R.string.reports_section_pnl),
                    subtitle = "${state.fromDate} → ${state.toDate} • $effectiveScopeLabel",
                    supportsCsv = true,
                    supportsXlsx = true,
                    supportsPdf = true,
                    enabled = state.activeExportKey == null,
                    onExport = { fmt, print -> onExport(ExportReportKind.PROFIT_AND_LOSS, fmt, print) },
                )
            }
        }
        item {
            Card(modifier = Modifier.fillMaxWidth()) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text(stringResource(R.string.reports_export_inventory_title), style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                    Text(effectiveScopeLabel, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    OutlinedTextField(
                        value = state.inventoryCategoryFilter,
                        onValueChange = onSetInventoryCategoryFilter,
                        label = { Text(stringResource(R.string.reports_inventory_categories_optional)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    ExportActionBar(
                        supportsCsv = true,
                        supportsXlsx = false,
                        supportsPdf = true,
                        supportsPrintPdf = false,
                        enabled = state.activeExportKey == null,
                        onExport = { fmt, print -> onExport(ExportReportKind.INVENTORY, fmt, print) },
                    )
                }
            }
        }
        item {
            ExportCard(
                title = stringResource(R.string.reports_export_gstr1_title),
                subtitle = "${state.fromDate} → ${state.toDate} • ${stringResource(R.string.reports_export_scope_gstr1_all_shops)}",
                supportsCsv = true,
                supportsXlsx = false,
                supportsPdf = false,
                enabled = state.activeExportKey == null,
                onExport = { fmt, print -> onExport(ExportReportKind.GSTR1, fmt, print) },
            )
        }
        item { Spacer(Modifier.height(16.dp)) }
    }
}

// --- Shared Building Blocks ---

@Composable
private fun MetricCard(
    label: String,
    value: String,
    subtext: String,
    modifier: Modifier = Modifier,
) {
    Surface(
        shape = MuhaasibShapeTokens.HeroCard,
        color = MaterialTheme.colorScheme.surfaceContainerLow,
        modifier = modifier,
    ) {
        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(label, style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(value, style = MaterialTheme.typography.titleLarge.withTabularNumerals(), fontWeight = FontWeight.Bold, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(subtext, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}

@Composable
private fun SevenDayRevenueCard(
    points: List<DashboardDailyRevenuePointDto>,
    today: LocalDate,
) {
    val activeLocale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)
    val maxVal = points.maxOfOrNull { it.revenue }?.takeIf { it > BigDecimal.ZERO } ?: BigDecimal.ONE
    Surface(
        shape = MuhaasibShapeTokens.HeroCard,
        color = MaterialTheme.colorScheme.surfaceContainerLow,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(
                stringResource(R.string.reports_seven_day_trend),
                style = MaterialTheme.typography.titleMedium,
                fontWeight = FontWeight.SemiBold,
            )
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .height(112.dp),
                horizontalArrangement = Arrangement.SpaceEvenly,
                verticalAlignment = Alignment.Bottom,
            ) {
                points.forEach { pt ->
                    val fraction = pt.revenue.divide(maxVal, 4, RoundingMode.HALF_UP).toFloat().coerceIn(0f, 1f)
                    val dateLabel = formatReportDateLabel(
                        dateText = pt.date,
                        locale = activeLocale,
                        today = today,
                        todayLabel = todayLabel,
                        yesterdayLabel = yesterdayLabel,
                    )
                    Column(
                        horizontalAlignment = Alignment.CenterHorizontally,
                        verticalArrangement = Arrangement.Bottom,
                        modifier = Modifier.weight(1f),
                    ) {
                        Box(
                            modifier = Modifier
                                .width(22.dp)
                                .height((76f * fraction).coerceAtLeast(4f).dp)
                                .clip(RoundedCornerShape(topStart = 8.dp, topEnd = 8.dp, bottomStart = 2.dp, bottomEnd = 2.dp))
                                .background(
                                    if (pt.revenue > BigDecimal.ZERO) MaterialTheme.colorScheme.primary
                                    else MaterialTheme.colorScheme.surfaceContainerHighest,
                                ),
                        )
                        Spacer(Modifier.height(6.dp))
                        Text(
                            text = dateLabel,
                            style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun KeyValueRow(label: String, value: String, emphasize: Boolean = false) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(
            text = label,
            style = MaterialTheme.typography.bodyMedium,
            fontWeight = if (emphasize) FontWeight.SemiBold else FontWeight.Normal,
            modifier = Modifier.weight(1f),
            maxLines = 2,
            overflow = TextOverflow.Ellipsis,
        )
        Spacer(Modifier.width(8.dp))
        Text(
            text = value,
            style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
            fontWeight = if (emphasize) FontWeight.Bold else FontWeight.Medium,
        )
    }
}

@Composable
private fun AccountingNote(text: String) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .padding(top = 6.dp),
        verticalAlignment = Alignment.Top,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Icon(
            Icons.Default.Info,
            contentDescription = null,
            modifier = Modifier.size(16.dp),
            tint = MaterialTheme.colorScheme.primary,
        )
        Text(
            text = text,
            style = MaterialTheme.typography.labelSmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
    }
}

@Composable
private fun DateStepperRow(
    dateText: String,
    onPrev: () -> Unit,
    onNext: () -> Unit,
    prevContentDescription: String,
    nextContentDescription: String,
    today: LocalDate = LocalDate.now(REPORTS_BUSINESS_ZONE),
) {
    val activeLocale = rememberActiveLocale()
    val displayDate = formatReportDateLabel(
        dateText = dateText,
        locale = activeLocale,
        today = today,
        todayLabel = stringResource(R.string.date_today),
        yesterdayLabel = stringResource(R.string.date_yesterday),
    )
    Card(modifier = Modifier.fillMaxWidth()) {
        Row(
            modifier = Modifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 2.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            IconButton(onClick = onPrev) {
                Icon(Icons.AutoMirrored.Filled.KeyboardArrowLeft, contentDescription = prevContentDescription)
            }
            Text(displayDate, style = MaterialTheme.typography.titleSmall.withTabularNumerals(), fontWeight = FontWeight.SemiBold)
            IconButton(onClick = onNext) {
                Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, contentDescription = nextContentDescription)
            }
        }
    }
}

@Composable
private fun DateInputWithStepper(
    dateText: String,
    onDateChanged: (String) -> Unit,
    onStep: (Long) -> Unit,
    onApply: () -> Unit,
) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(4.dp),
    ) {
        IconButton(onClick = { onStep(-1) }) {
            Icon(Icons.AutoMirrored.Filled.KeyboardArrowLeft, contentDescription = stringResource(R.string.reports_cd_prev_date))
        }
        OutlinedTextField(
            value = dateText,
            onValueChange = onDateChanged,
            label = { Text(stringResource(R.string.reports_date_label)) },
            singleLine = true,
            modifier = Modifier.weight(1f),
        )
        IconButton(onClick = { onStep(1) }) {
            Icon(Icons.AutoMirrored.Filled.KeyboardArrowRight, contentDescription = stringResource(R.string.reports_cd_next_date))
        }
        TextButton(onClick = onApply) {
            Text(stringResource(R.string.action_apply))
        }
    }
}

@Composable
private fun DateRangeFilterCard(
    fromDate: String,
    toDate: String,
    onSetDateRange: (String, String) -> Unit,
    onApplyPresetDays: (Long) -> Unit,
    onApplyCurrentMonthPreset: () -> Unit,
    onApply: () -> Unit,
    showApplyButton: Boolean = true,
) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                OutlinedTextField(
                    value = fromDate,
                    onValueChange = { onSetDateRange(it, toDate) },
                    label = { Text(stringResource(R.string.reports_from_date_label)) },
                    singleLine = true,
                    modifier = Modifier.weight(1f),
                )
                OutlinedTextField(
                    value = toDate,
                    onValueChange = { onSetDateRange(fromDate, it) },
                    label = { Text(stringResource(R.string.reports_to_date_label)) },
                    singleLine = true,
                    modifier = Modifier.weight(1f),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                FilterChip(
                    selected = false,
                    onClick = { onApplyPresetDays(6) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(stringResource(R.string.reports_preset_7d)) },
                )
                FilterChip(
                    selected = false,
                    onClick = { onApplyPresetDays(29) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(stringResource(R.string.reports_preset_30d)) },
                )
                FilterChip(
                    selected = false,
                    onClick = onApplyCurrentMonthPreset,
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(stringResource(R.string.reports_preset_month)) },
                )
                if (showApplyButton) {
                    Button(onClick = onApply) { Text(stringResource(R.string.action_apply)) }
                }
            }
        }
    }
}

@Composable
private fun SearchAndZeroToggle(
    searchText: String,
    includeZero: Boolean,
    onSearchChanged: (String) -> Unit,
    onIncludeZeroChanged: (Boolean) -> Unit,
    onApply: () -> Unit,
) {
    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            OutlinedTextField(
                value = searchText,
                onValueChange = onSearchChanged,
                label = { Text(stringResource(R.string.action_search)) },
                singleLine = true,
                modifier = Modifier.weight(1f),
            )
            Button(onClick = onApply) { Text(stringResource(R.string.action_apply)) }
        }
        Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.fillMaxWidth()) {
            Text(stringResource(R.string.reports_include_zero_balance), modifier = Modifier.weight(1f))
            Switch(checked = includeZero, onCheckedChange = onIncludeZeroChanged)
        }
    }
}

@Composable
private fun ExportCard(
    title: String,
    subtitle: String,
    supportsCsv: Boolean,
    supportsXlsx: Boolean,
    supportsPdf: Boolean,
    enabled: Boolean,
    onExport: (String, Boolean) -> Unit,
    headerAction: (@Composable () -> Unit)? = null,
) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text(title, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
                    Text(subtitle, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                if (headerAction != null) headerAction()
            }
            ExportActionBar(
                supportsCsv = supportsCsv,
                supportsXlsx = supportsXlsx,
                supportsPdf = supportsPdf,
                enabled = enabled,
                onExport = onExport,
            )
        }
    }
}

@Composable
private fun ExportActionBar(
    supportsCsv: Boolean,
    supportsXlsx: Boolean,
    supportsPdf: Boolean,
    enabled: Boolean,
    onExport: (String, Boolean) -> Unit,
    supportsPrintPdf: Boolean = supportsPdf,
) {
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .horizontalScroll(rememberScrollState()),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        if (supportsCsv) {
            OutlinedButton(enabled = enabled, onClick = { onExport(ReportExportFormats.CSV, false) }) {
                Icon(Icons.Default.Download, contentDescription = null, modifier = Modifier.size(16.dp))
                Spacer(Modifier.width(4.dp))
                Text(stringResource(R.string.reports_format_csv))
            }
        }
        if (supportsXlsx) {
            OutlinedButton(enabled = enabled, onClick = { onExport(ReportExportFormats.XLSX, false) }) {
                Icon(Icons.Default.Download, contentDescription = null, modifier = Modifier.size(16.dp))
                Spacer(Modifier.width(4.dp))
                Text(stringResource(R.string.reports_format_xlsx))
            }
        }
        if (supportsPdf) {
            Button(enabled = enabled, onClick = { onExport(ReportExportFormats.PDF, false) }) {
                Icon(Icons.Default.Share, contentDescription = null, modifier = Modifier.size(16.dp))
                Spacer(Modifier.width(4.dp))
                Text(stringResource(R.string.reports_format_pdf))
            }
        }
        if (supportsPrintPdf) {
            OutlinedButton(enabled = enabled, onClick = { onExport(ReportExportFormats.PDF, true) }) {
                Icon(Icons.Default.Print, contentDescription = null, modifier = Modifier.size(16.dp))
                Spacer(Modifier.width(4.dp))
                Text(stringResource(R.string.action_print))
            }
        }
    }
}

@Composable
private fun ClassificationSummaryRow(summary: BusinessLedgerClassificationSummaryDto) {
    Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
        Column(modifier = Modifier.weight(1f)) {
            Text(summary.label ?: summary.classification.orEmpty(), fontWeight = FontWeight.Medium)
            Text(
                stringResource(R.string.reports_entries_count_format, summary.entryCount ?: 0),
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
        Text(Formatters.currency(summary.netAmount), fontWeight = FontWeight.SemiBold)
    }
}

@Composable
private fun LedgerEntryCard(entry: BusinessLedgerEntryDto) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Text(entry.description ?: entry.entryType.orEmpty(), fontWeight = FontWeight.Medium, modifier = Modifier.weight(1f), maxLines = 2, overflow = TextOverflow.Ellipsis)
                val debit = entry.debit ?: BigDecimal.ZERO
                val credit = entry.credit ?: BigDecimal.ZERO
                val displayAmount = if (credit > BigDecimal.ZERO) "+${Formatters.currency(credit)}" else "-${Formatters.currency(debit)}"
                Text(displayAmount, fontWeight = FontWeight.SemiBold)
            }
            Text(
                "${entry.entryDate.orEmpty()} • ${entry.classificationLabel ?: entry.classification.orEmpty()}${entry.branchName?.let { " • $it" }.orEmpty()}",
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

@Composable
private fun CustomerOutstandingRowCard(row: CustomerOutstandingRowDto) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.weight(1f)) {
                    Text(row.customerName.orEmpty(), fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    if (row.isOverLimit == true) {
                        Spacer(Modifier.width(4.dp))
                        Icon(Icons.Default.Warning, contentDescription = null, tint = MaterialTheme.colorScheme.error, modifier = Modifier.size(16.dp))
                    }
                }
                Text(Formatters.currency(row.outstandingBalance), fontWeight = FontWeight.Bold)
            }
            Text(
                stringResource(
                    R.string.reports_customer_row_detail_format,
                    row.phone.orEmpty(),
                    Formatters.currency(row.unpaidBillsBalance),
                    Formatters.currency(row.unallocatedPayments),
                ),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

@Composable
private fun SupplierOutstandingRowCard(row: SupplierOutstandingRowDto) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Text(row.supplierName.orEmpty(), fontWeight = FontWeight.Medium, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(Formatters.currency(row.outstandingPayable), fontWeight = FontWeight.Bold)
            }
            Text(
                stringResource(
                    R.string.reports_supplier_row_detail_format,
                    Formatters.currency(row.totalPurchases),
                    Formatters.currency(row.totalPayments),
                    Formatters.currency(row.advanceCredit),
                ),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

@Composable
private fun StockAdjustmentEntryCard(entry: StockAdjustmentEntryDto, showCost: Boolean) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Text(entry.productName.orEmpty(), fontWeight = FontWeight.Medium, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(formatIsolatedSignedDelta(entry.qtyDelta ?: java.math.BigDecimal.ZERO), fontWeight = FontWeight.Bold)
            }
            val movementLabel = formatMovementType(entry.movementType.orEmpty())
            val costPart = if (showCost) " • ${Formatters.currency(entry.valueDelta)}" else ""
            Text(
                "${entry.date.orEmpty()} • $movementLabel • ${entry.branchName.orEmpty()}$costPart",
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            if (!entry.reason.isNullOrBlank()) {
                Text(entry.reason, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}

@Composable
private fun PnlMetricsCard(title: String, metrics: ProfitAndLossMetricsDto) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(title, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.SemiBold)
            KeyValueRow(stringResource(R.string.reports_gross_sales_before_discounts), Formatters.currency(metrics.grossSalesBeforeDiscounts))
            KeyValueRow(stringResource(R.string.reports_total_discounts), Formatters.currency(metrics.totalDiscounts))
            KeyValueRow(stringResource(R.string.reports_sales_returns_total), Formatters.currency(metrics.salesReturns))
            KeyValueRow(stringResource(R.string.reports_net_sales_revenue), Formatters.currency(metrics.netSalesRevenue), emphasize = true)
            HorizontalDivider()
            KeyValueRow(stringResource(R.string.reports_net_cogs), Formatters.currency(metrics.netCogs))
            KeyValueRow(stringResource(R.string.reports_purchase_returns_variance), Formatters.currency(metrics.purchaseReturnVariance))
            KeyValueRow(stringResource(R.string.reports_gross_profit), Formatters.currency(metrics.grossProfit), emphasize = true)
            KeyValueRow(stringResource(R.string.reports_operating_expenses), Formatters.currency(metrics.operatingExpenses))
            HorizontalDivider()
            KeyValueRow(stringResource(R.string.reports_net_profit), Formatters.currency(metrics.netProfit), emphasize = true)
        }
    }
}

@Composable
private fun EmployeeAdvanceRowCard(row: EmployeeAdvanceBalanceRowDto) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Text(row.employeeName.orEmpty(), fontWeight = FontWeight.Medium, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(Formatters.currency(row.totalOutstanding), fontWeight = FontWeight.Bold)
            }
            Text(
                stringResource(
                    R.string.reports_employee_advance_row_detail_format,
                    Formatters.currency(row.totalDisbursed),
                    Formatters.currency(row.totalCashRepaid),
                    Formatters.currency(row.totalSalaryDeducted),
                ),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

@Composable
private fun LoadingRow() {
    Box(
        modifier = Modifier
            .fillMaxWidth()
            .padding(24.dp),
        contentAlignment = Alignment.Center,
    ) {
        MuhaasibLoadingIndicator()
    }
}

@Composable
private fun EmptyReportMessage(text: String) {
    EmptyState(
        illustrationRes = R.drawable.ic_empty_search,
        title = text,
        message = "",
    )
}

@Composable
private fun formatLedgerClassification(code: String): String = when (code) {
    BusinessLedgerClassifications.SALES_REVENUE -> stringResource(R.string.reports_class_sales)
    BusinessLedgerClassifications.SALES_REVERSAL -> stringResource(R.string.reports_class_sales_reversal)
    BusinessLedgerClassifications.CUSTOMER_PAYMENT -> stringResource(R.string.reports_class_customer_payment)
    BusinessLedgerClassifications.SAVINGS_DEPOSIT -> stringResource(R.string.reports_class_savings_deposit)
    BusinessLedgerClassifications.SAVINGS_MOVEMENT -> stringResource(R.string.reports_class_savings_movement)
    BusinessLedgerClassifications.LOAN_ADVANCE -> stringResource(R.string.reports_class_loan_advance)
    BusinessLedgerClassifications.INTERNAL_TRANSFER -> stringResource(R.string.reports_class_internal_transfer)
    BusinessLedgerClassifications.EXPENSE -> stringResource(R.string.reports_class_expense)
    BusinessLedgerClassifications.PURCHASE -> stringResource(R.string.reports_class_purchase)
    BusinessLedgerClassifications.SUPPLIER_PAYMENT -> stringResource(R.string.reports_class_supplier_payment)
    BusinessLedgerClassifications.SUPPLIER_RETURN -> stringResource(R.string.reports_class_supplier_return)
    BusinessLedgerClassifications.WORKER_CASH -> stringResource(R.string.reports_class_worker_cash)
    BusinessLedgerClassifications.OPENING_BALANCE -> stringResource(R.string.reports_class_opening_balance)
    BusinessLedgerClassifications.ACCOUNT_ADJUSTMENT -> stringResource(R.string.reports_class_account_adjustment)
    else -> code
}

@Composable
private fun formatMovementType(code: String): String = when (code) {
    StockAdjustmentMovementTypes.ADJUSTMENT -> stringResource(R.string.reports_movement_adjustment)
    StockAdjustmentMovementTypes.STOCK_COUNT_ADJUSTMENT -> stringResource(R.string.reports_movement_stock_count)
    StockAdjustmentMovementTypes.DAMAGED_ADJUSTMENT -> stringResource(R.string.reports_movement_damaged)
    else -> code
}
