package com.muhaasib.app.ui.wasooli

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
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
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Info
import androidx.compose.material.icons.filled.Payments
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.WasooliAssignmentDto
import com.muhaasib.app.api.generated.models.WasooliCollectionDto
import com.muhaasib.app.api.generated.models.WasooliDepositDto
import com.muhaasib.app.api.generated.models.WasooliWorkerReportRowDto
import com.muhaasib.app.api.generated.models.WorkerCashLedgerEntryDto
import com.muhaasib.app.data.repository.WasooliAssignmentStatuses
import com.muhaasib.app.data.repository.WasooliCollectionSources
import com.muhaasib.app.data.repository.WasooliDepositStatuses
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.InitialsAvatar
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.SkeletonListPlaceholder
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal
import java.math.RoundingMode
import java.util.Locale

@Composable
internal fun AssignmentsTabContent(
    state: WasooliUiState,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    onSetStatusFilter: (String?) -> Unit,
    onLoadMore: () -> Unit,
    onOpenDetail: (WasooliAssignmentDto) -> Unit,
    onOpenEdit: (WasooliAssignmentDto) -> Unit,
    onMarkCompleted: (WasooliAssignmentDto) -> Unit,
    onOpenCancel: (WasooliAssignmentDto) -> Unit,
    onOpenRecordCollection: (WasooliAssignmentDto) -> Unit,
    onDismissError: () -> Unit,
) {
    Column(modifier = Modifier.fillMaxSize()) {
        LazyRow(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 8.dp),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            item {
                FilterChip(
                    selected = state.assignmentStatusFilter == null,
                    shape = MuhaasibShapeTokens.Pill,
                    onClick = { onSetStatusFilter(null) },
                    label = { Text(stringResource(R.string.wasooli_filter_all), maxLines = 1, softWrap = false) },
                )
            }
            items(WasooliAssignmentStatuses.filterable) { status ->
                FilterChip(
                    selected = state.assignmentStatusFilter == status,
                    shape = MuhaasibShapeTokens.Pill,
                    onClick = { onSetStatusFilter(status) },
                    label = { Text(assignmentStatusLabel(status), maxLines = 1, softWrap = false) },
                )
            }
        }

        if (state.assignmentsError != null) {
            ApiErrorBanner(
                error = state.assignmentsError,
                onDismiss = onDismissError,
                screenContext = "Wasooli / Assignments",
                modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
            )
        }

        if (state.isLoadingAssignments && state.assignments.isEmpty()) {
            SkeletonListPlaceholder(rowCount = 4)
            return@Column
        }

        if (state.assignments.isEmpty()) {
            Box(
                Modifier
                    .fillMaxSize()
                    .padding(bottom = 80.dp),
                contentAlignment = Alignment.Center,
            ) {
                EmptyState(
                    illustrationRes = R.drawable.ic_empty_inbox,
                    title = stringResource(R.string.wasooli_empty_assignments),
                    message = stringResource(R.string.wasooli_report_disclaimer_fallback),
                )
            }
            return@Column
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 4.dp, bottom = 96.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            items(state.assignments, key = { it.id.orEmpty() }) { a ->
                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.surfaceContainerLow,
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(MaterialTheme.shapes.large)
                        .clickable { onOpenDetail(a) },
                ) {
                    Column(
                        modifier = Modifier.padding(16.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            InitialsAvatar(name = a.customerName.orEmpty(), size = 40.dp)
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    text = a.customerName.orEmpty(),
                                    style = MaterialTheme.typography.titleMedium,
                                    fontWeight = FontWeight.SemiBold,
                                )
                                if (!a.customerPhone.isNullOrBlank() || !a.customerAddress.isNullOrBlank()) {
                                    Text(
                                        text = listOfNotNull(a.customerPhone, a.customerAddress).joinToString(" • "),
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                            }
                            StatusPill(
                                text = assignmentStatusLabel(a.status),
                                tone = assignmentStatusTone(a.status),
                            )
                        }

                        Text(
                            text = buildString {
                                if (state.canManage && !a.workerDisplayName.isNullOrBlank()) {
                                    append(stringResource(R.string.wasooli_worker_label, a.workerDisplayName))
                                    append(" • ")
                                }
                                append(a.branchName ?: stringResource(R.string.wasooli_all_branches))
                                if (!a.dueDate.isNullOrBlank()) {
                                    val friendly = MuhaasibDateFormatters.friendlyDate(
                                        a.dueDate,
                                        locale = locale,
                                        todayLabel = todayLabel,
                                        yesterdayLabel = yesterdayLabel,
                                    )
                                    append(" • ")
                                    append(stringResource(R.string.wasooli_due_label, friendly))
                                }
                            },
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )

                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Column {
                                Text(
                                    stringResource(R.string.wasooli_outstanding_label),
                                    style = MaterialTheme.typography.labelSmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                                CurrencyText(
                                    amount = a.consolidatedOutstandingBalance,
                                    style = MaterialTheme.typography.titleSmall,
                                )
                            }
                            if (a.targetAmount != null) {
                                Column(horizontalAlignment = Alignment.End) {
                                    Text(
                                        stringResource(R.string.wasooli_target_progress_label),
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                    Text(
                                        "${Formatters.currency(a.collectedAgainstAssignment)} / ${Formatters.currency(a.targetAmount)}",
                                        style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                                        fontWeight = FontWeight.SemiBold,
                                    )
                                }
                            }
                        }

                        // Target collection progress bar
                        val target = a.targetAmount
                        if (target != null && target > BigDecimal.ZERO) {
                            val collected = (a.collectedAgainstAssignment ?: BigDecimal.ZERO).max(BigDecimal.ZERO)
                            val progress = collected.divide(target, 4, RoundingMode.HALF_UP).toFloat().coerceIn(0f, 1f)
                            LinearProgressIndicator(
                                progress = { progress },
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .height(6.dp)
                                    .clip(MuhaasibShapeTokens.Pill),
                            )
                        }

                        if (a.status == WasooliAssignmentStatuses.ACTIVE) {
                            val isOwnAssignment = a.workerUserId == state.currentUserId
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                if (isOwnAssignment) {
                                    Button(
                                        onClick = { onOpenRecordCollection(a) },
                                        shape = MuhaasibShapeTokens.Pill,
                                        modifier = Modifier
                                            .weight(1f)
                                            .heightIn(min = 48.dp),
                                    ) {
                                        Icon(Icons.Default.Payments, contentDescription = null, modifier = Modifier.size(16.dp))
                                        Spacer(Modifier.width(4.dp))
                                        Text(stringResource(R.string.wasooli_action_collect), maxLines = 1, softWrap = false)
                                    }
                                }
                                if (state.canManage) {
                                    OutlinedButton(
                                        onClick = { onOpenEdit(a) },
                                        shape = MuhaasibShapeTokens.Pill,
                                        modifier = Modifier.heightIn(min = 48.dp),
                                    ) {
                                        Text(stringResource(R.string.action_edit))
                                    }
                                    TextButton(onClick = { onOpenCancel(a) }) {
                                        Text(stringResource(R.string.action_cancel))
                                    }
                                }
                            }
                            if (state.canManage && (a.remainingTargetAmount ?: BigDecimal.ZERO) <= BigDecimal.ZERO && a.targetAmount != null) {
                                TextButton(onClick = { onMarkCompleted(a) }) {
                                    Text(stringResource(R.string.wasooli_action_mark_completed))
                                }
                            }
                        }
                    }
                }
            }

            if (state.hasMoreAssignments) {
                item {
                    OutlinedButton(
                        onClick = onLoadMore,
                        enabled = !state.isLoadingMoreAssignments,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 48.dp),
                    ) {
                        Text(
                            if (state.isLoadingMoreAssignments) {
                                stringResource(R.string.wasooli_loading)
                            } else {
                                stringResource(R.string.action_load_more)
                            },
                        )
                    }
                }
            }
        }
    }
}

@Composable
internal fun CollectionsTabContent(
    state: WasooliUiState,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    onSetSourceFilter: (String?) -> Unit,
    onLoadMore: () -> Unit,
    onOpenDirectOwnerCollection: () -> Unit,
    onDismissError: () -> Unit,
) {
    Column(modifier = Modifier.fillMaxSize()) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 8.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            LazyRow(
                modifier = Modifier.weight(1f),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                item {
                    FilterChip(
                        selected = state.collectionSourceFilter == null,
                        shape = MuhaasibShapeTokens.Pill,
                        onClick = { onSetSourceFilter(null) },
                        label = { Text(stringResource(R.string.wasooli_filter_all), maxLines = 1, softWrap = false) },
                    )
                }
                items(WasooliCollectionSources.filterable) { src ->
                    FilterChip(
                        selected = state.collectionSourceFilter == src,
                        shape = MuhaasibShapeTokens.Pill,
                        onClick = { onSetSourceFilter(src) },
                        label = { Text(collectionSourceLabel(src), maxLines = 1, softWrap = false) },
                    )
                }
            }
            if (state.isOwner) {
                OutlinedButton(
                    onClick = onOpenDirectOwnerCollection,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.wasooli_action_direct_entry), maxLines = 1, softWrap = false)
                }
            }
        }

        if (state.collectionsError != null) {
            ApiErrorBanner(
                error = state.collectionsError,
                onDismiss = onDismissError,
                screenContext = "Wasooli / Collections",
                modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
            )
        }

        if (state.isLoadingCollections && state.collections.isEmpty()) {
            SkeletonListPlaceholder(rowCount = 4)
            return@Column
        }

        if (state.collections.isEmpty()) {
            Box(
                Modifier
                    .fillMaxSize()
                    .padding(bottom = 80.dp),
                contentAlignment = Alignment.Center,
            ) {
                EmptyState(
                    illustrationRes = R.drawable.ic_empty_inbox,
                    title = stringResource(R.string.wasooli_empty_collections),
                    message = stringResource(R.string.wasooli_report_disclaimer_fallback),
                )
            }
            return@Column
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 4.dp, bottom = 96.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            items(state.collections, key = { it.collectionId.orEmpty() }) { c: WasooliCollectionDto ->
                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.surfaceContainerLow,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(16.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(
                                text = c.customerName.orEmpty(),
                                style = MaterialTheme.typography.titleMedium,
                                fontWeight = FontWeight.SemiBold,
                                modifier = Modifier.weight(1f),
                            )
                            CurrencyText(
                                amount = c.amount,
                                style = MaterialTheme.typography.titleMedium,
                                color = MaterialTheme.colorScheme.primary,
                            )
                        }
                        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            StatusPill(paymentModeLabel(c.paymentMode), tone = StatusTone.INFO)
                            StatusPill(collectionSourceLabel(c.source), tone = StatusTone.NEUTRAL)
                            if (c.affectsWorkerCashInHand == true) {
                                StatusPill(stringResource(R.string.wasooli_badge_worker_cash), tone = StatusTone.WARNING)
                            }
                        }
                        Text(
                            text = buildString {
                                append(stringResource(R.string.wasooli_worker_label, c.workerDisplayName.orEmpty()))
                                append(" • ")
                                append(c.branchName.orEmpty())
                                append(" • ")
                                append(
                                    MuhaasibDateFormatters.friendlyDate(
                                        c.collectionDate,
                                        locale = locale,
                                        todayLabel = todayLabel,
                                        yesterdayLabel = yesterdayLabel,
                                    ),
                                )
                            },
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        if (!c.reference.isNullOrBlank()) {
                            Text(
                                text = stringResource(R.string.wasooli_ref_label, c.reference),
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                        if (!c.notes.isNullOrBlank()) {
                            Text(text = c.notes, style = MaterialTheme.typography.bodySmall)
                        }
                    }
                }
            }

            if (state.hasMoreCollections) {
                item {
                    OutlinedButton(
                        onClick = onLoadMore,
                        enabled = !state.isLoadingMoreCollections,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 48.dp),
                    ) {
                        Text(
                            if (state.isLoadingMoreCollections) {
                                stringResource(R.string.wasooli_loading)
                            } else {
                                stringResource(R.string.action_load_more)
                            },
                        )
                    }
                }
            }
        }
    }
}

@Composable
internal fun DepositsTabContent(
    state: WasooliUiState,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    onSetStatusFilter: (String?) -> Unit,
    onLoadMore: () -> Unit,
    onOpenVerifyDeposit: (WasooliDepositDto) -> Unit,
    onOpenRejectDeposit: (WasooliDepositDto) -> Unit,
    onDismissError: () -> Unit,
) {
    Column(modifier = Modifier.fillMaxSize()) {
        LazyRow(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 8.dp),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            item {
                FilterChip(
                    selected = state.depositStatusFilter == null,
                    shape = MuhaasibShapeTokens.Pill,
                    onClick = { onSetStatusFilter(null) },
                    label = { Text(stringResource(R.string.wasooli_filter_all), maxLines = 1, softWrap = false) },
                )
            }
            items(WasooliDepositStatuses.filterable) { status ->
                FilterChip(
                    selected = state.depositStatusFilter == status,
                    shape = MuhaasibShapeTokens.Pill,
                    onClick = { onSetStatusFilter(status) },
                    label = { Text(depositStatusLabel(status), maxLines = 1, softWrap = false) },
                )
            }
        }

        if (state.depositsError != null) {
            ApiErrorBanner(
                error = state.depositsError,
                onDismiss = onDismissError,
                screenContext = "Wasooli / Deposits",
                modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp),
            )
        }

        if (state.isLoadingDeposits && state.deposits.isEmpty()) {
            SkeletonListPlaceholder(rowCount = 4)
            return@Column
        }

        if (state.deposits.isEmpty()) {
            Box(
                Modifier
                    .fillMaxSize()
                    .padding(bottom = 80.dp),
                contentAlignment = Alignment.Center,
            ) {
                EmptyState(
                    illustrationRes = R.drawable.ic_empty_accounts,
                    title = stringResource(R.string.wasooli_empty_deposits),
                    message = stringResource(R.string.wasooli_report_disclaimer_fallback),
                )
            }
            return@Column
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 4.dp, bottom = 96.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            items(state.deposits, key = { it.id.orEmpty() }) { d ->
                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.surfaceContainerLow,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(16.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            InitialsAvatar(name = d.workerDisplayName.orEmpty(), size = 40.dp)
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    text = d.workerDisplayName.orEmpty(),
                                    style = MaterialTheme.typography.titleMedium,
                                    fontWeight = FontWeight.SemiBold,
                                )
                                Text(
                                    text = "${d.branchName.orEmpty()} • ${
                                        MuhaasibDateFormatters.friendlyDate(
                                            d.depositDate,
                                            locale = locale,
                                            todayLabel = todayLabel,
                                            yesterdayLabel = yesterdayLabel,
                                        )
                                    }",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                            StatusPill(
                                text = depositStatusLabel(d.status),
                                tone = depositStatusTone(d.status),
                            )
                        }

                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Column {
                                Text(
                                    stringResource(R.string.wasooli_declared_label),
                                    style = MaterialTheme.typography.labelSmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                                CurrencyText(
                                    amount = d.declaredDepositAmount,
                                    style = MaterialTheme.typography.titleMedium,
                                )
                            }
                            if (d.verifiedAmount != null) {
                                Column(horizontalAlignment = Alignment.End) {
                                    Text(
                                        stringResource(R.string.wasooli_verified_label),
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                    CurrencyText(
                                        amount = d.verifiedAmount,
                                        style = MaterialTheme.typography.titleMedium,
                                    )
                                }
                            }
                        }

                        val disc = d.discrepancyAmount
                        if (disc != null && disc.compareTo(BigDecimal.ZERO) != 0) {
                            Text(
                                text = stringResource(R.string.wasooli_discrepancy_label, Formatters.currency(disc)),
                                style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                color = MaterialTheme.colorScheme.error,
                                fontWeight = FontWeight.Medium,
                            )
                        }
                        if (!d.notes.isNullOrBlank()) {
                            Text(text = d.notes, style = MaterialTheme.typography.bodySmall)
                        }
                        if (!d.verificationNotes.isNullOrBlank()) {
                            Text(
                                text = stringResource(R.string.wasooli_verification_notes_label, d.verificationNotes),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }

                        if (d.status == WasooliDepositStatuses.PENDING_VERIFICATION && state.canManageDepositBranch(d.branchId)) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                Button(
                                    onClick = { onOpenVerifyDeposit(d) },
                                    shape = MuhaasibShapeTokens.Pill,
                                    modifier = Modifier
                                        .weight(1f)
                                        .heightIn(min = 48.dp),
                                ) {
                                    Text(stringResource(R.string.wasooli_action_verify), maxLines = 1, softWrap = false)
                                }
                                OutlinedButton(
                                    onClick = { onOpenRejectDeposit(d) },
                                    shape = MuhaasibShapeTokens.Pill,
                                    modifier = Modifier
                                        .weight(1f)
                                        .heightIn(min = 48.dp),
                                ) {
                                    Text(stringResource(R.string.wasooli_action_reject), maxLines = 1, softWrap = false)
                                }
                            }
                        }
                    }
                }
            }

            if (state.hasMoreDeposits) {
                item {
                    OutlinedButton(
                        onClick = onLoadMore,
                        enabled = !state.isLoadingMoreDeposits,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 48.dp),
                    ) {
                        Text(
                            if (state.isLoadingMoreDeposits) {
                                stringResource(R.string.wasooli_loading)
                            } else {
                                stringResource(R.string.action_load_more)
                            },
                        )
                    }
                }
            }
        }
    }
}

@Composable
internal fun CashAndReportTabContent(
    state: WasooliUiState,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    onSetLedgerWorker: (String) -> Unit,
    onOpenSubmitDeposit: () -> Unit,
    onDismissLedgerError: () -> Unit,
    onDismissReportError: () -> Unit,
) {
    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(horizontal = 16.dp, vertical = 12.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        item {
            Surface(
                shape = MuhaasibShapeTokens.HeroCard,
                color = MaterialTheme.colorScheme.surfaceContainerLow,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(
                    modifier = Modifier.padding(16.dp),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    Text(
                        text = stringResource(R.string.wasooli_cash_in_hand_title),
                        style = MaterialTheme.typography.titleMedium,
                        fontWeight = FontWeight.SemiBold,
                    )
                    if (state.canManage && state.workers.isNotEmpty()) {
                        val selectedWorker = state.workers.firstOrNull { it.id == state.ledgerWorkerId }
                        PickerDropdownField(
                            label = stringResource(R.string.wasooli_field_worker),
                            selectedLabel = selectedWorker?.displayName ?: state.currentUserDisplayName,
                            items = state.workers,
                            itemLabel = { it.displayName.orEmpty() },
                            onSelect = { w -> w.id?.let(onSetLedgerWorker) },
                        )
                    }
                    if (state.ledgerError != null) {
                        ApiErrorBanner(
                            error = state.ledgerError,
                            onDismiss = onDismissLedgerError,
                            screenContext = "Wasooli / Cash Ledger",
                        )
                    }
                    val targetLedgerWorkerId = if (state.canManage) state.ledgerWorkerId ?: state.currentUserId else state.currentUserId
                    val ledger = state.cashLedger?.takeIf {
                        targetLedgerWorkerId == null || it.workerUserId == targetLedgerWorkerId
                    }
                    if (state.isLoadingLedger && ledger == null) {
                        MuhaasibLoadingIndicator(size = 24.dp)
                    } else if (ledger != null) {
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            SummaryMetric(stringResource(R.string.wasooli_metric_cash_in_hand), Formatters.currency(ledger.currentCashInHand))
                            SummaryMetric(stringResource(R.string.wasooli_metric_pending_deposits), Formatters.currency(ledger.pendingDepositAmount))
                            SummaryMetric(stringResource(R.string.wasooli_metric_available), Formatters.currency(ledger.availableToDeposit))
                        }
                        val total = (ledger.currentCashInHand ?: BigDecimal.ZERO).max(BigDecimal.ZERO)
                        if (total > BigDecimal.ZERO) {
                            val depositedPending = (ledger.pendingDepositAmount ?: BigDecimal.ZERO).max(BigDecimal.ZERO)
                            val pct = depositedPending.divide(total, 4, RoundingMode.HALF_UP).toFloat().coerceIn(0f, 1f)
                            LinearProgressIndicator(
                                progress = { pct },
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .height(6.dp)
                                    .clip(MuhaasibShapeTokens.Pill),
                            )
                        }
                        Button(
                            onClick = onOpenSubmitDeposit,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 48.dp),
                        ) {
                            Text(stringResource(R.string.wasooli_action_submit_deposit))
                        }
                    }
                }
            }
        }

        // Report Section with mandatory §10.3 Disclaimer
        item {
            Surface(
                shape = MuhaasibShapeTokens.HeroCard,
                color = MaterialTheme.colorScheme.surfaceContainer,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(
                    modifier = Modifier.padding(16.dp),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    val report = state.workerReport
                    Text(
                        text = report?.collectionBasisLabel ?: stringResource(R.string.wasooli_report_title),
                        style = MaterialTheme.typography.titleMedium,
                        fontWeight = FontWeight.SemiBold,
                    )
                    Row(verticalAlignment = Alignment.Top, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        Icon(
                            Icons.Default.Info,
                            contentDescription = null,
                            modifier = Modifier
                                .size(16.dp)
                                .padding(top = 2.dp),
                            tint = MaterialTheme.colorScheme.primary,
                        )
                        Text(
                            text = report?.disclaimer ?: stringResource(R.string.wasooli_report_disclaimer_fallback),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                    if (state.reportError != null) {
                        ApiErrorBanner(
                            error = state.reportError,
                            onDismiss = onDismissReportError,
                            screenContext = "Wasooli / Report",
                        )
                    }
                    if (state.isLoadingReport && report == null) {
                        MuhaasibLoadingIndicator(size = 24.dp)
                    } else if (report != null) {
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            SummaryMetric(stringResource(R.string.wasooli_metric_total_recorded), Formatters.currency(report.totalRecordedCollected))
                            SummaryMetric(stringResource(R.string.wasooli_metric_verified_deposited), Formatters.currency(report.totalVerifiedCashDeposited))
                            SummaryMetric(stringResource(R.string.wasooli_metric_shortfall), Formatters.currency(report.totalDepositShortfallDiscrepancy))
                        }
                        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                            SummaryMetric(stringResource(R.string.wasooli_metric_declared_cash), Formatters.currency(report.totalDeclaredCashCollected))
                            SummaryMetric(stringResource(R.string.wasooli_metric_owner_direct), Formatters.currency(report.totalOwnerDirectCashCollected))
                            SummaryMetric(stringResource(R.string.wasooli_metric_non_cash), Formatters.currency(report.totalNonCashCollected))
                        }
                    }
                }
            }
        }

        val reportRows = state.workerReport?.workers.orEmpty()
        if (reportRows.isNotEmpty()) {
            item {
                Text(
                    text = stringResource(R.string.wasooli_worker_breakdown_title),
                    style = MaterialTheme.typography.labelLarge,
                    color = MaterialTheme.colorScheme.primary,
                    modifier = Modifier.padding(start = 4.dp),
                )
            }
            items(reportRows, key = { it.workerUserId.orEmpty() }) { row: WasooliWorkerReportRowDto ->
                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.surfaceContainerLow,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(14.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            InitialsAvatar(name = row.workerDisplayName.orEmpty(), size = 36.dp)
                            Text(
                                row.workerDisplayName.orEmpty(),
                                style = MaterialTheme.typography.titleSmall,
                                fontWeight = FontWeight.SemiBold,
                                modifier = Modifier.weight(1f),
                            )
                            CurrencyText(
                                amount = row.cashInHandAsOfNow,
                                style = MaterialTheme.typography.titleSmall,
                                color = MaterialTheme.colorScheme.primary,
                            )
                        }
                        Text(
                            text = "${stringResource(R.string.wasooli_metric_total_recorded)}: ${Formatters.currency(row.totalRecordedCollected)} • " +
                                "${stringResource(R.string.wasooli_metric_verified_deposited)}: ${Formatters.currency(row.verifiedCashDeposited)}",
                            style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                        )
                        Text(
                            text = "${stringResource(R.string.wasooli_metric_pending_deposits)}: ${Formatters.currency(row.pendingDepositAmount)} • " +
                                "${stringResource(R.string.wasooli_metric_shortfall)}: ${Formatters.currency(row.depositShortfallDiscrepancy)}",
                            style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            }
        }

        val targetLedgerWorkerIdForEntries = if (state.canManage) state.ledgerWorkerId ?: state.currentUserId else state.currentUserId
        val entries = state.cashLedger?.takeIf {
            targetLedgerWorkerIdForEntries == null || it.workerUserId == targetLedgerWorkerIdForEntries
        }?.propertyEntries.orEmpty()
        if (entries.isNotEmpty()) {
            item {
                Text(
                    text = stringResource(R.string.wasooli_ledger_entries_title),
                    style = MaterialTheme.typography.labelLarge,
                    color = MaterialTheme.colorScheme.primary,
                    modifier = Modifier.padding(start = 4.dp),
                )
            }
            items(entries, key = { it.id ?: 0L }) { e: WorkerCashLedgerEntryDto ->
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = MaterialTheme.colorScheme.surfaceContainerLow,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(14.dp),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(e.entryType.orEmpty(), style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Medium)
                            Text(
                                "${e.branchName.orEmpty()} • ${
                                    MuhaasibDateFormatters.friendlyDate(
                                        e.entryDate,
                                        locale = locale,
                                        todayLabel = todayLabel,
                                        yesterdayLabel = yesterdayLabel,
                                    )
                                }",
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        Column(horizontalAlignment = Alignment.End) {
                            val debit = e.debit ?: BigDecimal.ZERO
                            val credit = e.credit ?: BigDecimal.ZERO
                            val deltaText = if (debit > BigDecimal.ZERO) {
                                "+${Formatters.currency(debit)}"
                            } else {
                                "-${Formatters.currency(credit)}"
                            }
                            Text(
                                deltaText,
                                style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                                fontWeight = FontWeight.SemiBold,
                            )
                            Text(
                                Formatters.currency(e.runningBalance),
                                style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun SummaryMetric(label: String, value: String) {
    Column {
        Text(label, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Text(value, style = MaterialTheme.typography.bodyMedium.withTabularNumerals(), fontWeight = FontWeight.SemiBold)
    }
}
