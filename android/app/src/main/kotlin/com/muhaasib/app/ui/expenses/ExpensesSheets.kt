package com.muhaasib.app.ui.expenses

import android.content.Context
import android.net.Uri
import android.provider.OpenableColumns
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.AttachFile
import androidx.compose.material.icons.filled.CameraAlt
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Receipt
import androidx.compose.material3.Button
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExposedDropdownMenu
import androidx.compose.material3.ExposedDropdownMenuAnchorType
import androidx.compose.material3.ExposedDropdownMenuBox
import androidx.compose.material3.ExposedDropdownMenuDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.core.content.FileProvider
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.DocumentAttachmentDto
import com.muhaasib.app.api.generated.models.ExpenseCategoryDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.ExpenseAttachmentValidator
import com.muhaasib.app.data.repository.ExpenseDto
import com.muhaasib.app.data.repository.ExpensePaymentModes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.FilterSheet
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.InputStream
import java.util.Locale
import java.util.UUID

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun ExpensesFilterSheet(
    branchScoped: Boolean,
    activeBranchName: String?,
    selectedCategory: String?,
    categories: List<ExpenseCategoryDto>,
    showCategories: Boolean,
    onSetBranchScoped: (Boolean) -> Unit,
    onSelectCategory: (String?) -> Unit,
    onDismiss: () -> Unit,
) {
    FilterSheet(
        title = stringResource(R.string.action_filter),
        onDismiss = onDismiss,
        resetLabel = stringResource(R.string.action_clear),
        onReset = {
            onSetBranchScoped(true)
            onSelectCategory(null)
        },
        applyLabel = stringResource(R.string.action_close),
        onApply = onDismiss,
        scrollable = true,
    ) {
        Text(
            text = stringResource(R.string.expenses_branch_all),
            style = MaterialTheme.typography.labelLarge,
            color = MaterialTheme.colorScheme.primary,
        )
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            FilterChip(
                selected = branchScoped,
                onClick = { onSetBranchScoped(true) },
                shape = MuhaasibShapeTokens.Pill,
                label = {
                    Text(
                        if (!activeBranchName.isNullOrBlank()) {
                            stringResource(R.string.expenses_branch_active, activeBranchName)
                        } else {
                            stringResource(R.string.expenses_branch_all)
                        },
                    )
                },
            )
            FilterChip(
                selected = !branchScoped,
                onClick = { onSetBranchScoped(false) },
                shape = MuhaasibShapeTokens.Pill,
                label = { Text(stringResource(R.string.expenses_branch_all)) },
            )
        }

        if (showCategories && categories.isNotEmpty()) {
            Text(
                text = stringResource(R.string.expenses_field_category),
                style = MaterialTheme.typography.labelLarge,
                color = MaterialTheme.colorScheme.primary,
            )
            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                FilterChip(
                    selected = selectedCategory == null,
                    onClick = { onSelectCategory(null) },
                    shape = MuhaasibShapeTokens.Pill,
                    label = { Text(stringResource(R.string.expenses_category_all)) },
                )
                categories.forEach { cat ->
                    val catName = cat.name?.takeIf { it.isNotBlank() } ?: return@forEach
                    FilterChip(
                        selected = selectedCategory == catName,
                        onClick = { onSelectCategory(catName) },
                        shape = MuhaasibShapeTokens.Pill,
                        label = { Text(catName) },
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun QuickExpenseSheet(
    draft: QuickExpenseDraft,
    categories: List<ExpenseCategoryDto>,
    compatibleAccounts: List<FinancialAccountDto>,
    isSubmitting: Boolean,
    actionError: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onDescriptionChanged: (String) -> Unit,
    onAmountChanged: (String) -> Unit,
    onCategoryChanged: (String?, String) -> Unit,
    onDateChanged: (String) -> Unit,
    onPaymentModeChanged: (String) -> Unit,
    onPaymentAccountChanged: (String?) -> Unit,
    onNotesChanged: (String) -> Unit,
    onApprovalReasonChanged: (String) -> Unit,
    onCapturePhoto: () -> Unit,
    onPickFile: () -> Unit,
    onClearAttachment: () -> Unit,
    onSubmit: () -> Unit,
    onRequestApproval: () -> Unit,
    onDiscardUnresolved: () -> Unit,
) {
    var categoryExpanded by remember { mutableStateOf(false) }
    var accountExpanded by remember { mutableStateOf(false) }
    val pendingRetryOnly = !draft.createdExpenseIdPendingAttachment.isNullOrBlank()
    val fieldsEditable = !isSubmitting && !pendingRetryOnly && !draft.isOutcomeUnresolved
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
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = stringResource(
                    if (pendingRetryOnly) R.string.expenses_retry_receipt_title else R.string.expenses_add_button,
                ),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )

            if (actionError != null) {
                ApiErrorBanner(
                    error = actionError,
                    onDismiss = onDismissError,
                    screenContext = "Quick Expense Entry",
                )
            }

            if (!draft.approvalRequestId.isNullOrBlank()) {
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = MaterialTheme.colorScheme.secondaryContainer,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(12.dp),
                        verticalArrangement = Arrangement.spacedBy(2.dp),
                    ) {
                        Text(stringResource(R.string.expenses_using_approval_hint), style = MaterialTheme.typography.bodySmall)
                        Text(stringResource(R.string.expenses_approval_amount_locked_hint), style = MaterialTheme.typography.labelSmall)
                    }
                }
            }

            if (draft.isOutcomeUnresolved) {
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = MaterialTheme.colorScheme.errorContainer,
                    contentColor = MaterialTheme.colorScheme.onErrorContainer,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text(
                        text = stringResource(R.string.expenses_unresolved_attempt_hint),
                        style = MaterialTheme.typography.bodySmall,
                        modifier = Modifier.padding(12.dp),
                    )
                }
            }

            if (pendingRetryOnly) {
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = MaterialTheme.colorScheme.tertiaryContainer,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(12.dp),
                        verticalArrangement = Arrangement.spacedBy(2.dp),
                    ) {
                        Text(stringResource(R.string.expenses_created_retry_receipt_hint), style = MaterialTheme.typography.bodySmall)
                        Text(stringResource(R.string.expenses_created_retry_receipt_scope_note), style = MaterialTheme.typography.labelSmall)
                    }
                }
            }

            if (!pendingRetryOnly) {
                ExposedDropdownMenuBox(
                    expanded = categoryExpanded,
                    onExpandedChange = { if (fieldsEditable) categoryExpanded = !categoryExpanded },
                ) {
                    OutlinedTextField(
                        value = draft.categoryName,
                        onValueChange = {},
                        readOnly = true,
                        enabled = fieldsEditable,
                        label = { Text(stringResource(R.string.expenses_field_category)) },
                        trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = categoryExpanded) },
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier
                            .fillMaxWidth()
                            .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable),
                    )
                    ExposedDropdownMenu(
                        expanded = categoryExpanded,
                        onDismissRequest = { categoryExpanded = false },
                    ) {
                        categories.forEach { cat ->
                            val name = cat.name.orEmpty()
                            DropdownMenuItem(
                                text = { Text(name) },
                                onClick = {
                                    onCategoryChanged(cat.id, name)
                                    categoryExpanded = false
                                },
                            )
                        }
                    }
                }

                OutlinedTextField(
                    value = draft.description,
                    onValueChange = onDescriptionChanged,
                    label = { Text(stringResource(R.string.expenses_field_description)) },
                    singleLine = true,
                    enabled = fieldsEditable,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )

                OutlinedTextField(
                    value = draft.amountText,
                    onValueChange = onAmountChanged,
                    label = { Text(stringResource(R.string.expenses_field_amount)) },
                    singleLine = true,
                    enabled = fieldsEditable && !draft.isApprovalLocked,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )

                OutlinedTextField(
                    value = draft.expenseDate,
                    onValueChange = onDateChanged,
                    label = { Text(stringResource(R.string.expenses_field_date)) },
                    singleLine = true,
                    enabled = fieldsEditable,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )

                Text(
                    text = stringResource(R.string.expenses_field_payment_mode),
                    style = MaterialTheme.typography.labelMedium,
                )
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    ExpensePaymentModes.all.forEach { mode ->
                        FilterChip(
                            selected = draft.paymentMode == mode,
                            onClick = { if (fieldsEditable) onPaymentModeChanged(mode) },
                            enabled = fieldsEditable,
                            shape = MuhaasibShapeTokens.Pill,
                            label = { Text(mode) },
                        )
                    }
                }

                ExposedDropdownMenuBox(
                    expanded = accountExpanded,
                    onExpandedChange = { if (fieldsEditable) accountExpanded = !accountExpanded },
                ) {
                    val selectedAccountLabel = compatibleAccounts
                        .firstOrNull { it.id == draft.paymentAccountId }
                        ?.let { "${it.name} (${it.code})" }
                        ?: stringResource(R.string.expenses_account_none)
                    OutlinedTextField(
                        value = selectedAccountLabel,
                        onValueChange = {},
                        readOnly = true,
                        enabled = fieldsEditable,
                        label = { Text(stringResource(R.string.expenses_field_account)) },
                        trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = accountExpanded) },
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier
                            .fillMaxWidth()
                            .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable),
                    )
                    ExposedDropdownMenu(
                        expanded = accountExpanded,
                        onDismissRequest = { accountExpanded = false },
                    ) {
                        DropdownMenuItem(
                            text = { Text(stringResource(R.string.expenses_account_none)) },
                            onClick = {
                                onPaymentAccountChanged(null)
                                accountExpanded = false
                            },
                        )
                        compatibleAccounts.forEach { acct ->
                            DropdownMenuItem(
                                text = { Text("${acct.name} (${acct.code})") },
                                onClick = {
                                    onPaymentAccountChanged(acct.id)
                                    accountExpanded = false
                                },
                            )
                        }
                    }
                }

                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = onNotesChanged,
                    label = { Text(stringResource(R.string.expenses_field_notes)) },
                    enabled = fieldsEditable,
                    maxLines = 3,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }

            HorizontalDivider()
            Text(
                text = stringResource(R.string.expenses_receipt_section),
                style = MaterialTheme.typography.labelMedium,
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                OutlinedButton(
                    onClick = onCapturePhoto,
                    enabled = !isSubmitting && !draft.isOutcomeUnresolved,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier
                        .weight(1f)
                        .heightIn(min = 48.dp),
                ) {
                    Icon(Icons.Default.CameraAlt, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.expenses_take_photo), maxLines = 1, softWrap = false)
                }
                OutlinedButton(
                    onClick = onPickFile,
                    enabled = !isSubmitting && !draft.isOutcomeUnresolved,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier
                        .weight(1f)
                        .heightIn(min = 48.dp),
                ) {
                    Icon(Icons.Default.AttachFile, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.expenses_pick_file), maxLines = 1, softWrap = false)
                }
            }
            val selectedAttachment = draft.attachment
            if (selectedAttachment != null) {
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = MaterialTheme.colorScheme.surfaceContainerHigh,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 12.dp, vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Icon(Icons.Default.Receipt, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(8.dp))
                        Text(
                            text = "${selectedAttachment.fileName} (${formatBytes(selectedAttachment.bytes.size.toLong())})",
                            style = MaterialTheme.typography.bodySmall,
                            modifier = Modifier.weight(1f),
                        )
                        if (!pendingRetryOnly && !draft.isOutcomeUnresolved) {
                            IconButton(
                                onClick = onClearAttachment,
                                enabled = !isSubmitting,
                                modifier = Modifier.size(48.dp),
                            ) {
                                Icon(Icons.Default.Close, contentDescription = stringResource(R.string.action_close))
                            }
                        }
                    }
                }
            }

            if (!draft.approvalRequiredMessage.isNullOrBlank()) {
                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.tertiaryContainer,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(14.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Text(
                            text = stringResource(R.string.expenses_approval_required_title),
                            style = MaterialTheme.typography.labelLarge,
                            fontWeight = FontWeight.Bold,
                        )
                        Text(text = draft.approvalRequiredMessage, style = MaterialTheme.typography.bodySmall)
                        if (draft.attachment != null) {
                            Text(
                                text = stringResource(R.string.expenses_approval_receipt_local_note),
                                style = MaterialTheme.typography.labelSmall,
                            )
                        }
                        OutlinedTextField(
                            value = draft.approvalReason,
                            onValueChange = onApprovalReasonChanged,
                            label = { Text(stringResource(R.string.expenses_approval_reason_label)) },
                            enabled = !isSubmitting,
                            shape = MaterialTheme.shapes.medium,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        Button(
                            onClick = onRequestApproval,
                            enabled = !isSubmitting,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 48.dp),
                        ) {
                            Text(stringResource(R.string.expenses_request_approval_button))
                        }
                    }
                }
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (draft.isOutcomeUnresolved) {
                    TextButton(onClick = onDiscardUnresolved, enabled = !isSubmitting) {
                        Text(stringResource(R.string.expenses_discard_attempt_button))
                    }
                }
                TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                    Text(
                        stringResource(
                            if (pendingRetryOnly || draft.isOutcomeUnresolved) R.string.action_close
                            else R.string.action_cancel,
                        ),
                    )
                }
                Button(
                    onClick = onSubmit,
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(
                        when {
                            isSubmitting -> stringResource(R.string.action_saving)
                            pendingRetryOnly -> stringResource(R.string.expenses_retry_upload_button)
                            draft.isOutcomeUnresolved -> stringResource(R.string.expenses_retry_save_button)
                            else -> stringResource(R.string.action_save)
                        },
                        maxLines = 1,
                        softWrap = false,
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun ExpenseDetailSheet(
    expense: ExpenseDto,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    attachments: List<DocumentAttachmentDto>,
    paymentAccounts: List<FinancialAccountDto>,
    isLoadingAttachments: Boolean,
    isUploading: Boolean,
    attachmentError: ApiError?,
    hasPendingRetry: Boolean,
    onDismissAttachmentError: () -> Unit,
    onRetryUpload: () -> Unit,
    onCapturePhoto: () -> Unit,
    onPickFile: () -> Unit,
    onClose: () -> Unit,
) {
    val accountName = paymentAccounts.firstOrNull { it.id == expense.paymentAccountId }
        ?.let { "${it.name} (${it.code})" }
    val sheetState = rememberGuardedModalSheetState(isBusy = isUploading)

    ModalBottomSheet(
        onDismissRequest = { if (!isUploading) onClose() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = expense.description.ifBlank { expense.category },
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            CurrencyText(
                amount = expense.amount,
                style = MaterialTheme.typography.headlineMedium,
                color = MaterialTheme.colorScheme.primary,
            )
            Surface(
                shape = MaterialTheme.shapes.large,
                color = MaterialTheme.colorScheme.surfaceContainer,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(
                    modifier = Modifier.padding(14.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    ExpenseDetailRow(stringResource(R.string.expenses_field_category), expense.category)
                    ExpenseDetailRow(
                        stringResource(R.string.expenses_field_date),
                        MuhaasibDateFormatters.friendlyDate(
                            isoDate = expense.expenseDate,
                            locale = locale,
                            todayLabel = todayLabel,
                            yesterdayLabel = yesterdayLabel,
                        ),
                    )
                    ExpenseDetailRow(stringResource(R.string.expenses_field_payment_mode), expense.paymentMode)
                    if (!accountName.isNullOrBlank()) {
                        ExpenseDetailRow(stringResource(R.string.expenses_field_account), accountName)
                    }
                    if (!expense.notes.isNullOrBlank()) {
                        ExpenseDetailRow(stringResource(R.string.expenses_field_notes), expense.notes)
                    }
                    if (!expense.approvalRequestId.isNullOrBlank()) {
                        ExpenseDetailRow(
                            stringResource(R.string.expenses_badge_owner_approved),
                            expense.approvalRequestId,
                        )
                    }
                }
            }

            HorizontalDivider()
            Text(
                text = stringResource(R.string.expenses_receipt_section),
                style = MaterialTheme.typography.titleSmall,
                fontWeight = FontWeight.SemiBold,
            )
            if (attachmentError != null) {
                ApiErrorBanner(
                    error = attachmentError,
                    actionLabel = if (hasPendingRetry) stringResource(R.string.expenses_retry_upload_button) else null,
                    onAction = if (hasPendingRetry) onRetryUpload else null,
                    onDismiss = onDismissAttachmentError,
                    screenContext = "Expense Detail / Receipts",
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                OutlinedButton(
                    onClick = onCapturePhoto,
                    enabled = !isUploading && !isLoadingAttachments,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier
                        .weight(1f)
                        .heightIn(min = 48.dp),
                ) {
                    Icon(Icons.Default.CameraAlt, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.expenses_take_photo), maxLines = 1, softWrap = false)
                }
                OutlinedButton(
                    onClick = onPickFile,
                    enabled = !isUploading && !isLoadingAttachments,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier
                        .weight(1f)
                        .heightIn(min = 48.dp),
                ) {
                    Icon(Icons.Default.AttachFile, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.expenses_pick_file), maxLines = 1, softWrap = false)
                }
            }
            if (isLoadingAttachments || isUploading) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.Center,
                ) {
                    MuhaasibLoadingIndicator(size = 24.dp)
                }
            }
            if (!isLoadingAttachments && attachments.isEmpty()) {
                Text(
                    text = stringResource(R.string.expenses_no_receipts),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            } else {
                attachments.forEach { att ->
                    Surface(
                        color = MaterialTheme.colorScheme.surfaceContainerHigh,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(modifier = Modifier.padding(12.dp)) {
                            Text(
                                text = att.originalFileName.orEmpty().ifBlank { stringResource(R.string.expenses_receipt_section) },
                                style = MaterialTheme.typography.bodyMedium,
                                fontWeight = FontWeight.Medium,
                            )
                            Text(
                                text = "${att.contentType.orEmpty()} • ${formatBytes(att.sizeBytes ?: 0L)}",
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                    }
                }
            }
            TextButton(onClick = onClose, enabled = !isUploading, modifier = Modifier.align(Alignment.End)) {
                Text(stringResource(R.string.action_close))
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun CategoryEditSheet(
    isEditing: Boolean,
    name: String,
    isSubmitting: Boolean,
    actionError: ApiError?,
    onDismissError: () -> Unit,
    onNameChanged: (String) -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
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
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(
                    if (isEditing) R.string.expenses_category_edit else R.string.expenses_category_add,
                ),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            if (actionError != null) {
                ApiErrorBanner(
                    error = actionError,
                    onDismiss = onDismissError,
                    screenContext = "Expense Category Dialog",
                )
            }
            OutlinedTextField(
                value = name,
                onValueChange = onNameChanged,
                label = { Text(stringResource(R.string.expenses_category_name_label)) },
                singleLine = true,
                enabled = !isSubmitting,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                    Text(stringResource(R.string.action_cancel))
                }
                Button(
                    onClick = onSubmit,
                    enabled = !isSubmitting,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(if (isSubmitting) R.string.action_saving else R.string.action_save))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun DateRangeFilterSheet(
    initialFrom: String,
    initialTo: String,
    onDismiss: () -> Unit,
    onApply: (String, String) -> Unit,
) {
    var from by remember(initialFrom) { mutableStateOf(initialFrom) }
    var to by remember(initialTo) { mutableStateOf(initialTo) }
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)

    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(R.string.expenses_date_range_title),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            OutlinedTextField(
                value = from,
                onValueChange = { from = it },
                label = { Text(stringResource(R.string.expenses_date_from_label)) },
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = to,
                onValueChange = { to = it },
                label = { Text(stringResource(R.string.expenses_date_to_label)) },
                singleLine = true,
                shape = MaterialTheme.shapes.medium,
                modifier = Modifier.fillMaxWidth(),
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onDismiss) {
                    Text(stringResource(R.string.action_cancel))
                }
                Button(
                    onClick = { onApply(from, to) },
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.expenses_apply_filter))
                }
            }
        }
    }
}

@Composable
private fun ExpenseDetailRow(label: String, value: String) {
    Column {
        Text(
            text = label,
            style = MaterialTheme.typography.labelSmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Text(text = value, style = MaterialTheme.typography.bodyMedium)
    }
}

internal fun formatBytes(sizeBytes: Long): String {
    if (sizeBytes < 1024L) return "$sizeBytes B"
    val kb = sizeBytes / 1024.0
    if (kb < 1024.0) return String.format(Locale.US, "%.1f KB", kb)
    return String.format(Locale.US, "%.1f MB", kb / 1024.0)
}

internal fun createTempReceiptFile(context: Context): Result<Pair<File, Uri>> = runCatching {
    val dir = File(context.cacheDir, "receipts").apply { mkdirs() }
    val file = File(dir, "receipt_${UUID.randomUUID()}.jpg")
    val uri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", file)
    file to uri
}

internal fun readReceiptFile(file: File): Result<PendingReceiptAttachment> = runCatching {
    val bytes = file.inputStream().use { readCappedBytes(it, ExpenseAttachmentValidator.MAX_SIZE_BYTES + 1L) }
    if (bytes.size.toLong() > ExpenseAttachmentValidator.MAX_SIZE_BYTES) {
        throw IllegalArgumentException("Attachment exceeds maximum allowed size of 10 MB.")
    }
    PendingReceiptAttachment(
        fileName = file.name,
        contentType = "image/jpeg",
        bytes = bytes,
    )
}

internal fun readReceiptUri(context: Context, uri: Uri): Result<PendingReceiptAttachment> = runCatching {
    val resolver = context.contentResolver
    val fileName = resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { cursor ->
        if (cursor.moveToFirst()) cursor.getString(0) else null
    } ?: "receipt"
    val mimeType = resolver.getType(uri)
        ?: ExpenseAttachmentValidator.inferContentTypeFromName(fileName)
        ?: throw IllegalArgumentException("Unsupported receipt file type. Use JPEG, PNG, WebP, or PDF.")
    val bytes = resolver.openInputStream(uri)?.use {
        readCappedBytes(it, ExpenseAttachmentValidator.MAX_SIZE_BYTES + 1L)
    } ?: throw IllegalStateException("Unable to read selected file.")
    if (bytes.size.toLong() > ExpenseAttachmentValidator.MAX_SIZE_BYTES) {
        throw IllegalArgumentException("Attachment exceeds maximum allowed size of 10 MB.")
    }
    PendingReceiptAttachment(
        fileName = fileName,
        contentType = mimeType,
        bytes = bytes,
    )
}

private fun readCappedBytes(input: InputStream, maxBytes: Long): ByteArray {
    val buffer = ByteArray(16 * 1024)
    val output = ByteArrayOutputStream()
    var total = 0L
    while (true) {
        val read = input.read(buffer)
        if (read <= 0) break
        total += read
        if (total > maxBytes) {
            throw IllegalArgumentException("Attachment exceeds maximum allowed size of 10 MB.")
        }
        output.write(buffer, 0, read)
    }
    return output.toByteArray()
}
