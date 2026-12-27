package com.muhaasib.app.ui.approvals

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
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
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.ApprovalDecisions
import com.muhaasib.app.data.repository.ApprovalOperationTypes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.FilterSheet
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.util.Locale

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun ApprovalsFilterSheet(
    activeBranchCode: String?,
    branchScoped: Boolean,
    selectedOperationType: String?,
    onSetBranchScoped: (Boolean) -> Unit,
    onSelectOperationType: (String?) -> Unit,
    onDismiss: () -> Unit,
) {
    FilterSheet(
        title = stringResource(R.string.action_filter),
        onDismiss = onDismiss,
        resetLabel = stringResource(R.string.action_clear),
        onReset = {
            onSetBranchScoped(false)
            onSelectOperationType(null)
        },
        applyLabel = stringResource(R.string.action_close),
        onApply = onDismiss,
        scrollable = true,
    ) {
        if (activeBranchCode != null) {
            Text(
                text = stringResource(R.string.approvals_label_branch),
                style = MaterialTheme.typography.labelLarge,
                color = MaterialTheme.colorScheme.primary,
            )
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FilterChip(
                    selected = !branchScoped,
                    onClick = { onSetBranchScoped(false) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(stringResource(R.string.approvals_branch_filter_all)) },
                )
                FilterChip(
                    selected = branchScoped,
                    onClick = { onSetBranchScoped(true) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(stringResource(R.string.approvals_branch_filter_active, activeBranchCode)) },
                )
            }
        }

        Text(
            text = stringResource(R.string.approvals_op_filter_all),
            style = MaterialTheme.typography.labelLarge,
            color = MaterialTheme.colorScheme.primary,
        )
        FlowRow(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            FilterChip(
                selected = selectedOperationType == null,
                onClick = { onSelectOperationType(null) },
                shape = MuhaasibShapeTokens.Pill,
                label = { Text(stringResource(R.string.approvals_op_filter_all)) },
            )
            ApprovalOperationTypes.filterable.forEach { opType ->
                FilterChip(
                    selected = selectedOperationType == opType,
                    onClick = { onSelectOperationType(opType) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(localizedOperationType(opType)) },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun ApprovalDetailSheet(
    item: ApprovalRequestDto,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    isLoadingDetail: Boolean,
    detailReloadRequired: Boolean,
    isBusy: Boolean,
    actionError: ApiError?,
    onDismissActionError: () -> Unit,
    onRetryDetailReload: () -> Unit,
    onApprove: (String?) -> Unit,
    onReject: (String?) -> Unit,
    onDismiss: () -> Unit,
) {
    val isPending = item.decision == ApprovalDecisions.PENDING
    val actionsBlocked = isBusy || isLoadingDetail || detailReloadRequired
    var note by remember(item.id) { mutableStateOf("") }
    val sheetState = rememberGuardedModalSheetState(isBusy = isBusy)

    ModalBottomSheet(
        onDismissRequest = { if (!isBusy) onDismiss() },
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
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = localizedOperationType(item.operationType),
                    style = MaterialTheme.typography.titleLarge,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier.weight(1f),
                )
                DecisionBadge(decision = item.decision)
            }

            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {

            if (isLoadingDetail) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    MuhaasibLoadingIndicator(size = 18.dp)
                    Text(
                        text = stringResource(R.string.approvals_loading_detail),
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            }

            if (actionError != null) {
                ApiErrorBanner(
                    error = actionError,
                    actionLabel = if (detailReloadRequired && !isLoadingDetail) {
                        stringResource(R.string.action_retry)
                    } else {
                        null
                    },
                    onAction = if (detailReloadRequired && !isLoadingDetail) onRetryDetailReload else null,
                    onDismiss = onDismissActionError,
                    screenContext = "Approval Detail",
                )
            } else if (detailReloadRequired && !isLoadingDetail) {
                OutlinedButton(
                    onClick = onRetryDetailReload,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.action_retry))
                }
            }

            Surface(
                shape = MaterialTheme.shapes.large,
                color = MaterialTheme.colorScheme.surfaceContainer,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(
                    modifier = Modifier.padding(14.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    ApprovalDetailRow(
                        label = stringResource(R.string.approvals_label_requester),
                        value = item.requesterDisplayName?.takeIf { it.isNotBlank() }
                            ?: item.requesterUserId.orEmpty(),
                    )
                    if (!item.requesterDeviceId.isNullOrBlank()) {
                        ApprovalDetailRow(
                            label = stringResource(R.string.approvals_label_device),
                            value = item.requesterDeviceId,
                        )
                    }
                    formatBranchLabel(item)?.let { branchLabel ->
                        ApprovalDetailRow(
                            label = stringResource(R.string.approvals_label_branch),
                            value = branchLabel,
                        )
                    }
                    item.requestedAt?.let { requestedAt ->
                        ApprovalDetailRow(
                            label = stringResource(R.string.approvals_label_requested_at),
                            value = MuhaasibDateFormatters.friendlyDateTime(
                                isoTimestamp = requestedAt.toString(),
                                locale = locale,
                                todayLabel = todayLabel,
                                yesterdayLabel = yesterdayLabel,
                            ),
                        )
                    }
                    if (!item.entityType.isNullOrBlank()) {
                        val entityValue = listOfNotNull(item.entityType, item.entityId?.takeIf { it.isNotBlank() })
                            .joinToString(" • ")
                        ApprovalDetailRow(
                            label = stringResource(R.string.approvals_label_entity),
                            value = entityValue,
                        )
                    }
                    if (item.requestedValue != null) {
                        ApprovalDetailRow(
                            label = stringResource(R.string.approvals_label_amount),
                            value = Formatters.currency(item.requestedValue),
                            tabular = true,
                        )
                    }
                    if (item.baselineValue != null) {
                        ApprovalDetailRow(
                            label = stringResource(R.string.approvals_label_baseline),
                            value = Formatters.currency(item.baselineValue),
                            tabular = true,
                        )
                    }
                    if (!item.requestReason.isNullOrBlank()) {
                        ApprovalDetailRow(
                            label = stringResource(R.string.approvals_label_reason),
                            value = item.requestReason,
                        )
                    }
                }
            }

            if (item.operationType == ApprovalOperationTypes.PRICE_SUGGESTION) {
                val terms = remember(item.metadataJson) { parsePriceSuggestionTerms(item.metadataJson) }
                if (terms != null) {
                    Surface(
                        shape = MaterialTheme.shapes.large,
                        color = MaterialTheme.colorScheme.surfaceContainer,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier.padding(14.dp),
                            verticalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            if (terms.sellPrice != null) {
                                ApprovalDetailRow(
                                    label = stringResource(R.string.approvals_tier_label_sell),
                                    value = Formatters.currency(terms.sellPrice),
                                    tabular = true,
                                )
                            }
                            if (terms.wholesalePrice != null) {
                                ApprovalDetailRow(
                                    label = stringResource(R.string.approvals_tier_label_wholesale),
                                    value = Formatters.currency(terms.wholesalePrice),
                                    tabular = true,
                                )
                            }
                            if (terms.minimumSellingPrice != null) {
                                ApprovalDetailRow(
                                    label = stringResource(R.string.approvals_tier_label_msp),
                                    value = Formatters.currency(terms.minimumSellingPrice),
                                    tabular = true,
                                )
                            }
                        }
                    }
                }
            }

            val isUdhaariApproval = item.operationType == ApprovalOperationTypes.MANUAL_UDHAARI_THRESHOLD ||
                (item.operationType == ApprovalOperationTypes.CREDIT_LIMIT_BREACH &&
                    item.entityType.equals("CustomerUdhaari", ignoreCase = true))
            if (isUdhaariApproval) {
                val uTerms = remember(item.metadataJson) { parseManualUdhaariTerms(item.metadataJson) }
                if (uTerms != null) {
                    val typeLabel = if (uTerms.udhaariType == "CashGiven") {
                        stringResource(R.string.udhaari_type_cash_given)
                    } else {
                        stringResource(R.string.udhaari_type_unitemized)
                    }
                    Surface(
                        shape = MaterialTheme.shapes.large,
                        color = MaterialTheme.colorScheme.surfaceContainer,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier.padding(14.dp),
                            verticalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            ApprovalDetailRow(
                                label = stringResource(R.string.udhaari_customer_label),
                                value = buildString {
                                    append(uTerms.customerName.orEmpty().ifBlank { "-" })
                                    if (uTerms.isNewCustomer) {
                                        append(" (")
                                        append(stringResource(R.string.udhaari_new_customer_badge))
                                        append(")")
                                    }
                                },
                            )
                            if (!uTerms.newCustomerPhone.isNullOrBlank()) {
                                ApprovalDetailRow(
                                    label = stringResource(R.string.udhaari_phone_label),
                                    value = uTerms.newCustomerPhone,
                                )
                            }
                            ApprovalDetailRow(
                                label = stringResource(R.string.udhaari_type_label),
                                value = typeLabel,
                            )
                            if (uTerms.amount != null) {
                                ApprovalDetailRow(
                                    label = stringResource(R.string.udhaari_amount_label),
                                    value = Formatters.currency(uTerms.amount),
                                    tabular = true,
                                )
                            }
                            if (!uTerms.entryDate.isNullOrBlank()) {
                                ApprovalDetailRow(
                                    label = stringResource(R.string.udhaari_entry_date_label),
                                    value = MuhaasibDateFormatters.friendlyDate(
                                        isoDate = uTerms.entryDate,
                                        locale = locale,
                                        todayLabel = todayLabel,
                                        yesterdayLabel = yesterdayLabel,
                                    ),
                                )
                            }
                            if (!uTerms.dueDate.isNullOrBlank()) {
                                ApprovalDetailRow(
                                    label = stringResource(R.string.udhaari_due_date_label),
                                    value = MuhaasibDateFormatters.friendlyDate(
                                        isoDate = uTerms.dueDate,
                                        locale = locale,
                                        todayLabel = todayLabel,
                                        yesterdayLabel = yesterdayLabel,
                                    ),
                                )
                            }
                            if (!uTerms.paymentAccountName.isNullOrBlank()) {
                                ApprovalDetailRow(
                                    label = stringResource(R.string.udhaari_account_label),
                                    value = "${uTerms.paymentMode.orEmpty()} • ${uTerms.paymentAccountName}",
                                )
                            }
                            if (!uTerms.notes.isNullOrBlank()) {
                                ApprovalDetailRow(
                                    label = stringResource(R.string.udhaari_notes_label),
                                    value = uTerms.notes,
                                )
                            }
                        }
                    }
                }
            }

            val metadataEntries = remember(item.metadataJson) { parseMetadataEntries(item.metadataJson) }
            if (metadataEntries.isNotEmpty()) {
                Text(
                    text = stringResource(R.string.approvals_label_metadata),
                    style = MaterialTheme.typography.labelLarge,
                    fontWeight = FontWeight.SemiBold,
                    color = MaterialTheme.colorScheme.primary,
                )
                Surface(
                    color = MaterialTheme.colorScheme.surfaceContainerHigh,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(12.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        metadataEntries.forEach { (key, value) ->
                            Text(
                                text = "$key: $value",
                                style = MaterialTheme.typography.bodySmall,
                                fontFamily = FontFamily.Monospace,
                            )
                        }
                    }
                }
            } else if (!item.metadataJson.isNullOrBlank()) {
                Text(
                    text = stringResource(R.string.approvals_label_metadata),
                    style = MaterialTheme.typography.labelLarge,
                    fontWeight = FontWeight.SemiBold,
                    color = MaterialTheme.colorScheme.primary,
                )
                Surface(
                    color = MaterialTheme.colorScheme.surfaceContainerHigh,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text(
                        text = item.metadataJson,
                        style = MaterialTheme.typography.bodySmall,
                        fontFamily = FontFamily.Monospace,
                        modifier = Modifier.padding(12.dp),
                    )
                }
            }

            if (!isPending) {
                HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f))
                if (!item.approverDisplayName.isNullOrBlank() || !item.approverUserId.isNullOrBlank()) {
                    ApprovalDetailRow(
                        label = stringResource(R.string.approvals_label_decided_by),
                        value = item.approverDisplayName?.takeIf { it.isNotBlank() }
                            ?: item.approverUserId.orEmpty(),
                    )
                }
                item.decidedAt?.let { decidedAt ->
                    ApprovalDetailRow(
                        label = stringResource(R.string.approvals_label_decided_at),
                        value = MuhaasibDateFormatters.friendlyDateTime(
                            isoTimestamp = decidedAt.toString(),
                            locale = locale,
                            todayLabel = todayLabel,
                            yesterdayLabel = yesterdayLabel,
                        ),
                    )
                }
                if (!item.decisionComment.isNullOrBlank()) {
                    ApprovalDetailRow(
                        label = stringResource(R.string.approvals_label_owner_note),
                        value = item.decisionComment,
                    )
                }
            } else {
                HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f))
                OutlinedTextField(
                    value = note,
                    onValueChange = { note = it },
                    label = { Text(stringResource(R.string.approvals_note_field_label)) },
                    placeholder = { Text(stringResource(R.string.approvals_note_field_hint)) },
                    enabled = !actionsBlocked,
                    maxLines = 3,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            }

            if (!isPending) {
                TextButton(
                    onClick = onDismiss,
                    enabled = !isBusy,
                    modifier = Modifier.align(Alignment.End),
                ) {
                    Text(stringResource(R.string.action_close))
                }
            } else {
                HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f))
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    TextButton(
                        onClick = onDismiss,
                        enabled = !isBusy,
                    ) {
                        Text(stringResource(R.string.action_close))
                    }
                    OutlinedButton(
                        onClick = { onReject(note) },
                        enabled = !actionsBlocked,
                        shape = MuhaasibShapeTokens.Pill,
                        colors = ButtonDefaults.outlinedButtonColors(
                            contentColor = MaterialTheme.colorScheme.error,
                        ),
                        modifier = Modifier
                            .weight(1f)
                            .heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.approvals_action_reject), maxLines = 1, softWrap = false)
                    }
                    Button(
                        onClick = { onApprove(note) },
                        enabled = !actionsBlocked,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier
                            .weight(1f)
                            .heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.approvals_action_approve), maxLines = 1, softWrap = false)
                    }
                }
            }
        }
    }
}

@Composable
private fun ApprovalDetailRow(
    label: String,
    value: String,
    tabular: Boolean = false,
) {
    Column(verticalArrangement = Arrangement.spacedBy(1.dp)) {
        Text(
            text = label,
            style = MaterialTheme.typography.labelSmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Text(
            text = value,
            style = if (tabular) {
                MaterialTheme.typography.bodyMedium.withTabularNumerals()
            } else {
                MaterialTheme.typography.bodyMedium
            },
            fontWeight = if (tabular) FontWeight.SemiBold else FontWeight.Normal,
        )
    }
}
