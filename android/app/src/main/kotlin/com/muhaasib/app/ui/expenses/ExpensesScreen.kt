package com.muhaasib.app.ui.expenses

import android.Manifest
import android.content.Context
import android.content.pm.PackageManager
import android.net.Uri
import android.provider.OpenableColumns
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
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
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.AttachFile
import androidx.compose.material.icons.filled.CameraAlt
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.HourglassTop
import androidx.compose.material.icons.filled.Receipt
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExposedDropdownMenu
import androidx.compose.material3.ExposedDropdownMenuAnchorType
import androidx.compose.material3.ExposedDropdownMenuBox
import androidx.compose.material3.ExposedDropdownMenuDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FloatingActionButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Tab
import androidx.compose.material3.TabRow
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.DocumentAttachmentDto
import com.muhaasib.app.api.generated.models.ExpenseCategoryDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.ExpenseApprovalMetadata
import com.muhaasib.app.data.repository.ExpenseAttachmentValidator
import com.muhaasib.app.data.repository.ExpenseDto
import com.muhaasib.app.data.repository.ExpensePaymentModes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.ScreenFabContainer
import com.muhaasib.app.ui.components.Formatters
import java.io.ByteArrayOutputStream
import java.io.File
import java.time.Month
import java.time.format.TextStyle
import java.util.Locale
import java.util.UUID

@Composable
fun ExpensesScreen(
    state: ExpensesUiState,
    activeBranchName: String?,
    onSelectTab: (ExpensesTab) -> Unit,
    onSelectStatusFilter: (ExpenseStatusFilter) -> Unit,
    onSetBranchScoped: (Boolean) -> Unit,
    onSetCategoryFilter: (String?) -> Unit,
    onApplyDateRange: (String, String) -> Unit,
    onRefresh: () -> Unit,
    onLoadMore: () -> Unit,
    onLoadMoreApprovals: (String) -> Unit = {},
    onOpenCreateDialog: () -> Unit,
    onOpenCreateFromApproval: (ApprovalRequestDto) -> Unit,
    onDismissCreateDialog: () -> Unit,
    onDiscardUnresolvedAttempt: () -> Unit = {},
    onDraftDescriptionChanged: (String) -> Unit,
    onDraftAmountChanged: (String) -> Unit,
    onDraftCategoryChanged: (String?, String) -> Unit,
    onDraftDateChanged: (String) -> Unit,
    onDraftPaymentModeChanged: (String) -> Unit,
    onDraftPaymentAccountChanged: (String?) -> Unit,
    onDraftNotesChanged: (String) -> Unit,
    onDraftApprovalReasonChanged: (String) -> Unit,
    onDraftAttachmentSelected: (PendingReceiptAttachment?) -> Unit,
    onDraftAttachmentError: (ApiError) -> Unit,
    onSubmitCreateExpense: () -> Unit,
    onSubmitApprovalRequest: () -> Unit,
    onOpenExpenseDetail: (ExpenseDto) -> Unit,
    onCloseExpenseDetail: () -> Unit,
    onUploadDetailAttachment: (PendingReceiptAttachment) -> Unit,
    onRetryDetailAttachmentUpload: () -> Unit,
    onDismissDetailAttachmentError: () -> Unit,
    onOpenCreateCategoryDialog: () -> Unit,
    onOpenEditCategoryDialog: (ExpenseCategoryDto) -> Unit,
    onDismissCategoryDialog: () -> Unit,
    onCategoryNameChanged: (String) -> Unit,
    onSubmitCategoryDialog: () -> Unit,
    onToggleCategoryActive: (ExpenseCategoryDto) -> Unit,
    onDismissError: () -> Unit,
    onDismissActionError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val coroutineScope = rememberCoroutineScope()
    var showDateRangeDialog by remember { mutableStateOf(false) }

    // Persist camera temp-file path and target destination across Activity recreation.
    var pendingCapturePath by rememberSaveable { mutableStateOf<String?>(null) }
    var captureForDetail by rememberSaveable { mutableStateOf(false) }

    val takePictureLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.TakePicture(),
    ) { saved ->
        val path = pendingCapturePath
        val forDetail = captureForDetail
        pendingCapturePath = null
        val file = path?.let(::File)
        if (saved && file != null && file.exists()) {
            coroutineScope.launch {
                val readResult = withContext(Dispatchers.IO) {
                    try {
                        readReceiptFile(file)
                    } finally {
                        file.delete()
                    }
                }
                readResult.fold(
                    onSuccess = { attachment ->
                        if (forDetail) onUploadDetailAttachment(attachment)
                        else onDraftAttachmentSelected(attachment)
                    },
                    onFailure = { ex ->
                        onDraftAttachmentError(
                            ApiError("attachment_read_failed", ex.message ?: "Failed to read captured photo."),
                        )
                    },
                )
            }
        } else {
            file?.delete()
        }
    }

    val launchCamera: (Boolean) -> Unit = { forDetail ->
        captureForDetail = forDetail
        val fileResult = createTempReceiptFile(context)
        fileResult.fold(
            onSuccess = { (file, uri) ->
                pendingCapturePath = file.absolutePath
                takePictureLauncher.launch(uri)
            },
            onFailure = { ex ->
                onDraftAttachmentError(
                    ApiError("camera_init_failed", ex.message ?: "Unable to prepare camera capture."),
                )
            },
        )
    }

    val cameraPermissionDeniedMessage = stringResource(R.string.expenses_camera_permission_denied)
    val cameraPermissionLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.RequestPermission(),
    ) { granted ->
        if (granted) {
            launchCamera(captureForDetail)
        } else {
            onDraftAttachmentError(
                ApiError(
                    code = "camera_permission_denied",
                    message = cameraPermissionDeniedMessage,
                ),
            )
        }
    }

    val requestCameraCapture: (Boolean) -> Unit = { forDetail ->
        captureForDetail = forDetail
        val hasPermission = ContextCompat.checkSelfPermission(
            context,
            Manifest.permission.CAMERA,
        ) == PackageManager.PERMISSION_GRANTED
        if (hasPermission) {
            launchCamera(forDetail)
        } else {
            cameraPermissionLauncher.launch(Manifest.permission.CAMERA)
        }
    }

    val documentPickerLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.OpenDocument(),
    ) { uri: Uri? ->
        if (uri == null) return@rememberLauncherForActivityResult
        val forDetail = captureForDetail
        coroutineScope.launch {
            val readResult = withContext(Dispatchers.IO) {
                readReceiptUri(context, uri)
            }
            readResult.fold(
                onSuccess = { attachment ->
                    if (forDetail) onUploadDetailAttachment(attachment)
                    else onDraftAttachmentSelected(attachment)
                },
                onFailure = { ex ->
                    onDraftAttachmentError(
                        ApiError("attachment_read_failed", ex.message ?: "Failed to read selected file."),
                    )
                },
            )
        }
    }

    val requestPickFile: (Boolean) -> Unit = { forDetail ->
        captureForDetail = forDetail
        documentPickerLauncher.launch(ExpenseAttachmentValidator.allowedMimeTypes.toTypedArray())
    }

    val expensesFabSpec = when {
        state.selectedTab == ExpensesTab.EXPENSES -> RootFabSpec(
            icon = Icons.Default.Add,
            contentDescription = stringResource(R.string.expenses_add_button),
            onClick = onOpenCreateDialog,
        )
        state.isOwner -> RootFabSpec(
            icon = Icons.Default.Add,
            contentDescription = stringResource(R.string.expenses_category_add),
            onClick = onOpenCreateCategoryDialog,
        )
        else -> null
    }
    ScreenFabContainer(
        modifier = modifier.fillMaxSize(),
        fabSpec = expensesFabSpec,
    ) {
        Column(
            modifier = Modifier.fillMaxSize(),
        ) {
            if (state.isOwner) {
                TabRow(selectedTabIndex = state.selectedTab.ordinal) {
                    Tab(
                        selected = state.selectedTab == ExpensesTab.EXPENSES,
                        onClick = { onSelectTab(ExpensesTab.EXPENSES) },
                        text = { Text(stringResource(R.string.expenses_tab_expenses)) },
                    )
                    Tab(
                        selected = state.selectedTab == ExpensesTab.CATEGORIES,
                        onClick = { onSelectTab(ExpensesTab.CATEGORIES) },
                        text = { Text(stringResource(R.string.expenses_tab_categories)) },
                    )
                }
            }

            if (state.effectiveError != null) {
                ApiErrorBanner(
                    error = state.effectiveError!!,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    onDismiss = onDismissError,
                    screenContext = "Expenses",
                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 6.dp),
                )
            }

            if (state.selectedTab == ExpensesTab.EXPENSES) {
                ExpensesListContent(
                    state = state,
                    activeBranchName = activeBranchName,
                    onSelectStatusFilter = onSelectStatusFilter,
                    onSetBranchScoped = onSetBranchScoped,
                    onSetCategoryFilter = onSetCategoryFilter,
                    onOpenDateRange = { showDateRangeDialog = true },
                    onRefresh = onRefresh,
                    onLoadMore = onLoadMore,
                    onLoadMoreApprovals = onLoadMoreApprovals,
                    onOpenExpenseDetail = onOpenExpenseDetail,
                    onOpenCreateFromApproval = onOpenCreateFromApproval,
                )
            } else {
                CategoriesListContent(
                    state = state,
                    onRefresh = onRefresh,
                    onOpenEditCategory = onOpenEditCategoryDialog,
                    onToggleActive = onToggleCategoryActive,
                    onDismissActionError = onDismissActionError,
                )
            }
        }
    }

    if (showDateRangeDialog) {
        DateRangeFilterDialog(
            initialFrom = state.fromDate,
            initialTo = state.toDate,
            onDismiss = { showDateRangeDialog = false },
            onApply = { from, to ->
                showDateRangeDialog = false
                onApplyDateRange(from, to)
            },
        )
    }

    if (state.showCreateDialog) {
        QuickExpenseDialog(
            draft = state.createDraft,
            categories = state.activeCategories,
            compatibleAccounts = state.compatibleAccountsForDraft,
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = onDismissCreateDialog,
            onDescriptionChanged = onDraftDescriptionChanged,
            onAmountChanged = onDraftAmountChanged,
            onCategoryChanged = onDraftCategoryChanged,
            onDateChanged = onDraftDateChanged,
            onPaymentModeChanged = onDraftPaymentModeChanged,
            onPaymentAccountChanged = onDraftPaymentAccountChanged,
            onNotesChanged = onDraftNotesChanged,
            onApprovalReasonChanged = onDraftApprovalReasonChanged,
            onCapturePhoto = { requestCameraCapture(false) },
            onPickFile = { requestPickFile(false) },
            onClearAttachment = { onDraftAttachmentSelected(null) },
            onSubmit = onSubmitCreateExpense,
            onRequestApproval = onSubmitApprovalRequest,
            onDiscardUnresolved = onDiscardUnresolvedAttempt,
        )
    }

    val selectedExpense = state.selectedExpense
    if (selectedExpense != null) {
        ExpenseDetailDialog(
            expense = selectedExpense,
            attachments = state.selectedExpenseAttachments,
            paymentAccounts = state.paymentAccounts,
            isLoadingAttachments = state.isAttachmentsLoading,
            isUploading = state.isUploadingAttachment,
            attachmentError = state.detailAttachmentError,
            hasPendingRetry = state.detailPendingAttachment != null,
            onDismissAttachmentError = onDismissDetailAttachmentError,
            onRetryUpload = onRetryDetailAttachmentUpload,
            onCapturePhoto = { requestCameraCapture(true) },
            onPickFile = { requestPickFile(true) },
            onClose = onCloseExpenseDetail,
        )
    }

    if (state.showCategoryDialog) {
        CategoryEditDialog(
            isEditing = state.editingCategory != null,
            name = state.categoryNameInput,
            isSubmitting = state.isSubmitting,
            actionError = state.actionError,
            onDismissError = onDismissActionError,
            onNameChanged = onCategoryNameChanged,
            onDismiss = onDismissCategoryDialog,
            onSubmit = onSubmitCategoryDialog,
        )
    }
}

@Composable
private fun ExpensesListContent(
    state: ExpensesUiState,
    activeBranchName: String?,
    onSelectStatusFilter: (ExpenseStatusFilter) -> Unit,
    onSetBranchScoped: (Boolean) -> Unit,
    onSetCategoryFilter: (String?) -> Unit,
    onOpenDateRange: () -> Unit,
    onRefresh: () -> Unit,
    onLoadMore: () -> Unit,
    onLoadMoreApprovals: (String) -> Unit,
    onOpenExpenseDetail: (ExpenseDto) -> Unit,
    onOpenCreateFromApproval: (ApprovalRequestDto) -> Unit,
) {
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        item(key = "summary") {
            Spacer(Modifier.height(4.dp))
            MonthlyTotalSummaryCard(
                state = state,
                activeBranchName = activeBranchName,
                onRefresh = onRefresh,
                onOpenPending = { onSelectStatusFilter(ExpenseStatusFilter.PENDING_APPROVAL) },
            )
        }

        item(key = "status-filters") {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                FilterChip(
                    selected = state.statusFilter == ExpenseStatusFilter.ALL,
                    onClick = { onSelectStatusFilter(ExpenseStatusFilter.ALL) },
                    label = { Text(stringResource(R.string.expenses_filter_all)) },
                )
                FilterChip(
                    selected = state.statusFilter == ExpenseStatusFilter.APPROVED,
                    onClick = { onSelectStatusFilter(ExpenseStatusFilter.APPROVED) },
                    label = { Text(stringResource(R.string.expenses_filter_approved)) },
                )
                FilterChip(
                    selected = state.statusFilter == ExpenseStatusFilter.PENDING_APPROVAL,
                    onClick = { onSelectStatusFilter(ExpenseStatusFilter.PENDING_APPROVAL) },
                    label = {
                        val label = if (state.pendingApprovalCount > 0) {
                            stringResource(R.string.expenses_filter_pending_count, state.pendingApprovalCount)
                        } else {
                            stringResource(R.string.expenses_filter_pending)
                        }
                        Text(label)
                    },
                )
            }
        }

        item(key = "secondary-filters") {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                FilterChip(
                    selected = state.branchScoped,
                    onClick = { onSetBranchScoped(!state.branchScoped) },
                    label = {
                        Text(
                            if (state.branchScoped && !activeBranchName.isNullOrBlank()) {
                                stringResource(R.string.expenses_branch_active, activeBranchName)
                            } else {
                                stringResource(R.string.expenses_branch_all)
                            },
                        )
                    },
                )
                AssistChip(
                    onClick = onOpenDateRange,
                    label = {
                        Text(stringResource(R.string.expenses_date_range_chip, state.fromDate, state.toDate))
                    },
                )
                if (state.statusFilter != ExpenseStatusFilter.PENDING_APPROVAL) {
                    FilterChip(
                        selected = state.selectedCategoryFilter == null,
                        onClick = { onSetCategoryFilter(null) },
                        label = { Text(stringResource(R.string.expenses_category_all)) },
                    )
                    state.categories.forEach { cat ->
                        val catName = cat.name?.takeIf { it.isNotBlank() } ?: return@forEach
                        FilterChip(
                            selected = state.selectedCategoryFilter == catName,
                            onClick = { onSetCategoryFilter(catName) },
                            label = { Text(catName) },
                        )
                    }
                }
            }
        }

        if (state.isLoading && state.expenses.isEmpty() && state.pendingApprovals.isEmpty()) {
            item(key = "loading") {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(vertical = 32.dp),
                    horizontalArrangement = Arrangement.Center,
                ) {
                    CircularProgressIndicator()
                }
            }
        } else if (state.statusFilter == ExpenseStatusFilter.PENDING_APPROVAL) {
            val pending = state.pendingApprovals
            val readyToPost = state.approvedApprovals.filter { req ->
                val id = req.id?.trim().orEmpty()
                id.isNotEmpty() && id !in state.usedApprovalIds
            }
            if (pending.isEmpty() && readyToPost.isEmpty()) {
                item(key = "empty-pending") {
                    EmptyStateText(stringResource(R.string.expenses_empty_pending))
                }
            } else {
                if (readyToPost.isNotEmpty()) {
                    item(key = "ready-header") {
                        Text(
                            text = stringResource(R.string.expenses_approved_ready_header),
                            style = MaterialTheme.typography.titleSmall,
                            fontWeight = FontWeight.SemiBold,
                            color = MaterialTheme.colorScheme.primary,
                            modifier = Modifier.padding(top = 4.dp),
                        )
                    }
                    items(readyToPost, key = { "approved-${it.id}" }) { approval ->
                        ExpenseApprovalCard(
                            approval = approval,
                            isApproved = true,
                            isOwner = state.isOwner,
                            onPostExpense = { onOpenCreateFromApproval(approval) },
                        )
                    }
                    if (state.hasMoreApprovedApprovals) {
                        item(key = "load-more-approved-approvals") {
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(vertical = 4.dp),
                                horizontalArrangement = Arrangement.Center,
                            ) {
                                OutlinedButton(
                                    onClick = { onLoadMoreApprovals(com.muhaasib.app.data.repository.ApprovalDecisions.APPROVED) },
                                    enabled = !state.isLoadingMoreApprovals,
                                ) {
                                    Text(stringResource(R.string.expenses_load_more_approvals))
                                }
                            }
                        }
                    }
                }
                if (pending.isNotEmpty()) {
                    item(key = "pending-header") {
                        Text(
                            text = stringResource(R.string.expenses_pending_header),
                            style = MaterialTheme.typography.titleSmall,
                            fontWeight = FontWeight.SemiBold,
                            color = MaterialTheme.colorScheme.tertiary,
                            modifier = Modifier.padding(top = 4.dp),
                        )
                    }
                    items(pending, key = { "pending-${it.id}" }) { approval ->
                        ExpenseApprovalCard(
                            approval = approval,
                            isApproved = false,
                            isOwner = state.isOwner,
                            onPostExpense = {},
                        )
                    }
                    if (state.hasMorePendingApprovals) {
                        item(key = "load-more-pending-approvals") {
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(vertical = 4.dp),
                                horizontalArrangement = Arrangement.Center,
                            ) {
                                OutlinedButton(
                                    onClick = { onLoadMoreApprovals(com.muhaasib.app.data.repository.ApprovalDecisions.PENDING) },
                                    enabled = !state.isLoadingMoreApprovals,
                                ) {
                                    Text(stringResource(R.string.expenses_load_more_approvals))
                                }
                            }
                        }
                    }
                }
            }
        } else {
            val displayedExpenses = state.expenses
            if (state.statusFilter == ExpenseStatusFilter.ALL && state.pendingApprovals.isNotEmpty()) {
                item(key = "pending-inline-banner") {
                    Card(
                        onClick = { onSelectStatusFilter(ExpenseStatusFilter.PENDING_APPROVAL) },
                        modifier = Modifier.fillMaxWidth(),
                        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.tertiaryContainer),
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 12.dp, vertical = 10.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Icon(
                                imageVector = Icons.Default.HourglassTop,
                                contentDescription = null,
                                tint = MaterialTheme.colorScheme.onTertiaryContainer,
                                modifier = Modifier.size(18.dp),
                            )
                            Spacer(Modifier.width(8.dp))
                            Text(
                                text = stringResource(R.string.expenses_pending_banner, state.pendingApprovalCount),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onTertiaryContainer,
                                fontWeight = FontWeight.Medium,
                            )
                        }
                    }
                }
            }

            if (displayedExpenses.isEmpty()) {
                item(key = "empty-expenses") {
                    EmptyStateText(stringResource(R.string.expenses_empty_list))
                }
            } else {
                items(displayedExpenses, key = { it.id }) { expense ->
                    ExpenseRowCard(
                        expense = expense,
                        onClick = { onOpenExpenseDetail(expense) },
                    )
                }
                if (state.hasMore) {
                    item(key = "load-more") {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(vertical = 8.dp),
                            horizontalArrangement = Arrangement.Center,
                        ) {
                            OutlinedButton(
                                onClick = onLoadMore,
                                enabled = !state.isLoadingMore,
                            ) {
                                Text(
                                    if (state.isLoadingMore) stringResource(R.string.action_saving)
                                    else stringResource(R.string.expenses_load_more),
                                )
                            }
                        }
                    }
                }
            }
        }

        item(key = "fab-spacer") {
            Spacer(Modifier.height(80.dp))
        }
    }
}

@Composable
private fun MonthlyTotalSummaryCard(
    state: ExpensesUiState,
    activeBranchName: String?,
    onRefresh: () -> Unit,
    onOpenPending: () -> Unit,
) {
    val total = state.monthlyTotal
    val activeLocale = androidx.compose.ui.platform.LocalConfiguration.current.locales.let { locales ->
        if (locales.isEmpty) Locale.ENGLISH else locales.get(0)
    }
    val monthLabel = if (total != null && total.month in 1..12) {
        "${Month.of(total.month).getDisplayName(TextStyle.SHORT, activeLocale)} ${total.year}"
    } else {
        stringResource(R.string.expenses_monthly_total_label)
    }
    Card(
        modifier = Modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.primaryContainer),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 14.dp, vertical = 12.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = stringResource(R.string.expenses_monthly_summary_title, monthLabel),
                    style = MaterialTheme.typography.labelMedium,
                    color = MaterialTheme.colorScheme.onPrimaryContainer,
                )
                Text(
                    text = Formatters.currency(total?.totalAmount),
                    style = MaterialTheme.typography.headlineSmall,
                    fontWeight = FontWeight.Bold,
                    color = MaterialTheme.colorScheme.onPrimaryContainer,
                )
                val scopeLabel = if (state.branchScoped && !activeBranchName.isNullOrBlank()) {
                    activeBranchName
                } else {
                    stringResource(R.string.expenses_branch_all)
                }
                Text(
                    text = scopeLabel,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onPrimaryContainer.copy(alpha = 0.8f),
                )
                if (state.pendingApprovalCount > 0) {
                    TextButton(
                        onClick = onOpenPending,
                        modifier = Modifier.padding(top = 2.dp),
                    ) {
                        Text(stringResource(R.string.expenses_pending_banner, state.pendingApprovalCount))
                    }
                }
            }
            IconButton(onClick = onRefresh, enabled = !state.isLoading) {
                Icon(
                    imageVector = Icons.Default.Refresh,
                    contentDescription = stringResource(R.string.action_refresh),
                    tint = MaterialTheme.colorScheme.onPrimaryContainer,
                )
            }
        }
    }
}

@Composable
private fun ExpenseRowCard(
    expense: ExpenseDto,
    onClick: () -> Unit,
) {
    Card(
        onClick = onClick,
        modifier = Modifier.fillMaxWidth(),
        elevation = CardDefaults.cardElevation(defaultElevation = 1.dp),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = expense.description.ifBlank { expense.category },
                    style = MaterialTheme.typography.bodyLarge,
                    fontWeight = FontWeight.SemiBold,
                    modifier = Modifier.weight(1f),
                )
                Spacer(Modifier.width(8.dp))
                Text(
                    text = Formatters.currency(expense.amount),
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold,
                    color = MaterialTheme.colorScheme.primary,
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = "${expense.category} • ${expense.expenseDate} • ${expense.paymentMode}",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.weight(1f),
                )
                Surface(
                    shape = MaterialTheme.shapes.small,
                    color = if (!expense.approvalRequestId.isNullOrBlank()) {
                        MaterialTheme.colorScheme.secondaryContainer
                    } else {
                        MaterialTheme.colorScheme.surfaceVariant
                    },
                ) {
                    Text(
                        text = if (!expense.approvalRequestId.isNullOrBlank()) {
                            stringResource(R.string.expenses_badge_owner_approved)
                        } else {
                            stringResource(R.string.expenses_badge_approved)
                        },
                        style = MaterialTheme.typography.labelSmall,
                        modifier = Modifier.padding(horizontal = 6.dp, vertical = 2.dp),
                    )
                }
            }
            if (!expense.notes.isNullOrBlank()) {
                Text(
                    text = expense.notes,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
    }
}

@Composable
private fun ExpenseApprovalCard(
    approval: ApprovalRequestDto,
    isApproved: Boolean,
    isOwner: Boolean,
    onPostExpense: () -> Unit,
) {
    val metadata = remember(approval.metadataJson) { ExpenseApprovalMetadata.parseOrNull(approval.metadataJson) }
    Card(
        modifier = Modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(
            containerColor = if (isApproved) {
                MaterialTheme.colorScheme.secondaryContainer.copy(alpha = 0.6f)
            } else {
                MaterialTheme.colorScheme.tertiaryContainer.copy(alpha = 0.55f)
            },
        ),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    modifier = Modifier.weight(1f),
                ) {
                    Icon(
                        imageVector = if (isApproved) Icons.Default.CheckCircle else Icons.Default.HourglassTop,
                        contentDescription = null,
                        modifier = Modifier.size(18.dp),
                    )
                    Spacer(Modifier.width(6.dp))
                    Text(
                        text = metadata?.description?.takeIf { it.isNotBlank() }
                            ?: approval.requestReason?.takeIf { it.isNotBlank() }
                            ?: stringResource(R.string.approvals_op_expense),
                        style = MaterialTheme.typography.bodyLarge,
                        fontWeight = FontWeight.SemiBold,
                    )
                }
                Text(
                    text = Formatters.currency(approval.requestedValue),
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold,
                )
            }
            val detailParts = buildList {
                metadata?.category?.takeIf { it.isNotBlank() }?.let(::add)
                metadata?.expenseDate?.takeIf { it.isNotBlank() }?.let(::add)
                metadata?.paymentMode?.takeIf { it.isNotBlank() }?.let(::add)
                approval.branchName?.takeIf { it.isNotBlank() }?.let(::add)
            }
            if (detailParts.isNotEmpty()) {
                Text(
                    text = detailParts.joinToString(" • "),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Surface(
                    shape = MaterialTheme.shapes.small,
                    color = MaterialTheme.colorScheme.surface,
                ) {
                    Text(
                        text = if (isApproved) {
                            stringResource(R.string.expenses_badge_approved_ready)
                        } else {
                            stringResource(R.string.expenses_badge_pending_approval)
                        },
                        style = MaterialTheme.typography.labelSmall,
                        modifier = Modifier.padding(horizontal = 6.dp, vertical = 2.dp),
                    )
                }
                if (isApproved && !isOwner) {
                    Button(onClick = onPostExpense) {
                        Text(stringResource(R.string.expenses_post_from_approval))
                    }
                }
            }
            if (isApproved && isOwner) {
                Text(
                    text = stringResource(R.string.expenses_worker_approval_info),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
    }
}

@Composable
private fun CategoriesListContent(
    state: ExpensesUiState,
    onRefresh: () -> Unit,
    onOpenEditCategory: (ExpenseCategoryDto) -> Unit,
    onToggleActive: (ExpenseCategoryDto) -> Unit,
    onDismissActionError: () -> Unit,
) {
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 12.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        if (state.actionError != null && !state.showCategoryDialog) {
            item(key = "cat-error") {
                ApiErrorBanner(
                    error = state.actionError,
                    onDismiss = onDismissActionError,
                    screenContext = "Expense Categories",
                )
            }
        }
        item(key = "cat-header") {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = stringResource(R.string.expenses_categories_header),
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.SemiBold,
                )
                IconButton(onClick = onRefresh, enabled = !state.isCategoriesLoading) {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }
        }
        if (state.isCategoriesLoading && state.categories.isEmpty()) {
            item(key = "cat-loading") {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(vertical = 24.dp),
                    horizontalArrangement = Arrangement.Center,
                ) {
                    CircularProgressIndicator()
                }
            }
        } else if (state.categories.isEmpty()) {
            item(key = "cat-empty") {
                EmptyStateText(stringResource(R.string.expenses_categories_empty))
            }
        } else {
            items(state.categories, key = { it.id ?: it.name.orEmpty() }) { category ->
                val isActive = category.isActive == true
                Card(
                    modifier = Modifier.fillMaxWidth(),
                    colors = CardDefaults.cardColors(
                        containerColor = if (isActive) {
                            MaterialTheme.colorScheme.surface
                        } else {
                            MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.6f)
                        },
                    ),
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 12.dp, vertical = 10.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                text = category.name.orEmpty(),
                                style = MaterialTheme.typography.bodyLarge,
                                fontWeight = FontWeight.Medium,
                            )
                            Text(
                                text = stringResource(
                                    if (isActive) R.string.expenses_category_active else R.string.expenses_category_inactive,
                                ),
                                style = MaterialTheme.typography.labelSmall,
                                color = if (isActive) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        IconButton(
                            onClick = { onOpenEditCategory(category) },
                            enabled = !state.isSubmitting,
                        ) {
                            Icon(Icons.Default.Edit, contentDescription = stringResource(R.string.expenses_category_edit))
                        }
                        TextButton(
                            onClick = { onToggleActive(category) },
                            enabled = !state.isSubmitting,
                        ) {
                            Text(
                                stringResource(
                                    if (isActive) R.string.expenses_category_deactivate else R.string.expenses_category_activate,
                                ),
                            )
                        }
                    }
                }
            }
        }
        item(key = "cat-fab-spacer") { Spacer(Modifier.height(80.dp)) }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun QuickExpenseDialog(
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

    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = {
            Text(
                stringResource(
                    if (pendingRetryOnly) R.string.expenses_retry_receipt_title else R.string.expenses_add_button,
                ),
            )
        },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (actionError != null) {
                    ApiErrorBanner(
                        error = actionError,
                        onDismiss = onDismissError,
                        screenContext = "Quick Expense Entry",
                    )
                }

                if (!draft.approvalRequestId.isNullOrBlank()) {
                    Card(
                        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer),
                    ) {
                        Column(
                            modifier = Modifier.padding(10.dp),
                            verticalArrangement = Arrangement.spacedBy(2.dp),
                        ) {
                            Text(
                                text = stringResource(R.string.expenses_using_approval_hint),
                                style = MaterialTheme.typography.bodySmall,
                            )
                            Text(
                                text = stringResource(R.string.expenses_approval_amount_locked_hint),
                                style = MaterialTheme.typography.labelSmall,
                            )
                        }
                    }
                }

                if (draft.isOutcomeUnresolved) {
                    Card(
                        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.errorContainer),
                    ) {
                        Text(
                            text = stringResource(R.string.expenses_unresolved_attempt_hint),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onErrorContainer,
                            modifier = Modifier.padding(10.dp),
                        )
                    }
                }

                if (pendingRetryOnly) {
                    Card(
                        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.tertiaryContainer),
                    ) {
                        Column(
                            modifier = Modifier.padding(10.dp),
                            verticalArrangement = Arrangement.spacedBy(2.dp),
                        ) {
                            Text(
                                text = stringResource(R.string.expenses_created_retry_receipt_hint),
                                style = MaterialTheme.typography.bodySmall,
                            )
                            Text(
                                text = stringResource(R.string.expenses_created_retry_receipt_scope_note),
                                style = MaterialTheme.typography.labelSmall,
                            )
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
                        modifier = Modifier.fillMaxWidth(),
                    )

                    OutlinedTextField(
                        value = draft.amountText,
                        onValueChange = onAmountChanged,
                        label = { Text(stringResource(R.string.expenses_field_amount)) },
                        singleLine = true,
                        enabled = fieldsEditable && !draft.isApprovalLocked,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.fillMaxWidth(),
                    )

                    OutlinedTextField(
                        value = draft.expenseDate,
                        onValueChange = onDateChanged,
                        label = { Text(stringResource(R.string.expenses_field_date)) },
                        singleLine = true,
                        enabled = fieldsEditable,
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
                        modifier = Modifier.weight(1f),
                    ) {
                        Icon(Icons.Default.CameraAlt, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.expenses_take_photo))
                    }
                    OutlinedButton(
                        onClick = onPickFile,
                        enabled = !isSubmitting && !draft.isOutcomeUnresolved,
                        modifier = Modifier.weight(1f),
                    ) {
                        Icon(Icons.Default.AttachFile, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.expenses_pick_file))
                    }
                }
                val selectedAttachment = draft.attachment
                if (selectedAttachment != null) {
                    Card(
                        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 10.dp, vertical = 6.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Icon(Icons.Default.Receipt, contentDescription = null, modifier = Modifier.size(16.dp))
                            Spacer(Modifier.width(6.dp))
                            Text(
                                text = "${selectedAttachment.fileName} (${formatBytes(selectedAttachment.bytes.size.toLong())})",
                                style = MaterialTheme.typography.bodySmall,
                                modifier = Modifier.weight(1f),
                            )
                            if (!pendingRetryOnly && !draft.isOutcomeUnresolved) {
                                IconButton(onClick = onClearAttachment, enabled = !isSubmitting) {
                                    Icon(Icons.Default.Close, contentDescription = stringResource(R.string.action_close))
                                }
                            }
                        }
                    }
                }

                if (!draft.approvalRequiredMessage.isNullOrBlank()) {
                    Card(
                        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.tertiaryContainer),
                    ) {
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(10.dp),
                            verticalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            Text(
                                text = stringResource(R.string.expenses_approval_required_title),
                                style = MaterialTheme.typography.labelLarge,
                                fontWeight = FontWeight.Bold,
                            )
                            Text(
                                text = draft.approvalRequiredMessage,
                                style = MaterialTheme.typography.bodySmall,
                            )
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
                                modifier = Modifier.fillMaxWidth(),
                            )
                            Button(
                                onClick = onRequestApproval,
                                enabled = !isSubmitting,
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                Text(stringResource(R.string.expenses_request_approval_button))
                            }
                        }
                    }
                }
            }
        },
        confirmButton = {
            Button(
                onClick = onSubmit,
                enabled = !isSubmitting,
            ) {
                Text(
                    when {
                        isSubmitting -> stringResource(R.string.action_saving)
                        pendingRetryOnly -> stringResource(R.string.expenses_retry_upload_button)
                        draft.isOutcomeUnresolved -> stringResource(R.string.expenses_retry_save_button)
                        else -> stringResource(R.string.action_save)
                    },
                )
            }
        },
        dismissButton = {
            Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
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
            }
        },
    )
}

@Composable
private fun ExpenseDetailDialog(
    expense: ExpenseDto,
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
    AlertDialog(
        onDismissRequest = { if (!isUploading) onClose() },
        title = { Text(expense.description.ifBlank { expense.category }) },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Text(
                    text = Formatters.currency(expense.amount),
                    style = MaterialTheme.typography.headlineSmall,
                    fontWeight = FontWeight.Bold,
                    color = MaterialTheme.colorScheme.primary,
                )
                DetailRow(stringResource(R.string.expenses_field_category), expense.category)
                DetailRow(stringResource(R.string.expenses_field_date), expense.expenseDate)
                DetailRow(stringResource(R.string.expenses_field_payment_mode), expense.paymentMode)
                if (!accountName.isNullOrBlank()) {
                    DetailRow(stringResource(R.string.expenses_field_account), accountName)
                }
                if (!expense.notes.isNullOrBlank()) {
                    DetailRow(stringResource(R.string.expenses_field_notes), expense.notes)
                }
                if (!expense.approvalRequestId.isNullOrBlank()) {
                    DetailRow(
                        stringResource(R.string.expenses_badge_owner_approved),
                        expense.approvalRequestId,
                    )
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
                        modifier = Modifier.weight(1f),
                    ) {
                        Icon(Icons.Default.CameraAlt, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.expenses_take_photo))
                    }
                    OutlinedButton(
                        onClick = onPickFile,
                        enabled = !isUploading && !isLoadingAttachments,
                        modifier = Modifier.weight(1f),
                    ) {
                        Icon(Icons.Default.AttachFile, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.expenses_pick_file))
                    }
                }
                if (isLoadingAttachments || isUploading) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.Center,
                    ) {
                        CircularProgressIndicator(modifier = Modifier.size(24.dp))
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
                        Card(
                            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            Column(modifier = Modifier.padding(10.dp)) {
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
            }
        },
        confirmButton = {
            TextButton(onClick = onClose, enabled = !isUploading) {
                Text(stringResource(R.string.action_close))
            }
        },
    )
}

@Composable
private fun CategoryEditDialog(
    isEditing: Boolean,
    name: String,
    isSubmitting: Boolean,
    actionError: ApiError?,
    onDismissError: () -> Unit,
    onNameChanged: (String) -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = {
            Text(
                stringResource(
                    if (isEditing) R.string.expenses_category_edit else R.string.expenses_category_add,
                ),
            )
        },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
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
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !isSubmitting) {
                Text(stringResource(if (isSubmitting) R.string.action_saving else R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

@Composable
private fun DateRangeFilterDialog(
    initialFrom: String,
    initialTo: String,
    onDismiss: () -> Unit,
    onApply: (String, String) -> Unit,
) {
    var from by remember(initialFrom) { mutableStateOf(initialFrom) }
    var to by remember(initialTo) { mutableStateOf(initialTo) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.expenses_date_range_title)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(
                    value = from,
                    onValueChange = { from = it },
                    label = { Text(stringResource(R.string.expenses_date_from_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = to,
                    onValueChange = { to = it },
                    label = { Text(stringResource(R.string.expenses_date_to_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = { onApply(from, to) }) {
                Text(stringResource(R.string.expenses_apply_filter))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

@Composable
private fun DetailRow(label: String, value: String) {
    Column {
        Text(
            text = label,
            style = MaterialTheme.typography.labelSmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Text(
            text = value,
            style = MaterialTheme.typography.bodyMedium,
        )
    }
}

@Composable
private fun EmptyStateText(text: String) {
    Text(
        text = text,
        style = MaterialTheme.typography.bodyMedium,
        color = MaterialTheme.colorScheme.onSurfaceVariant,
        modifier = Modifier
            .fillMaxWidth()
            .padding(vertical = 24.dp),
    )
}

private fun formatBytes(sizeBytes: Long): String {
    if (sizeBytes < 1024L) return "$sizeBytes B"
    val kb = sizeBytes / 1024.0
    if (kb < 1024.0) return String.format(Locale.US, "%.1f KB", kb)
    return String.format(Locale.US, "%.1f MB", kb / 1024.0)
}

private fun createTempReceiptFile(context: Context): Result<Pair<File, Uri>> = runCatching {
    val dir = File(context.cacheDir, "receipts").apply { mkdirs() }
    val file = File(dir, "receipt_${UUID.randomUUID()}.jpg")
    val uri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", file)
    file to uri
}

private fun readReceiptFile(file: File): Result<PendingReceiptAttachment> = runCatching {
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

private fun readReceiptUri(context: Context, uri: Uri): Result<PendingReceiptAttachment> = runCatching {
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

private fun readCappedBytes(input: java.io.InputStream, maxBytes: Long): ByteArray {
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
