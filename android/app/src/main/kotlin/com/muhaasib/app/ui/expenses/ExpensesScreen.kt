package com.muhaasib.app.ui.expenses

import android.Manifest
import android.content.pm.PackageManager
import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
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
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.CalendarMonth
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.FilterList
import androidx.compose.material.icons.filled.HourglassTop
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Badge
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.PrimaryTabRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.ExpenseCategoryDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.ApprovalDecisions
import com.muhaasib.app.data.repository.ExpenseApprovalMetadata
import com.muhaasib.app.data.repository.ExpenseAttachmentValidator
import com.muhaasib.app.data.repository.ExpenseDto
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.GroupedListItem
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.ScreenFabContainer
import com.muhaasib.app.ui.components.SkeletonListPlaceholder
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.MuhaasibThemeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.math.BigDecimal
import java.math.RoundingMode
import java.time.LocalDate
import java.util.Locale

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
    val activeLocale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)

    var showDateRangeDialog by remember { mutableStateOf(false) }
    var showFilterSheet by remember { mutableStateOf(false) }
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
        Column(modifier = Modifier.fillMaxSize()) {
            if (state.isOwner) {
                PrimaryTabRow(selectedTabIndex = state.selectedTab.ordinal) {
                    Tab(
                        selected = state.selectedTab == ExpensesTab.EXPENSES,
                        onClick = { onSelectTab(ExpensesTab.EXPENSES) },
                        text = { Text(stringResource(R.string.expenses_tab_expenses), maxLines = 1, overflow = TextOverflow.Ellipsis) },
                    )
                    Tab(
                        selected = state.selectedTab == ExpensesTab.CATEGORIES,
                        onClick = { onSelectTab(ExpensesTab.CATEGORIES) },
                        text = { Text(stringResource(R.string.expenses_tab_categories), maxLines = 1, overflow = TextOverflow.Ellipsis) },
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
                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
                )
            }

            if (state.selectedTab == ExpensesTab.EXPENSES) {
                ExpensesListContent(
                    state = state,
                    locale = activeLocale,
                    todayLabel = todayLabel,
                    yesterdayLabel = yesterdayLabel,
                    activeBranchName = activeBranchName,
                    onSelectStatusFilter = onSelectStatusFilter,
                    onOpenFilters = { showFilterSheet = true },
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

    if (showFilterSheet) {
        ExpensesFilterSheet(
            branchScoped = state.branchScoped,
            activeBranchName = activeBranchName,
            selectedCategory = state.selectedCategoryFilter,
            categories = state.categories,
            showCategories = state.statusFilter != ExpenseStatusFilter.PENDING_APPROVAL,
            onSetBranchScoped = onSetBranchScoped,
            onSelectCategory = onSetCategoryFilter,
            onDismiss = { showFilterSheet = false },
        )
    }

    if (showDateRangeDialog) {
        DateRangeFilterSheet(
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
        QuickExpenseSheet(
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
        ExpenseDetailSheet(
            expense = selectedExpense,
            locale = activeLocale,
            todayLabel = todayLabel,
            yesterdayLabel = yesterdayLabel,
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
        CategoryEditSheet(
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

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ExpensesListContent(
    state: ExpensesUiState,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    activeBranchName: String?,
    onSelectStatusFilter: (ExpenseStatusFilter) -> Unit,
    onOpenFilters: () -> Unit,
    onOpenDateRange: () -> Unit,
    onRefresh: () -> Unit,
    onLoadMore: () -> Unit,
    onLoadMoreApprovals: (String) -> Unit,
    onOpenExpenseDetail: (ExpenseDto) -> Unit,
    onOpenCreateFromApproval: (ApprovalRequestDto) -> Unit,
) {
    val activeFilterCount = (if (!state.branchScoped) 1 else 0) +
        (if (state.selectedCategoryFilter != null) 1 else 0)
    val dateRangeLabel = remember(state.fromDate, state.toDate, locale) {
        MuhaasibDateFormatters.friendlyDateRange(state.fromDate, state.toDate, locale = locale)
            .ifBlank { "${state.fromDate} – ${state.toDate}" }
    }

    PullToRefreshBox(
        isRefreshing = state.isLoading && (state.expenses.isNotEmpty() || state.pendingApprovals.isNotEmpty()),
        onRefresh = onRefresh,
        modifier = Modifier.fillMaxSize(),
    ) {
        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 12.dp, bottom = 96.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            item(key = "summary") {
                MonthlyTotalSummaryCard(
                    state = state,
                    locale = locale,
                    activeBranchName = activeBranchName,
                    onRefresh = onRefresh,
                    onOpenPending = { onSelectStatusFilter(ExpenseStatusFilter.PENDING_APPROVAL) },
                )
            }

            item(key = "status-and-filters") {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    LazyRow(
                        modifier = Modifier.weight(1f),
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        item {
                            FilterChip(
                                selected = state.statusFilter == ExpenseStatusFilter.ALL,
                                onClick = { onSelectStatusFilter(ExpenseStatusFilter.ALL) },
                                shape = MuhaasibShapeTokens.Pill,
                                label = { Text(stringResource(R.string.expenses_filter_all), maxLines = 1, softWrap = false) },
                            )
                        }
                        item {
                            FilterChip(
                                selected = state.statusFilter == ExpenseStatusFilter.APPROVED,
                                onClick = { onSelectStatusFilter(ExpenseStatusFilter.APPROVED) },
                                shape = MuhaasibShapeTokens.Pill,
                                label = { Text(stringResource(R.string.expenses_filter_approved), maxLines = 1, softWrap = false) },
                            )
                        }
                        item {
                            FilterChip(
                                selected = state.statusFilter == ExpenseStatusFilter.PENDING_APPROVAL,
                                onClick = { onSelectStatusFilter(ExpenseStatusFilter.PENDING_APPROVAL) },
                                shape = MuhaasibShapeTokens.Pill,
                                label = {
                                    val label = if (state.pendingApprovalCount > 0) {
                                        stringResource(R.string.expenses_filter_pending_count, state.pendingApprovalCount)
                                    } else {
                                        stringResource(R.string.expenses_filter_pending)
                                    }
                                    Text(label, maxLines = 1, softWrap = false)
                                },
                            )
                        }
                    }
                    IconButton(
                        onClick = onOpenFilters,
                        modifier = Modifier.size(48.dp),
                    ) {
                        Box(contentAlignment = Alignment.Center) {
                            Icon(
                                imageVector = Icons.Default.FilterList,
                                contentDescription = stringResource(R.string.action_filter),
                                tint = if (activeFilterCount > 0) {
                                    MaterialTheme.colorScheme.primary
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

            item(key = "date-range-row") {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Surface(
                        shape = MuhaasibShapeTokens.Pill,
                        color = MaterialTheme.colorScheme.surfaceContainerHigh,
                        modifier = Modifier
                            .clip(MuhaasibShapeTokens.Pill)
                            .clickable(onClick = onOpenDateRange),
                    ) {
                        Row(
                            modifier = Modifier.padding(horizontal = 12.dp, vertical = 8.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Default.CalendarMonth,
                                contentDescription = null,
                                tint = MaterialTheme.colorScheme.primary,
                                modifier = Modifier.size(16.dp),
                            )
                            Text(
                                text = dateRangeLabel,
                                style = MaterialTheme.typography.labelMedium.withTabularNumerals(),
                                fontWeight = FontWeight.Medium,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                    }
                    state.selectedCategoryFilter?.let { cat ->
                        StatusPill(text = cat, tone = StatusTone.PRIMARY)
                    }
                    if (!state.branchScoped) {
                        StatusPill(text = stringResource(R.string.expenses_branch_all), tone = StatusTone.INFO)
                    }
                }
            }

            if (state.isLoading && state.expenses.isEmpty() && state.pendingApprovals.isEmpty()) {
                item(key = "loading") {
                    SkeletonListPlaceholder(rowCount = 4)
                }
            } else if (state.statusFilter == ExpenseStatusFilter.PENDING_APPROVAL) {
                val pending = state.pendingApprovals
                val readyToPost = state.approvedApprovals.filter { req ->
                    val id = req.id?.trim().orEmpty()
                    id.isNotEmpty() && id !in state.usedApprovalIds
                }
                if (pending.isEmpty() && readyToPost.isEmpty()) {
                    item(key = "empty-pending") {
                        EmptyState(
                            illustrationRes = R.drawable.ic_empty_inbox,
                            title = stringResource(R.string.expenses_empty_pending),
                            message = stringResource(R.string.expenses_empty_subtitle),
                        )
                    }
                } else {
                    if (readyToPost.isNotEmpty()) {
                        item(key = "ready-header") {
                            Text(
                                text = stringResource(R.string.expenses_approved_ready_header),
                                style = MaterialTheme.typography.labelLarge,
                                fontWeight = FontWeight.SemiBold,
                                color = MaterialTheme.colorScheme.primary,
                                modifier = Modifier.padding(top = 4.dp),
                            )
                        }
                        items(readyToPost, key = { "approved-${it.id}" }) { approval ->
                            ExpenseApprovalCard(
                                approval = approval,
                                locale = locale,
                                todayLabel = todayLabel,
                                yesterdayLabel = yesterdayLabel,
                                isApproved = true,
                                isOwner = state.isOwner,
                                onPostExpense = { onOpenCreateFromApproval(approval) },
                            )
                        }
                        if (state.hasMoreApprovedApprovals) {
                            item(key = "load-more-approved-approvals") {
                                Box(
                                    modifier = Modifier.fillMaxWidth(),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    OutlinedButton(
                                        onClick = { onLoadMoreApprovals(ApprovalDecisions.APPROVED) },
                                        enabled = !state.isLoadingMoreApprovals,
                                        shape = MuhaasibShapeTokens.Pill,
                                        modifier = Modifier.heightIn(min = 48.dp),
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
                                style = MaterialTheme.typography.labelLarge,
                                fontWeight = FontWeight.SemiBold,
                                color = MaterialTheme.colorScheme.tertiary,
                                modifier = Modifier.padding(top = 4.dp),
                            )
                        }
                        items(pending, key = { "pending-${it.id}" }) { approval ->
                            ExpenseApprovalCard(
                                approval = approval,
                                locale = locale,
                                todayLabel = todayLabel,
                                yesterdayLabel = yesterdayLabel,
                                isApproved = false,
                                isOwner = state.isOwner,
                                onPostExpense = {},
                            )
                        }
                        if (state.hasMorePendingApprovals) {
                            item(key = "load-more-pending-approvals") {
                                Box(
                                    modifier = Modifier.fillMaxWidth(),
                                    contentAlignment = Alignment.Center,
                                ) {
                                    OutlinedButton(
                                        onClick = { onLoadMoreApprovals(ApprovalDecisions.PENDING) },
                                        enabled = !state.isLoadingMoreApprovals,
                                        shape = MuhaasibShapeTokens.Pill,
                                        modifier = Modifier.heightIn(min = 48.dp),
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
                        val semantic = MuhaasibThemeTokens.semanticColors
                        Surface(
                            shape = MaterialTheme.shapes.medium,
                            color = semantic.warningContainer,
                            contentColor = semantic.onWarningContainer,
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(MaterialTheme.shapes.medium)
                                .clickable { onSelectStatusFilter(ExpenseStatusFilter.PENDING_APPROVAL) },
                        ) {
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(horizontal = 14.dp, vertical = 10.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                Icon(
                                    imageVector = Icons.Default.HourglassTop,
                                    contentDescription = null,
                                    modifier = Modifier.size(18.dp),
                                )
                                Text(
                                    text = stringResource(R.string.expenses_pending_banner, state.pendingApprovalCount),
                                    style = MaterialTheme.typography.bodySmall,
                                    fontWeight = FontWeight.Medium,
                                )
                            }
                        }
                    }
                }

                if (displayedExpenses.isEmpty()) {
                    item(key = "empty-expenses") {
                        EmptyState(
                            illustrationRes = R.drawable.ic_empty_accounts,
                            title = stringResource(R.string.expenses_empty_list),
                            message = stringResource(R.string.expenses_empty_subtitle),
                        )
                    }
                } else {
                    items(displayedExpenses, key = { it.id }) { expense ->
                        ExpenseRowCard(
                            expense = expense,
                            locale = locale,
                            todayLabel = todayLabel,
                            yesterdayLabel = yesterdayLabel,
                            onClick = { onOpenExpenseDetail(expense) },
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
                                OutlinedButton(
                                    onClick = onLoadMore,
                                    enabled = !state.isLoadingMore,
                                    shape = MuhaasibShapeTokens.Pill,
                                    modifier = Modifier.heightIn(min = 48.dp),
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
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun MonthlyTotalSummaryCard(
    state: ExpensesUiState,
    locale: Locale,
    activeBranchName: String?,
    onRefresh: () -> Unit,
    onOpenPending: () -> Unit,
) {
    val total = state.monthlyTotal
    val monthLabel = if (total != null && total.month in 1..12) {
        MuhaasibDateFormatters.friendlyMonthYear(total.year, total.month, locale = locale)
    } else {
        stringResource(R.string.expenses_monthly_total_label)
    }
    val breakdownResult = remember(state.expenses, state.selectedCategoryFilter, state.hasMore, total) {
        if (state.selectedCategoryFilter != null) {
            null
        } else {
            val filtered = if (total != null && total.month in 1..12) {
                state.expenses.filter { e ->
                    runCatching { LocalDate.parse(e.expenseDate.take(10)) }
                        .getOrNull()
                        ?.let { it.year == total.year && it.monthValue == total.month }
                        ?: false
                }
            } else {
                state.expenses
            }
            val grouped = filtered
                .groupBy { it.category.ifBlank { "Other" } }
                .mapValues { (_, items) -> items.fold(BigDecimal.ZERO) { acc, e -> acc.add(e.amount) } }
                .entries
                .filter { it.value > BigDecimal.ZERO }
                .sortedByDescending { it.value }
            val grand = grouped.fold(BigDecimal.ZERO) { acc, e -> acc.add(e.value) }
            if (grand <= BigDecimal.ZERO) null
            else Triple(
                grouped.take(4).map { (name, amt) ->
                    name to amt.divide(grand, 4, RoundingMode.HALF_UP).toFloat()
                },
                grand,
                total == null || state.hasMore || grand.compareTo(total.totalAmount) != 0,
            )
        }
    }
    val breakdown = breakdownResult?.first.orEmpty()
    val breakdownIsPartial = breakdownResult?.third == true
    val cs = MaterialTheme.colorScheme
    val sem = MuhaasibThemeTokens.semanticColors
    val segmentColors = listOf(cs.primary, cs.secondary, sem.warning, sem.info)

    Surface(
        shape = MuhaasibShapeTokens.HeroCard,
        color = cs.primaryContainer,
        contentColor = cs.onPrimaryContainer,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(18.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.Top,
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                    Text(
                        text = stringResource(R.string.expenses_monthly_summary_title, monthLabel),
                        style = MaterialTheme.typography.labelMedium,
                        color = cs.onPrimaryContainer.copy(alpha = 0.85f),
                    )
                    CurrencyText(
                        amount = total?.totalAmount,
                        style = MaterialTheme.typography.displaySmall,
                        color = cs.onPrimaryContainer,
                    )
                    val scopeLabel = if (state.branchScoped && !activeBranchName.isNullOrBlank()) {
                        activeBranchName
                    } else {
                        stringResource(R.string.expenses_branch_all)
                    }
                    Text(
                        text = scopeLabel,
                        style = MaterialTheme.typography.bodySmall,
                        color = cs.onPrimaryContainer.copy(alpha = 0.8f),
                    )
                }
                IconButton(
                    onClick = onRefresh,
                    enabled = !state.isLoading,
                    modifier = Modifier.size(48.dp),
                ) {
                    if (state.isLoading) {
                        MuhaasibLoadingIndicator(size = 20.dp)
                    } else {
                        Icon(
                            imageVector = Icons.Default.Refresh,
                            contentDescription = stringResource(R.string.action_refresh),
                            tint = cs.onPrimaryContainer,
                        )
                    }
                }
            }

            if (breakdown.isNotEmpty()) {
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    if (breakdownIsPartial) {
                        Text(
                            text = stringResource(R.string.kpi_scope_loaded),
                            style = MaterialTheme.typography.labelSmall,
                            color = cs.onPrimaryContainer.copy(alpha = 0.78f),
                        )
                    }
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(8.dp)
                            .clip(MuhaasibShapeTokens.Pill)
                            .background(cs.onPrimaryContainer.copy(alpha = 0.12f)),
                        horizontalArrangement = Arrangement.spacedBy(2.dp),
                    ) {
                        breakdown.forEachIndexed { idx, (_, fraction) ->
                            Box(
                                modifier = Modifier
                                    .weight(fraction.coerceAtLeast(0.03f))
                                    .fillMaxHeight()
                                    .background(segmentColors[idx % segmentColors.size]),
                            )
                        }
                    }
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        breakdown.forEachIndexed { idx, (label, fraction) ->
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(4.dp),
                            ) {
                                Box(
                                    modifier = Modifier
                                        .size(8.dp)
                                        .clip(CircleShape)
                                        .background(segmentColors[idx % segmentColors.size]),
                                )
                                Text(
                                    text = "$label ${(fraction * 100).toInt()}%",
                                    style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                    color = cs.onPrimaryContainer.copy(alpha = 0.9f),
                                )
                            }
                        }
                    }
                }
            }

            if (state.pendingApprovalCount > 0) {
                TextButton(
                    onClick = onOpenPending,
                    modifier = Modifier.padding(top = 0.dp),
                ) {
                    Text(
                        stringResource(R.string.expenses_pending_banner, state.pendingApprovalCount),
                        color = cs.onPrimaryContainer,
                        fontWeight = FontWeight.SemiBold,
                    )
                }
            }
        }
    }
}

@Composable
private fun ExpenseRowCard(
    expense: ExpenseDto,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    onClick: () -> Unit,
) {
    val isOwnerApproved = !expense.approvalRequestId.isNullOrBlank()
    val dateLabel = MuhaasibDateFormatters.friendlyDate(
        isoDate = expense.expenseDate,
        locale = locale,
        todayLabel = todayLabel,
        yesterdayLabel = yesterdayLabel,
    )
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
                    text = expense.description.ifBlank { expense.category },
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f),
                )
                Spacer(Modifier.width(8.dp))
                CurrencyText(
                    amount = expense.amount,
                    style = MaterialTheme.typography.titleMedium,
                    color = MaterialTheme.colorScheme.primary,
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = "${expense.category} • $dateLabel • ${expense.paymentMode}",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f),
                )
                StatusPill(
                    text = stringResource(
                        if (isOwnerApproved) R.string.expenses_badge_owner_approved
                        else R.string.expenses_badge_approved,
                    ),
                    tone = if (isOwnerApproved) StatusTone.INFO else StatusTone.SUCCESS,
                )
            }
            if (!expense.notes.isNullOrBlank()) {
                Text(
                    text = expense.notes,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
    }
}

@Composable
private fun ExpenseApprovalCard(
    approval: ApprovalRequestDto,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    isApproved: Boolean,
    isOwner: Boolean,
    onPostExpense: () -> Unit,
) {
    val metadata = remember(approval.metadataJson) { ExpenseApprovalMetadata.parseOrNull(approval.metadataJson) }
    val semantic = MuhaasibThemeTokens.semanticColors
    Surface(
        shape = MaterialTheme.shapes.large,
        color = if (isApproved) {
            semantic.successContainer.copy(alpha = 0.45f)
        } else {
            semantic.warningContainer.copy(alpha = 0.45f)
        },
        modifier = Modifier.fillMaxWidth(),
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
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    modifier = Modifier.weight(1f),
                ) {
                    Icon(
                        imageVector = if (isApproved) Icons.Default.CheckCircle else Icons.Default.HourglassTop,
                        contentDescription = null,
                        tint = if (isApproved) semantic.success else semantic.warning,
                        modifier = Modifier.size(20.dp),
                    )
                    Text(
                        text = metadata?.description?.takeIf { it.isNotBlank() }
                            ?: approval.requestReason?.takeIf { it.isNotBlank() }
                            ?: stringResource(R.string.approvals_op_expense),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )
                }
                CurrencyText(
                    amount = approval.requestedValue,
                    style = MaterialTheme.typography.titleMedium,
                )
            }
            val detailParts = buildList {
                metadata?.category?.takeIf { it.isNotBlank() }?.let(::add)
                metadata?.expenseDate?.takeIf { it.isNotBlank() }?.let {
                    add(MuhaasibDateFormatters.friendlyDate(it, locale = locale, todayLabel = todayLabel, yesterdayLabel = yesterdayLabel))
                }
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
                StatusPill(
                    text = stringResource(
                        if (isApproved) R.string.expenses_badge_approved_ready
                        else R.string.expenses_badge_pending_approval,
                    ),
                    tone = if (isApproved) StatusTone.SUCCESS else StatusTone.WARNING,
                )
                if (isApproved && !isOwner) {
                    Button(
                        onClick = onPostExpense,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.expenses_post_from_approval), maxLines = 1, softWrap = false)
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
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 12.dp, bottom = 96.dp),
        verticalArrangement = Arrangement.spacedBy(2.dp),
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
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(bottom = 6.dp),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = stringResource(R.string.expenses_categories_header),
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.SemiBold,
                )
                IconButton(
                    onClick = onRefresh,
                    enabled = !state.isCategoriesLoading,
                    modifier = Modifier.size(48.dp),
                ) {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }
        }
        if (state.isCategoriesLoading && state.categories.isEmpty()) {
            item(key = "cat-loading") {
                SkeletonListPlaceholder(rowCount = 4)
            }
        } else if (state.categories.isEmpty()) {
            item(key = "cat-empty") {
                EmptyState(
                    illustrationRes = R.drawable.ic_empty_inbox,
                    title = stringResource(R.string.expenses_categories_empty),
                    message = stringResource(R.string.expenses_empty_subtitle),
                )
            }
        } else {
            itemsIndexed(state.categories, key = { _, it -> it.id ?: it.name.orEmpty() }) { index, category ->
                val isActive = category.isActive == true
                GroupedListItem(
                    title = category.name.orEmpty(),
                    subtitle = stringResource(
                        if (isActive) R.string.expenses_category_active else R.string.expenses_category_inactive,
                    ),
                    index = index,
                    count = state.categories.size,
                    showChevron = false,
                    enabled = isActive,
                    trailingContent = {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            IconButton(
                                onClick = { onOpenEditCategory(category) },
                                enabled = !state.isSubmitting,
                                modifier = Modifier.size(48.dp),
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
                    },
                )
            }
        }
    }
}
