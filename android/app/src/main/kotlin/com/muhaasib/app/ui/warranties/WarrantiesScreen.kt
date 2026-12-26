package com.muhaasib.app.ui.warranties

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.FilterList
import androidx.compose.material.icons.filled.QrCode2
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.Badge
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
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
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.WarrantyRegistrationDto
import com.muhaasib.app.data.repository.SerialRegistrationStatuses
import com.muhaasib.app.data.repository.WarrantyStatuses
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.SkeletonListPlaceholder
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.util.Locale

@Composable
internal fun serialStatusLabel(status: String?): String = when (status) {
    SerialRegistrationStatuses.AWAITING_REGISTRATION -> stringResource(R.string.warranties_serial_awaiting)
    SerialRegistrationStatuses.REGISTERED -> stringResource(R.string.warranties_serial_registered)
    SerialRegistrationStatuses.NOT_REQUIRED -> stringResource(R.string.warranties_serial_not_required)
    SerialRegistrationStatuses.VOIDED -> stringResource(R.string.warranties_status_voided)
    else -> status.orEmpty()
}

@Composable
internal fun warrantyStatusLabel(status: String?): String = when (status) {
    WarrantyStatuses.PENDING_SERIAL -> stringResource(R.string.warranties_status_pending_serial)
    WarrantyStatuses.PENDING_ACTIVATION -> stringResource(R.string.warranties_status_pending_activation)
    WarrantyStatuses.ACTIVE -> stringResource(R.string.warranties_status_active)
    WarrantyStatuses.NOT_APPLICABLE -> stringResource(R.string.warranties_status_not_applicable)
    WarrantyStatuses.VOIDED -> stringResource(R.string.warranties_status_voided)
    else -> status.orEmpty()
}

internal fun warrantyStatusTone(status: String?): StatusTone = when (status) {
    WarrantyStatuses.ACTIVE -> StatusTone.SUCCESS
    WarrantyStatuses.PENDING_SERIAL -> StatusTone.WARNING
    WarrantyStatuses.PENDING_ACTIVATION -> StatusTone.INFO
    WarrantyStatuses.VOIDED -> StatusTone.ERROR
    else -> StatusTone.NEUTRAL
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun WarrantiesScreen(
    state: WarrantiesUiState,
    onSelectTab: (WarrantiesTab) -> Unit,
    onSetBranchScoped: (Boolean) -> Unit,
    onSearchQueryChanged: (String) -> Unit,
    onApplySearch: () -> Unit,
    onSelectSerialStatus: (String?) -> Unit,
    onSelectWarrantyStatus: (String?) -> Unit,
    onRefresh: () -> Unit,
    onLoadMore: () -> Unit,
    onOpenDetail: (WarrantyRegistrationDto) -> Unit,
    onCloseDetail: () -> Unit,
    onOpenAttachSerial: (WarrantyRegistrationDto) -> Unit,
    onUpdateAttachSerial: (String?, Boolean?) -> Unit,
    onDismissAttachSerial: () -> Unit,
    onDiscardAttachRetry: () -> Unit,
    onSubmitAttachSerial: () -> Unit,
    onOpenActivateWarranty: (WarrantyRegistrationDto) -> Unit,
    onUpdateActivateWarranty: (String) -> Unit,
    onDismissActivateWarranty: () -> Unit,
    onDiscardActivateRetry: () -> Unit,
    onSubmitActivateWarranty: () -> Unit,
    onDismissListError: () -> Unit,
    onDismissDetailError: () -> Unit,
    onDismissActionError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    var showFilterSheet by remember { mutableStateOf(false) }
    val activeLocale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)

    val activeFilterCount = (if (state.canViewAllBranches && !state.branchScoped) 1 else 0) +
        (if (state.activeTab == WarrantiesTab.ALL && state.selectedWarrantyStatus != null) 1 else 0) +
        (if (state.activeTab == WarrantiesTab.ALL && state.selectedSerialStatus != null) 1 else 0)

    Column(
        modifier = modifier
            .fillMaxSize()
            .padding(horizontal = 16.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        // Segmented tabs + refresh action
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            val missingLabel = if (state.missingSerialsTotalCount != null) {
                stringResource(R.string.warranties_tab_missing_count, state.missingSerialsTotalCount)
            } else {
                stringResource(R.string.warranties_tab_missing)
            }
            SingleChoiceSegmentedButtonRow(modifier = Modifier.weight(1f)) {
                SegmentedButton(
                    selected = state.activeTab == WarrantiesTab.MISSING_SERIALS,
                    onClick = { onSelectTab(WarrantiesTab.MISSING_SERIALS) },
                    shape = SegmentedButtonDefaults.itemShape(index = 0, count = 2),
                ) {
                    Text(missingLabel, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                SegmentedButton(
                    selected = state.activeTab == WarrantiesTab.ALL,
                    onClick = { onSelectTab(WarrantiesTab.ALL) },
                    shape = SegmentedButtonDefaults.itemShape(index = 1, count = 2),
                ) {
                    Text(
                        stringResource(R.string.warranties_tab_all),
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
            }
            IconButton(
                onClick = onRefresh,
                enabled = !state.isLoading,
                modifier = Modifier.size(48.dp),
            ) {
                if (state.isLoading) {
                    MuhaasibLoadingIndicator(size = 20.dp)
                } else {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }
        }

        // Pill search bar + filter sheet trigger
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            OutlinedTextField(
                value = state.searchQuery,
                onValueChange = onSearchQueryChanged,
                placeholder = {
                    Text(
                        text = stringResource(R.string.warranties_search_hint),
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                },
                leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                trailingIcon = {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        if (state.searchQuery.isNotEmpty()) {
                            IconButton(
                                onClick = {
                                    onSearchQueryChanged("")
                                    onApplySearch()
                                },
                                modifier = Modifier.size(40.dp),
                            ) {
                                Icon(
                                    Icons.Default.Close,
                                    contentDescription = stringResource(R.string.action_clear),
                                    modifier = Modifier.size(18.dp),
                                )
                            }
                        }
                        IconButton(
                            onClick = onApplySearch,
                            enabled = !state.isLoading,
                            modifier = Modifier.size(40.dp),
                        ) {
                            Icon(
                                Icons.Default.Search,
                                contentDescription = stringResource(R.string.warranties_search_button),
                                modifier = Modifier.size(18.dp),
                            )
                        }
                    }
                },
                singleLine = true,
                shape = MuhaasibShapeTokens.Pill,
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                keyboardActions = KeyboardActions(onSearch = { onApplySearch() }),
                modifier = Modifier.weight(1f),
            )
            if (state.canViewAllBranches || state.activeTab == WarrantiesTab.ALL) {
                Surface(
                    shape = MuhaasibShapeTokens.Pill,
                    color = if (activeFilterCount > 0) {
                        MaterialTheme.colorScheme.primaryContainer
                    } else {
                        MaterialTheme.colorScheme.surfaceContainerHigh
                    },
                    modifier = Modifier.size(48.dp),
                ) {
                    IconButton(onClick = { showFilterSheet = true }) {
                        Box(contentAlignment = Alignment.Center) {
                            Icon(
                                imageVector = Icons.Default.FilterList,
                                contentDescription = stringResource(R.string.action_filter),
                                tint = if (activeFilterCount > 0) {
                                    MaterialTheme.colorScheme.onPrimaryContainer
                                } else {
                                    MaterialTheme.colorScheme.onSurfaceVariant
                                },
                            )
                            if (activeFilterCount > 0) {
                                Badge(modifier = Modifier.align(Alignment.TopEnd)) {
                                    Text(activeFilterCount.toString())
                                }
                            }
                        }
                    }
                }
            }
        }

        if (state.listError != null) {
            ApiErrorBanner(
                error = state.listError,
                onDismiss = onDismissListError,
                actionLabel = stringResource(R.string.action_retry),
                onAction = onRefresh,
                screenContext = "Warranties & Serials",
            )
        }

        if (state.actionError != null && state.attachSerialDraft == null && state.activateWarrantyDraft == null) {
            ApiErrorBanner(
                error = state.actionError,
                onDismiss = onDismissActionError,
                screenContext = "Warranties & Serials",
            )
        }

        PullToRefreshBox(
            isRefreshing = state.isLoading && state.items.isNotEmpty(),
            onRefresh = onRefresh,
            modifier = Modifier
                .fillMaxWidth()
                .weight(1f),
        ) {
            when {
                state.isLoading && state.items.isEmpty() -> SkeletonListPlaceholder(rowCount = 5)
                state.items.isEmpty() -> Box(
                    modifier = Modifier.fillMaxSize(),
                    contentAlignment = Alignment.Center,
                ) {
                    EmptyState(
                        illustrationRes = if (state.activeTab == WarrantiesTab.MISSING_SERIALS) {
                            R.drawable.ic_empty_sync_done
                        } else {
                            R.drawable.ic_empty_search
                        },
                        title = stringResource(
                            if (state.activeTab == WarrantiesTab.MISSING_SERIALS) {
                                R.string.warranties_empty_missing
                            } else {
                                R.string.warranties_empty_all
                            },
                        ),
                        message = stringResource(R.string.warranties_empty_subtitle),
                        actionLabel = stringResource(R.string.action_refresh),
                        onAction = onRefresh,
                    )
                }
                else -> LazyColumn(
                    modifier = Modifier.fillMaxSize(),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                    contentPadding = PaddingValues(bottom = 24.dp),
                ) {
                    items(state.items, key = { it.id ?: "${it.saleItemId}_${it.unitIndex}" }) { item ->
                        WarrantyCard(
                            item = item,
                            locale = activeLocale,
                            todayLabel = todayLabel,
                            yesterdayLabel = yesterdayLabel,
                            canManageInventory = state.canManageInventory,
                            onClick = { onOpenDetail(item) },
                            onAttachSerial = { onOpenAttachSerial(item) },
                        )
                    }
                    if (state.hasMore) {
                        item(key = "load-more") {
                            Box(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(vertical = 8.dp),
                                contentAlignment = Alignment.Center,
                            ) {
                                if (state.isLoadingMore) {
                                    MuhaasibLoadingIndicator(size = 24.dp)
                                } else {
                                    OutlinedButton(
                                        onClick = onLoadMore,
                                        shape = MuhaasibShapeTokens.Pill,
                                        modifier = Modifier.heightIn(min = 48.dp),
                                    ) {
                                        Text(stringResource(R.string.warranties_load_more))
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    if (showFilterSheet) {
        WarrantiesFilterSheet(
            activeTab = state.activeTab,
            canViewAllBranches = state.canViewAllBranches,
            activeBranchName = state.activeBranchName,
            branchScoped = state.branchScoped,
            selectedWarrantyStatus = state.selectedWarrantyStatus,
            selectedSerialStatus = state.selectedSerialStatus,
            onSetBranchScoped = onSetBranchScoped,
            onSelectWarrantyStatus = onSelectWarrantyStatus,
            onSelectSerialStatus = onSelectSerialStatus,
            onDismiss = { showFilterSheet = false },
        )
    }

    val selected = state.selectedWarranty
    if (selected != null) {
        WarrantyDetailSheet(
            item = selected,
            locale = activeLocale,
            todayLabel = todayLabel,
            yesterdayLabel = yesterdayLabel,
            isLoading = state.isDetailLoading,
            detailError = state.detailError,
            canManageInventory = state.canManageInventory,
            onDismissError = onDismissDetailError,
            onDismiss = onCloseDetail,
            onAttachSerial = { onOpenAttachSerial(selected) },
            onActivateWarranty = { onOpenActivateWarranty(selected) },
        )
    }

    val attachDraft = state.attachSerialDraft
    if (attachDraft != null) {
        AttachSerialSheet(
            draft = attachDraft,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onUpdateSerial = { onUpdateAttachSerial(it, null) },
            onUpdateActivate = { onUpdateAttachSerial(null, it) },
            onDismissError = onDismissActionError,
            onDiscardRetry = onDiscardAttachRetry,
            onSubmit = onSubmitAttachSerial,
            onDismiss = onDismissAttachSerial,
        )
    }

    val activateDraft = state.activateWarrantyDraft
    if (activateDraft != null) {
        ActivateWarrantySheet(
            draft = activateDraft,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onUpdateMonths = onUpdateActivateWarranty,
            onDismissError = onDismissActionError,
            onDiscardRetry = onDiscardActivateRetry,
            onSubmit = onSubmitActivateWarranty,
            onDismiss = onDismissActivateWarranty,
        )
    }
}

@Composable
private fun WarrantyCard(
    item: WarrantyRegistrationDto,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    canManageInventory: Boolean,
    onClick: () -> Unit,
    onAttachSerial: () -> Unit,
) {
    val needsSerial = item.serialStatus == SerialRegistrationStatuses.AWAITING_REGISTRATION ||
        (item.serialStatus != SerialRegistrationStatuses.VOIDED &&
            item.warrantyStatus == WarrantyStatuses.PENDING_SERIAL &&
            item.serialNumber.isNullOrBlank())
    Surface(
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.surfaceContainerLow,
        modifier = Modifier
            .fillMaxWidth()
            .clip(MaterialTheme.shapes.large)
            .clickable(onClick = onClick),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = item.productName.orEmpty(),
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f),
                )
                Spacer(Modifier.width(8.dp))
                StatusPill(
                    text = warrantyStatusLabel(item.warrantyStatus),
                    tone = warrantyStatusTone(item.warrantyStatus),
                    showDot = needsSerial,
                )
            }
            Text(
                text = stringResource(
                    R.string.warranties_invoice_unit,
                    item.invoiceNumber.orEmpty(),
                    item.unitIndex ?: 1,
                    item.branchName.orEmpty(),
                ),
                style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            if (!item.customerName.isNullOrBlank()) {
                Text(
                    text = stringResource(R.string.warranties_customer_label, item.customerName),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (!item.serialNumber.isNullOrBlank()) {
                    Text(
                        text = stringResource(R.string.warranties_serial_value, item.serialNumber),
                        style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                        color = MaterialTheme.colorScheme.onSurface,
                        modifier = Modifier.weight(1f),
                    )
                } else {
                    StatusPill(
                        text = serialStatusLabel(item.serialStatus),
                        tone = if (needsSerial) StatusTone.WARNING else StatusTone.NEUTRAL,
                    )
                }
                if (canManageInventory && needsSerial) {
                    Spacer(Modifier.width(8.dp))
                    FilledTonalButton(
                        onClick = onAttachSerial,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Icon(
                            imageVector = Icons.Default.QrCode2,
                            contentDescription = null,
                            modifier = Modifier.size(16.dp),
                        )
                        Spacer(Modifier.width(6.dp))
                        Text(
                            stringResource(R.string.warranties_action_attach_serial),
                            maxLines = 1,
                            softWrap = false,
                        )
                    }
                }
            }
            if (!item.warrantyStartDate.isNullOrBlank() && !item.warrantyEndDate.isNullOrBlank()) {
                val startText = MuhaasibDateFormatters.friendlyDate(
                    isoDate = item.warrantyStartDate,
                    locale = locale,
                    todayLabel = todayLabel,
                    yesterdayLabel = yesterdayLabel,
                )
                val endText = MuhaasibDateFormatters.friendlyDate(
                    isoDate = item.warrantyEndDate,
                    locale = locale,
                    todayLabel = todayLabel,
                    yesterdayLabel = yesterdayLabel,
                )
                Text(
                    text = stringResource(R.string.warranties_period_value, startText, endText),
                    style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
    }
}
