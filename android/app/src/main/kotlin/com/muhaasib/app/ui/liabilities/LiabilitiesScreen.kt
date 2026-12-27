package com.muhaasib.app.ui.liabilities

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.AccountBalance
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Payments
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.ExpensePaymentModes
import com.muhaasib.app.data.repository.LiabilityAdminDto
import com.muhaasib.app.data.repository.LiabilityStatuses
import com.muhaasib.app.data.repository.LiabilityTypes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.KpiCard
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLinearLoadingIndicator
import com.muhaasib.app.ui.components.OwnerOnlyAccessCard
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.parsePositivePaymentAmount
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal
import java.math.RoundingMode
import java.time.LocalDate
import java.time.ZoneId

@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
@Composable
fun LiabilitiesScreen(
    state: LiabilitiesUiState,
    onRefresh: () -> Unit,
    onLoadPage: (Int) -> Unit,
    onOpenDetail: (String) -> Unit,
    onCloseDetail: () -> Unit,
    onCreateLiability: (String, String, String?, BigDecimal, String?, String?, () -> Unit) -> Unit,
    onUpdateLiability: (String, String, String?, String?, String?, String?, () -> Unit) -> Unit,
    onRecordRepayment: (String, String, BigDecimal, String, String, String?, String?, String?, () -> Unit) -> Unit,
    onRetryPendingRepayment: () -> Unit = {},
    onDismissPendingRepayment: () -> Unit = {},
    onDismissListError: () -> Unit,
    onDismissActionError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    if (!state.isOwner) {
        OwnerOnlyAccessCard(
            title = stringResource(R.string.wave_d_owner_only_title),
            message = stringResource(R.string.wave_d_owner_only_message),
            modifier = modifier,
        )
        return
    }

    val activeLocale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)
    var showCreateSheet by remember { mutableStateOf(false) }
    var editTarget by remember { mutableStateOf<LiabilityAdminDto?>(null) }
    var repayTarget by remember { mutableStateOf<LiabilityAdminDto?>(null) }

    val loadedOutstanding = remember(state.items) {
        state.items.fold(BigDecimal.ZERO) { acc, item -> acc.add(item.currentBalance) }
    }

    Column(modifier = modifier.fillMaxSize()) {
        if (state.isLoadingList || state.isLoadingDetail || state.isSubmitting) {
            MuhaasibLinearLoadingIndicator()
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 16.dp, bottom = 96.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            if (state.actionError != null) {
                item(key = "liab-action-err") {
                    ApiErrorBanner(
                        error = state.actionError,
                        onDismiss = onDismissActionError,
                        screenContext = "Liabilities",
                    )
                }
            }
            state.pendingRepayment?.let { pending ->
                item(key = "liab-pending-repayment") {
                    Surface(
                        shape = MaterialTheme.shapes.large,
                        color = MaterialTheme.colorScheme.secondaryContainer,
                        contentColor = MaterialTheme.colorScheme.onSecondaryContainer,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier.padding(14.dp),
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Text(
                                text = stringResource(
                                    R.string.liab_pending_repayment_banner,
                                    Formatters.currency(pending.amount),
                                    pending.liabilityTitle,
                                    pending.paymentDate,
                                ),
                                style = MaterialTheme.typography.bodySmall,
                                fontWeight = FontWeight.SemiBold,
                            )
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                Button(
                                    enabled = !state.isSubmitting,
                                    onClick = onRetryPendingRepayment,
                                    shape = MuhaasibShapeTokens.Pill,
                                    modifier = Modifier.heightIn(min = 48.dp),
                                ) {
                                    Text(stringResource(R.string.liab_retry_pending))
                                }
                                TextButton(
                                    enabled = !state.isSubmitting,
                                    onClick = onDismissPendingRepayment,
                                    modifier = Modifier.heightIn(min = 48.dp),
                                ) {
                                    Text(stringResource(R.string.liab_dismiss_pending))
                                }
                            }
                        }
                    }
                }
            }
            if (state.listError != null) {
                item(key = "liab-list-err") {
                    ApiErrorBanner(
                        error = state.listError,
                        onDismiss = onDismissListError,
                        actionLabel = stringResource(R.string.action_retry),
                        onAction = onRefresh,
                        screenContext = "Liabilities / List",
                    )
                }
            }

            item(key = "liab-hero") {
                KpiCard(
                    label = stringResource(R.string.liab_total_outstanding_label),
                    value = Formatters.currency(loadedOutstanding),
                    supportingText = if (state.totalCount > state.items.size) {
                        stringResource(R.string.kpi_scope_loaded)
                    } else {
                        null
                    },
                    icon = Icons.Default.AccountBalance,
                    tone = if (loadedOutstanding > BigDecimal.ZERO) StatusTone.WARNING else StatusTone.SUCCESS,
                    modifier = Modifier.fillMaxWidth(),
                )
            }

            item(key = "liab-header") {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Button(
                        onClick = { showCreateSheet = true },
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(6.dp))
                        Text(stringResource(R.string.liab_add))
                    }
                    IconButton(onClick = onRefresh, modifier = Modifier.size(48.dp)) {
                        Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                    }
                }
            }

            if (state.items.isEmpty() && !state.isLoadingList && state.listError == null) {
                item(key = "liab-empty") {
                    EmptyState(
                        illustrationRes = R.drawable.ic_empty_accounts,
                        title = stringResource(R.string.liab_empty),
                        message = stringResource(R.string.liab_empty_subtitle),
                    )
                }
            }

            items(state.items, key = { it.id }) { item ->
                val principal = item.totalPrincipal
                val repaid = (principal - item.currentBalance).coerceAtLeast(BigDecimal.ZERO)
                val progress = if (principal > BigDecimal.ZERO) {
                    repaid.divide(principal, 4, RoundingMode.HALF_UP).toFloat().coerceIn(0f, 1f)
                } else {
                    0f
                }
                val repaidPct = if (principal > BigDecimal.ZERO) {
                    repaid.multiply(BigDecimal(100))
                        .divide(principal, 0, RoundingMode.HALF_UP)
                        .toInt()
                        .coerceIn(0, 100)
                } else {
                    0
                }

                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.surfaceContainerLow,
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(MaterialTheme.shapes.large)
                        .clickable { onOpenDetail(item.id) },
                ) {
                    Column(
                        modifier = Modifier.padding(16.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.Top,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(item.title, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
                                item.lenderName?.takeIf { it.isNotBlank() }?.let {
                                    Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                                }
                            }
                            Spacer(Modifier.width(8.dp))
                            FlowRow(
                                horizontalArrangement = Arrangement.spacedBy(4.dp),
                                verticalArrangement = Arrangement.spacedBy(4.dp),
                            ) {
                                StatusPill(text = item.type, tone = StatusTone.INFO)
                                StatusPill(
                                    text = item.status ?: LiabilityStatuses.ACTIVE,
                                    tone = liabilityStatusTone(item.status),
                                    showDot = true,
                                )
                            }
                        }
                        Text(
                            text = stringResource(
                                R.string.liab_balance_format,
                                Formatters.currency(item.currentBalance),
                                Formatters.currency(item.totalPrincipal),
                            ),
                            style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                            fontWeight = FontWeight.SemiBold,
                        )
                        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            LinearProgressIndicator(
                                progress = { progress },
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .height(6.dp)
                                    .clip(MuhaasibShapeTokens.Pill),
                            )
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Text(
                                    text = stringResource(R.string.liab_repaid_progress_label, repaidPct),
                                    style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                                item.dueDate?.takeIf { it.isNotBlank() }?.let { due ->
                                    Text(
                                        text = stringResource(
                                            R.string.liab_due_date_format,
                                            MuhaasibDateFormatters.friendlyDate(
                                                isoDate = due,
                                                locale = activeLocale,
                                                todayLabel = todayLabel,
                                                yesterdayLabel = yesterdayLabel,
                                            ),
                                        ),
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                            }
                        }
                        FlowRow(
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            if (item.currentBalance > BigDecimal.ZERO) {
                                Button(
                                    onClick = { repayTarget = item },
                                    shape = MuhaasibShapeTokens.Pill,
                                    modifier = Modifier.heightIn(min = 48.dp),
                                ) {
                                    Icon(Icons.Default.Payments, contentDescription = null, modifier = Modifier.size(18.dp))
                                    Spacer(Modifier.width(6.dp))
                                    Text(stringResource(R.string.liab_record_repayment))
                                }
                            }
                            OutlinedButton(
                                onClick = { editTarget = item },
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Text(stringResource(R.string.action_edit))
                            }
                        }
                    }
                }
            }

            if (state.totalCount > state.pageSize) {
                item(key = "liab-pager") {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            text = stringResource(R.string.liab_page_format, state.page, state.totalCount),
                            style = MaterialTheme.typography.labelMedium.withTabularNumerals(),
                        )
                        Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                            TextButton(enabled = state.page > 1 && !state.isLoadingList, onClick = { onLoadPage(state.page - 1) }) {
                                Text(stringResource(R.string.action_previous))
                            }
                            TextButton(enabled = state.hasMore && !state.isLoadingList, onClick = { onLoadPage(state.page + 1) }) {
                                Text(stringResource(R.string.action_next))
                            }
                        }
                    }
                }
            }
        }
    }

    state.selectedLiability?.let { detail ->
        val sheetState = rememberGuardedModalSheetState(isBusy = false)
        ModalBottomSheet(
            onDismissRequest = onCloseDetail,
            sheetState = sheetState,
            shape = MuhaasibShapeTokens.BottomSheet,
            containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 20.dp)
                    .padding(bottom = 24.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = detail.title,
                        style = MaterialTheme.typography.titleLarge,
                        fontWeight = FontWeight.Bold,
                        modifier = Modifier.weight(1f),
                    )
                    StatusPill(
                        text = detail.status ?: LiabilityStatuses.ACTIVE,
                        tone = liabilityStatusTone(detail.status),
                        showDot = true,
                    )
                }
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .weight(1f, fill = false)
                        .verticalScroll(rememberScrollState()),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    StatusPill(text = detail.type, tone = StatusTone.INFO)
                    detail.lenderName?.takeIf { it.isNotBlank() }?.let {
                        Text(stringResource(R.string.liab_lender_format, it))
                    }
                    Text(
                        stringResource(
                            R.string.liab_balance_format,
                            Formatters.currency(detail.currentBalance),
                            Formatters.currency(detail.totalPrincipal),
                        ),
                        style = MaterialTheme.typography.titleMedium.withTabularNumerals(),
                        fontWeight = FontWeight.Bold,
                    )
                    detail.dueDate?.takeIf { it.isNotBlank() }?.let { due ->
                        Text(
                            stringResource(
                                R.string.liab_due_date_format,
                                MuhaasibDateFormatters.friendlyDate(
                                    isoDate = due,
                                    locale = activeLocale,
                                    todayLabel = todayLabel,
                                    yesterdayLabel = yesterdayLabel,
                                ),
                            ),
                        )
                    }
                    detail.notes?.takeIf { it.isNotBlank() }?.let {
                        Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                ) {
                    TextButton(onClick = onCloseDetail) { Text(stringResource(R.string.action_close)) }
                    if (detail.currentBalance > BigDecimal.ZERO) {
                        Button(
                            onClick = {
                                onCloseDetail()
                                repayTarget = detail
                            },
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) { Text(stringResource(R.string.liab_record_repayment)) }
                    }
                }
            }
        }
    }

    if (showCreateSheet) {
        LiabilityEditorSheet(
            existing = null,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showCreateSheet = false },
            onCreate = { title, type, lender, principal, dueDate, notes ->
                onCreateLiability(title, type, lender, principal, dueDate, notes) { showCreateSheet = false }
            },
            onUpdate = { _, _, _, _, _ -> },
        )
    }
    editTarget?.let { target ->
        LiabilityEditorSheet(
            existing = target,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { editTarget = null },
            onCreate = { _, _, _, _, _, _ -> },
            onUpdate = { title, lender, dueDate, status, notes ->
                onUpdateLiability(target.id, title, lender, dueDate, status, notes) { editTarget = null }
            },
        )
    }
    repayTarget?.let { target ->
        RecordRepaymentSheet(
            liability = target,
            accounts = state.paymentAccounts,
            branchId = state.activeBranchId,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { repayTarget = null },
            onSubmit = { amount, mode, date, notes, accountId, confirmedBranchId ->
                onRecordRepayment(target.id, target.title, amount, mode, date, notes, accountId, confirmedBranchId) {
                    repayTarget = null
                }
            },
        )
    }
}

private fun liabilityStatusTone(status: String?): StatusTone = when (status?.lowercase()) {
    "settled", "closed", "paid" -> StatusTone.SUCCESS
    "overdue", "defaulted" -> StatusTone.ERROR
    "active" -> StatusTone.WARNING
    else -> StatusTone.NEUTRAL
}

@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
@Composable
private fun LiabilityEditorSheet(
    existing: LiabilityAdminDto?,
    isSubmitting: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onCreate: (String, String, String?, BigDecimal, String?, String?) -> Unit,
    onUpdate: (String, String?, String?, String?, String?) -> Unit,
) {
    var title by remember(existing) { mutableStateOf(existing?.title.orEmpty()) }
    var type by remember(existing) { mutableStateOf(existing?.type ?: LiabilityTypes.LOAN) }
    var lender by remember(existing) { mutableStateOf(existing?.lenderName.orEmpty()) }
    var principalText by remember(existing) { mutableStateOf(existing?.totalPrincipal?.toPlainString().orEmpty()) }
    var dueDate by remember(existing) { mutableStateOf(existing?.dueDate.orEmpty()) }
    var status by remember(existing) { mutableStateOf(existing?.status ?: LiabilityStatuses.ACTIVE) }
    var notes by remember(existing) { mutableStateOf(existing?.notes.orEmpty()) }

    val parsedPrincipal = parsePositivePaymentAmount(principalText)
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(if (existing == null) R.string.liab_add else R.string.liab_edit),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Liabilities / Editor")
                }
                OutlinedTextField(
                    value = title,
                    onValueChange = { title = it },
                    label = { Text(stringResource(R.string.liab_title_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (existing == null) {
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        LiabilityTypes.all.forEach { t ->
                            FilterChip(
                                selected = type == t,
                                onClick = { type = t },
                                shape = MuhaasibShapeTokens.Pill,
                                label = { Text(t) },
                            )
                        }
                    }
                    OutlinedTextField(
                        value = principalText,
                        onValueChange = { principalText = it },
                        label = { Text(stringResource(R.string.liab_principal_label)) },
                        singleLine = true,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                } else {
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        LiabilityStatuses.suggestions.forEach { s ->
                            FilterChip(
                                selected = status == s,
                                onClick = { status = s },
                                shape = MuhaasibShapeTokens.Pill,
                                label = { Text(s) },
                            )
                        }
                    }
                }
                OutlinedTextField(
                    value = lender,
                    onValueChange = { lender = it },
                    label = { Text(stringResource(R.string.liab_lender_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = dueDate,
                    onValueChange = { dueDate = it },
                    label = { Text(stringResource(R.string.liab_due_date_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = notes,
                    onValueChange = { notes = it },
                    label = { Text(stringResource(R.string.liab_notes_label)) },
                    minLines = 2,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(enabled = !isSubmitting, onClick = onDismiss) {
                    Text(stringResource(R.string.action_cancel))
                }
                Button(
                    enabled = !isSubmitting && title.isNotBlank() && (existing != null || parsedPrincipal != null),
                    onClick = {
                        if (existing == null) {
                            val principal = parsedPrincipal ?: return@Button
                            onCreate(title, type, lender, principal, dueDate, notes)
                        } else {
                            onUpdate(title, lender, dueDate, status, notes)
                        }
                    },
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) { Text(stringResource(R.string.action_save)) }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
@Composable
private fun RecordRepaymentSheet(
    liability: LiabilityAdminDto,
    accounts: List<FinancialAccountDto>,
    branchId: String?,
    isSubmitting: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (BigDecimal, String, String, String?, String?, String?) -> Unit,
) {
    val defaultDate = remember { LocalDate.now(ZoneId.of("Asia/Kolkata")).toString() }
    var amountText by remember(liability.id) { mutableStateOf("") }
    var paymentMode by remember(liability.id) { mutableStateOf(ExpensePaymentModes.CASH) }
    var paymentDate by remember(liability.id) { mutableStateOf(defaultDate) }
    var selectedAccountId by remember(liability.id, branchId, paymentMode) { mutableStateOf<String?>(null) }
    var notes by remember(liability.id) { mutableStateOf("") }

    val compatibleAccounts = remember(accounts, paymentMode, branchId) {
        accounts.filter { ExpensePaymentModes.isAccountCompatible(it, paymentMode, branchId) }
    }
    val selectedAccountStillValid = selectedAccountId == null ||
        compatibleAccounts.any { it.id == selectedAccountId }
    val effectiveAccountId = selectedAccountId?.takeIf { selectedAccountStillValid }
    val parsedAmount = parsePositivePaymentAmount(amountText)
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(R.string.liab_record_repayment_title, liability.title),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Liabilities / Repayment")
                }
                if (!selectedAccountStillValid) {
                    Text(
                        text = stringResource(R.string.liab_account_stale_warning),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                }
                Text(
                    text = stringResource(R.string.liab_remaining_format, Formatters.currency(liability.currentBalance)),
                    style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                OutlinedTextField(
                    value = amountText,
                    onValueChange = { amountText = it },
                    label = { Text(stringResource(R.string.liab_repayment_amount_label)) },
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = paymentDate,
                    onValueChange = { paymentDate = it },
                    label = { Text(stringResource(R.string.liab_repayment_date_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    ExpensePaymentModes.all.forEach { mode ->
                        FilterChip(
                            selected = paymentMode == mode,
                            onClick = {
                                paymentMode = mode
                                selectedAccountId = null
                            },
                            shape = MuhaasibShapeTokens.Pill,
                            label = { Text(mode) },
                        )
                    }
                }
                if (compatibleAccounts.isNotEmpty()) {
                    Text(stringResource(R.string.liab_payment_account_label), style = MaterialTheme.typography.labelMedium)
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        FilterChip(
                            selected = selectedAccountId == null,
                            onClick = { selectedAccountId = null },
                            shape = MuhaasibShapeTokens.Pill,
                            label = { Text(stringResource(R.string.liab_account_none)) },
                        )
                        compatibleAccounts.forEach { acct ->
                            val acctId = acct.id ?: return@forEach
                            FilterChip(
                                selected = selectedAccountId == acctId,
                                onClick = { selectedAccountId = acctId },
                                shape = MuhaasibShapeTokens.Pill,
                                label = { Text(acct.name ?: acct.code.orEmpty()) },
                            )
                        }
                    }
                }
                OutlinedTextField(
                    value = notes,
                    onValueChange = { notes = it },
                    label = { Text(stringResource(R.string.liab_notes_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(enabled = !isSubmitting, onClick = onDismiss) {
                    Text(stringResource(R.string.action_cancel))
                }
                Button(
                    enabled = !isSubmitting &&
                        parsedAmount != null &&
                        parsedAmount <= liability.currentBalance &&
                        paymentDate.isNotBlank() &&
                        selectedAccountStillValid,
                    onClick = {
                        val amt = parsedAmount ?: return@Button
                        onSubmit(amt, paymentMode, paymentDate, notes.trim().takeIf { it.isNotEmpty() }, effectiveAccountId, branchId)
                    },
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) { Text(stringResource(R.string.action_confirm)) }
            }
        }
    }
}
