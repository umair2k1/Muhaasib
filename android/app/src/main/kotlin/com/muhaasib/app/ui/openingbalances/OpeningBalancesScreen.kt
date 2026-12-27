package com.muhaasib.app.ui.openingbalances

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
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
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.filled.ErrorOutline
import androidx.compose.material.icons.filled.Info
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.UploadFile
import androidx.compose.material.icons.filled.Warning
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.PrimaryScrollableTabRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.ImportResult
import com.muhaasib.app.api.generated.models.OpeningBalanceBatchDetailDto
import com.muhaasib.app.api.generated.models.OpeningBalanceBatchSummaryDto
import com.muhaasib.app.api.generated.models.OpeningBalanceCategoryReconciliationDto
import com.muhaasib.app.api.generated.models.OpeningBalanceJournalEntryDto
import com.muhaasib.app.api.generated.models.OpeningBalanceReconciliationReportDto
import com.muhaasib.app.api.generated.models.OpeningBalanceStagedLineDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.data.repository.OpeningBalanceAccountSides
import com.muhaasib.app.data.repository.OpeningBalanceBatchStatuses
import com.muhaasib.app.data.repository.OpeningBalanceCategories
import com.muhaasib.app.data.repository.OpeningBalanceLimits
import com.muhaasib.app.data.repository.OpeningBalanceSourceFormats
import com.muhaasib.app.data.repository.SupplierDto
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.MuhaasibLinearLoadingIndicator
import com.muhaasib.app.ui.components.StatusChip
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.MuhaasibThemeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import kotlinx.coroutines.launch
import java.math.BigDecimal
import java.math.RoundingMode

private val OPENING_BALANCE_PICKER_MIMES = arrayOf(
    "text/csv",
    "text/comma-separated-values",
    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    "application/octet-stream",
    "*/*",
)

private val CSV_PICKER_MIMES = arrayOf(
    "text/csv",
    "text/comma-separated-values",
    "text/plain",
    "*/*",
)

@Composable
fun OpeningBalancesScreen(
    state: OpeningBalancesUiState,
    onSelectTab: (OpeningBalancesTab) -> Unit,
    onSelectWizardStep: (OpeningBalanceWizardStep) -> Unit,
    onRefresh: () -> Unit,
    onSetAsOfDate: (String) -> Unit,
    onSetControlTotal: (String, String) -> Unit,
    onSaveSession: () -> Unit,
    onDownloadCombinedTemplate: () -> Unit,
    onDownloadCategoryTemplate: (String, String) -> Unit,
    onSelectCategory: (String) -> Unit,
    onSetEntryMode: (OpeningBalanceEntryMode) -> Unit,
    onSetSelectedFile: (SelectedImportFile?) -> Unit,
    onReportFileError: (ApiError) -> Unit,
    onStageSelectedFile: () -> Unit,
    onAddManualRow: () -> Unit,
    onRemoveManualRow: (String) -> Unit,
    onUpdateManualRowField: (String, String, String) -> Unit,
    onStageManualRows: () -> Unit,
    onSetBatchCategoryFilter: (String?) -> Unit,
    onSetBatchStatusFilter: (String?) -> Unit,
    onOpenBatchDetail: (String) -> Unit,
    onCloseBatchDetail: () -> Unit,
    onRequestCommitBatch: (OpeningBalanceBatchSummaryDto) -> Unit,
    onRequestDiscardBatch: (OpeningBalanceBatchSummaryDto) -> Unit,
    onSetSignOffNotes: (String) -> Unit,
    onRequestSignOff: () -> Unit,
    onSetJournalCategoryFilter: (String?) -> Unit,
    onOpenJournalForBatch: (String) -> Unit,
    onClearJournalBatchFilter: () -> Unit,
    onSelectSupplier: (String) -> Unit,
    onSetSupplierInvoiceNo: (String) -> Unit,
    onSetSupplierInvoiceDate: (String) -> Unit,
    onSetSupplierSourceRef: (String) -> Unit,
    onAddSupplierInvoiceLine: () -> Unit,
    onRemoveSupplierInvoiceLine: (String) -> Unit,
    onUpdateSupplierInvoiceLine: (String, (SupplierInvoiceLineDraft) -> SupplierInvoiceLineDraft) -> Unit,
    onLoadSupplierInvoiceCsv: (String, ByteArray) -> Unit,
    onRequestSupplierImport: () -> Unit,
    onRecheckPendingSupplierImport: () -> Unit,
    onConfirmPending: () -> Unit,
    onDismissConfirmation: () -> Unit,
    onOpenEmployeeAdvances: () -> Unit,
    onDismissStatusError: () -> Unit,
    onDismissBatchesError: () -> Unit,
    onDismissBatchDetailError: () -> Unit,
    onDismissReconciliationError: () -> Unit,
    onDismissJournalError: () -> Unit,
    onDismissSuppliersError: () -> Unit,
    onDismissSupplierImportError: () -> Unit,
    onDismissActionError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    if (!state.isOwner) {
        Box(
            modifier = modifier
                .fillMaxSize()
                .padding(16.dp),
            contentAlignment = Alignment.Center,
        ) {
            Surface(
                shape = MuhaasibShapeTokens.HeroCard,
                color = MaterialTheme.colorScheme.surfaceContainerLow,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(
                    modifier = Modifier.padding(24.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                ) {
                    Icon(
                        imageVector = Icons.Default.Lock,
                        contentDescription = null,
                        tint = MaterialTheme.colorScheme.primary,
                        modifier = Modifier.size(36.dp),
                    )
                    Text(
                        text = stringResource(R.string.ob_owner_only_title),
                        style = MaterialTheme.typography.titleMedium,
                        fontWeight = FontWeight.Bold,
                    )
                    Text(
                        text = stringResource(R.string.ob_owner_only_message),
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
        }
        return
    }

    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var obPickToken by remember { mutableLongStateOf(0L) }
    var isReadingObFile by remember { mutableStateOf(false) }
    var supplierCsvPickToken by remember { mutableLongStateOf(0L) }
    var isReadingSupplierCsv by remember { mutableStateOf(false) }

    val obFileLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.OpenDocument(),
    ) { uri ->
        if (uri == null) return@rememberLauncherForActivityResult
        val token = ++obPickToken
        isReadingObFile = true
        scope.launch {
            try {
                val res = OpeningBalanceFileHelper.readPickedDocument(context, uri)
                if (token != obPickToken) return@launch
                when (res) {
                    is AppResult.Success -> onSetSelectedFile(
                        SelectedImportFile(
                            fileName = res.value.fileName,
                            contentType = res.value.contentType,
                            bytes = res.value.bytes,
                        ),
                    )
                    is AppResult.Failure -> onReportFileError(res.error)
                }
            } finally {
                if (token == obPickToken) {
                    isReadingObFile = false
                }
            }
        }
    }

    val supplierCsvLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.OpenDocument(),
    ) { uri ->
        if (uri == null) return@rememberLauncherForActivityResult
        val token = ++supplierCsvPickToken
        isReadingSupplierCsv = true
        scope.launch {
            try {
                val res = OpeningBalanceFileHelper.readPickedDocument(context, uri)
                if (token != supplierCsvPickToken) return@launch
                when (res) {
                    is AppResult.Success -> onLoadSupplierInvoiceCsv(res.value.fileName, res.value.bytes)
                    is AppResult.Failure -> onReportFileError(res.error)
                }
            } finally {
                if (token == supplierCsvPickToken) {
                    isReadingSupplierCsv = false
                }
            }
        }
    }

    val isLoadingAny = state.isLoadingStatus || state.isLoadingBatches || state.isLoadingBatchDetail ||
        state.isLoadingReconciliation || state.isLoadingJournal || state.isLoadingSuppliers ||
        state.isBusyMutating || state.isDownloadingTemplate || isReadingObFile || isReadingSupplierCsv

    Column(modifier = modifier.fillMaxSize()) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            val statusLabel = if (state.onboardingCompleted) {
                stringResource(R.string.ob_status_completed)
            } else {
                stringResource(R.string.ob_status_draft)
            }
            com.muhaasib.app.ui.components.StatusPill(
                text = statusLabel,
                tone = if (state.onboardingCompleted) {
                    com.muhaasib.app.ui.components.StatusTone.SUCCESS
                } else {
                    com.muhaasib.app.ui.components.StatusTone.NEUTRAL
                },
                showDot = true,
            )
            IconButton(onClick = onRefresh, enabled = !isLoadingAny) {
                Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
            }
        }

        if (isLoadingAny) {
            MuhaasibLinearLoadingIndicator()
        }

        PrimaryScrollableTabRow(
            selectedTabIndex = state.selectedTab.ordinal,
            edgePadding = 12.dp,
        ) {
            OpeningBalancesTab.entries.forEach { tab ->
                Tab(
                    selected = state.selectedTab == tab,
                    onClick = { onSelectTab(tab) },
                    text = {
                        Text(
                            text = stringResource(
                                when (tab) {
                                    OpeningBalancesTab.WIZARD -> R.string.ob_tab_wizard
                                    OpeningBalancesTab.BATCHES -> R.string.ob_tab_batches
                                    OpeningBalancesTab.RECONCILIATION -> R.string.ob_tab_reconciliation
                                    OpeningBalancesTab.JOURNAL -> R.string.ob_tab_journal
                                    OpeningBalancesTab.SUPPLIER_IMPORT -> R.string.ob_tab_supplier_import
                                },
                            ),
                        )
                    },
                )
            }
        }

        LazyColumn(
            modifier = Modifier
                .fillMaxSize()
                .padding(horizontal = 12.dp, vertical = 8.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            if (state.onboardingCompleted) {
                item(key = "onboarding-locked") {
                    Surface(
                        shape = MaterialTheme.shapes.large,
                        color = MaterialTheme.colorScheme.primaryContainer,
                        contentColor = MaterialTheme.colorScheme.onPrimaryContainer,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Row(
                            modifier = Modifier.padding(12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Icon(
                                Icons.Default.Lock,
                                contentDescription = null,
                                tint = MaterialTheme.colorScheme.onPrimaryContainer,
                            )
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    text = stringResource(R.string.ob_onboarding_completed_banner),
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onPrimaryContainer,
                                )
                                val signedAt = state.session?.signedOffAt?.toString()
                                if (!signedAt.isNullOrBlank()) {
                                    Text(
                                        text = stringResource(R.string.ob_signed_off_at_format, signedAt),
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.onPrimaryContainer,
                                    )
                                }
                            }
                        }
                    }
                }
            }

            if (state.actionError != null) {
                item(key = "action-error") {
                    ApiErrorBanner(
                        error = state.actionError,
                        onDismiss = onDismissActionError,
                        screenContext = "Opening Balances",
                    )
                }
            }

            when (state.selectedTab) {
                OpeningBalancesTab.WIZARD -> {
                    item(key = "wizard-stepper") {
                        WizardStepper(
                            currentStep = state.wizardStep,
                            onSelectStep = onSelectWizardStep,
                        )
                    }
                    when (state.wizardStep) {
                        OpeningBalanceWizardStep.READINESS_AND_SESSION -> {
                            if (state.statusError != null) {
                                item(key = "status-error") {
                                    ApiErrorBanner(
                                        error = state.statusError,
                                        onDismiss = onDismissStatusError,
                                        screenContext = "Opening Balances / Status",
                                    )
                                }
                            }
                            item(key = "readiness-card") {
                                ReadinessCard(
                                    state = state,
                                    onDownloadCombinedTemplate = onDownloadCombinedTemplate,
                                    onOpenEmployeeAdvances = onOpenEmployeeAdvances,
                                )
                            }
                            item(key = "session-card") {
                                SessionConfigCard(
                                    state = state,
                                    onSetAsOfDate = onSetAsOfDate,
                                    onSetControlTotal = onSetControlTotal,
                                    onSaveSession = onSaveSession,
                                    onNextStep = { onSelectWizardStep(OpeningBalanceWizardStep.CATEGORY_ENTRY) },
                                )
                            }
                        }
                        OpeningBalanceWizardStep.CATEGORY_ENTRY -> {
                            item(key = "category-entry-card") {
                                CategoryEntryCard(
                                    state = state,
                                    isReadingFile = isReadingObFile,
                                    onSelectCategory = onSelectCategory,
                                    onDownloadCategoryTemplate = onDownloadCategoryTemplate,
                                    onSetEntryMode = onSetEntryMode,
                                    onPickFile = { obFileLauncher.launch(OPENING_BALANCE_PICKER_MIMES) },
                                    onStageSelectedFile = onStageSelectedFile,
                                    onAddManualRow = onAddManualRow,
                                    onRemoveManualRow = onRemoveManualRow,
                                    onUpdateManualRowField = onUpdateManualRowField,
                                    onStageManualRows = onStageManualRows,
                                    onBack = { onSelectWizardStep(OpeningBalanceWizardStep.READINESS_AND_SESSION) },
                                    onNext = { onSelectWizardStep(OpeningBalanceWizardStep.RECONCILE_AND_SIGNOFF) },
                                )
                            }
                            if (state.batchDetailError != null) {
                                item(key = "wizard-detail-error") {
                                    ApiErrorBanner(
                                        error = state.batchDetailError,
                                        onDismiss = onDismissBatchDetailError,
                                        screenContext = "Opening Balances / Batch Preview",
                                    )
                                }
                            }
                            val detail = state.selectedBatchDetail
                            if (detail != null) {
                                item(key = "wizard-batch-detail") {
                                    BatchDetailCard(
                                        detail = detail,
                                        onboardingCompleted = state.onboardingCompleted,
                                        isBusy = state.isCommittingBatch || state.isDiscardingBatch,
                                        onClose = onCloseBatchDetail,
                                        onRequestCommit = onRequestCommitBatch,
                                        onRequestDiscard = onRequestDiscardBatch,
                                        onViewJournal = onOpenJournalForBatch,
                                    )
                                }
                            }
                        }
                        OpeningBalanceWizardStep.RECONCILE_AND_SIGNOFF -> {
                            if (state.reconciliationError != null) {
                                item(key = "wizard-recon-error") {
                                    ApiErrorBanner(
                                        error = state.reconciliationError,
                                        onDismiss = onDismissReconciliationError,
                                        screenContext = "Opening Balances / Reconciliation",
                                    )
                                }
                            }
                            item(key = "wizard-recon-section") {
                                ReconciliationSection(
                                    report = state.reconciliation,
                                    onboardingCompleted = state.onboardingCompleted,
                                    signOffNotes = state.signOffNotesInput,
                                    isSigningOff = state.isSigningOff,
                                    onSetSignOffNotes = onSetSignOffNotes,
                                    onRequestSignOff = onRequestSignOff,
                                    onBack = { onSelectWizardStep(OpeningBalanceWizardStep.CATEGORY_ENTRY) },
                                )
                            }
                        }
                    }
                }

                OpeningBalancesTab.BATCHES -> {
                    if (state.batchesError != null) {
                        item(key = "batches-error") {
                            ApiErrorBanner(
                                error = state.batchesError,
                                onDismiss = onDismissBatchesError,
                                screenContext = "Opening Balances / Batches",
                            )
                        }
                    }
                    item(key = "batch-filters") {
                        BatchFiltersCard(
                            statusFilter = state.batchStatusFilter,
                            categoryFilter = state.batchCategoryFilter,
                            onSetStatus = onSetBatchStatusFilter,
                            onSetCategory = onSetBatchCategoryFilter,
                        )
                    }
                    if (state.batchDetailError != null) {
                        item(key = "batches-detail-error") {
                            ApiErrorBanner(
                                error = state.batchDetailError,
                                onDismiss = onDismissBatchDetailError,
                                screenContext = "Opening Balances / Batch Preview",
                            )
                        }
                    }
                    val detail = state.selectedBatchDetail
                    if (detail != null) {
                        item(key = "batches-detail") {
                            BatchDetailCard(
                                detail = detail,
                                onboardingCompleted = state.onboardingCompleted,
                                isBusy = state.isCommittingBatch || state.isDiscardingBatch,
                                onClose = onCloseBatchDetail,
                                onRequestCommit = onRequestCommitBatch,
                                onRequestDiscard = onRequestDiscardBatch,
                                onViewJournal = onOpenJournalForBatch,
                            )
                        }
                    }
                    if (state.batches.isEmpty() && !state.isLoadingBatches) {
                        item(key = "batches-empty") {
                            EmptyStateCard(stringResource(R.string.ob_batches_empty))
                        }
                    } else {
                        itemsIndexed(state.batches, key = { idx, it -> it.id ?: "b-$idx-${it.batchNumber.orEmpty()}" }) { _, batch ->
                            BatchSummaryCard(
                                batch = batch,
                                onClick = { batch.id?.let(onOpenBatchDetail) },
                            )
                        }
                    }
                }

                OpeningBalancesTab.RECONCILIATION -> {
                    if (state.reconciliationError != null) {
                        item(key = "recon-error") {
                            ApiErrorBanner(
                                error = state.reconciliationError,
                                onDismiss = onDismissReconciliationError,
                                screenContext = "Opening Balances / Reconciliation",
                            )
                        }
                    }
                    item(key = "recon-section") {
                        ReconciliationSection(
                            report = state.reconciliation,
                            onboardingCompleted = state.onboardingCompleted,
                            signOffNotes = state.signOffNotesInput,
                            isSigningOff = state.isSigningOff,
                            onSetSignOffNotes = onSetSignOffNotes,
                            onRequestSignOff = onRequestSignOff,
                            onBack = null,
                        )
                    }
                }

                OpeningBalancesTab.JOURNAL -> {
                    if (state.journalError != null) {
                        item(key = "journal-error") {
                            ApiErrorBanner(
                                error = state.journalError,
                                onDismiss = onDismissJournalError,
                                screenContext = "Opening Balances / Journal",
                            )
                        }
                    }
                    item(key = "journal-filters") {
                        JournalFiltersCard(
                            categoryFilter = state.journalCategoryFilter,
                            batchIdFilter = state.journalBatchIdFilter,
                            onSetCategory = onSetJournalCategoryFilter,
                            onClearBatchFilter = onClearJournalBatchFilter,
                        )
                    }
                    if (state.journalEntries.isEmpty() && !state.isLoadingJournal) {
                        item(key = "journal-empty") {
                            EmptyStateCard(
                                message = stringResource(R.string.ob_journal_empty),
                                subtitle = stringResource(R.string.ob_journal_empty_subtitle),
                            )
                        }
                    } else {
                        itemsIndexed(state.journalEntries, key = { idx, it -> it.id ?: "j-$idx-${it.batchId.orEmpty()}-${it.accountCode.orEmpty()}" }) { _, entry ->
                            JournalEntryCard(entry = entry)
                        }
                    }
                }

                OpeningBalancesTab.SUPPLIER_IMPORT -> {
                    if (state.suppliersError != null) {
                        item(key = "si-suppliers-error") {
                            ApiErrorBanner(
                                error = state.suppliersError,
                                onDismiss = onDismissSuppliersError,
                                screenContext = "Supplier Invoice Import / Suppliers",
                            )
                        }
                    }
                    if (state.supplierImportError != null) {
                        item(key = "si-import-error") {
                            ApiErrorBanner(
                                error = state.supplierImportError,
                                onDismiss = onDismissSupplierImportError,
                                screenContext = "Supplier Invoice Import",
                            )
                        }
                    }
                    item(key = "si-form") {
                        SupplierInvoiceImportCard(
                            state = state,
                            isReadingCsv = isReadingSupplierCsv,
                            onSelectSupplier = onSelectSupplier,
                            onSetInvoiceNo = onSetSupplierInvoiceNo,
                            onSetInvoiceDate = onSetSupplierInvoiceDate,
                            onSetSourceRef = onSetSupplierSourceRef,
                            onPickCsv = { supplierCsvLauncher.launch(CSV_PICKER_MIMES) },
                            onAddLine = onAddSupplierInvoiceLine,
                            onRemoveLine = onRemoveSupplierInvoiceLine,
                            onUpdateLine = onUpdateSupplierInvoiceLine,
                            onSubmit = onRequestSupplierImport,
                        )
                    }
                    val importResult = state.lastSupplierImportResult
                    if (importResult != null) {
                        item(key = "si-result") {
                            SupplierImportResultCard(
                                result = importResult,
                                isBusy = state.isImportingSupplierInvoice,
                                onRecheckPending = onRecheckPendingSupplierImport,
                            )
                        }
                    }
                }
            }
        }
    }

    val pending = state.pendingConfirmation
    if (pending != null) {
        OpeningBalanceConfirmationSheet(
            confirmation = pending,
            onConfirm = onConfirmPending,
            onDismiss = onDismissConfirmation,
        )
    }
}

@Composable
private fun WizardStepper(
    currentStep: OpeningBalanceWizardStep,
    onSelectStep: (OpeningBalanceWizardStep) -> Unit,
) {
    val steps = OpeningBalanceWizardStep.entries
    Surface(
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.surfaceContainerLow,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 12.dp, vertical = 14.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            steps.forEachIndexed { idx, step ->
                val isCurrent = step == currentStep
                val isCompleted = idx < currentStep.ordinal
                val labelRes = when (step) {
                    OpeningBalanceWizardStep.READINESS_AND_SESSION -> R.string.ob_step_1_title
                    OpeningBalanceWizardStep.CATEGORY_ENTRY -> R.string.ob_step_2_title
                    OpeningBalanceWizardStep.RECONCILE_AND_SIGNOFF -> R.string.ob_step_3_title
                }
                val sem = MuhaasibThemeTokens.semanticColors
                val circleBg = when {
                    isCurrent -> MaterialTheme.colorScheme.primary
                    isCompleted -> sem.success
                    else -> MaterialTheme.colorScheme.surfaceContainerHighest
                }
                val circleFg = when {
                    isCurrent -> MaterialTheme.colorScheme.onPrimary
                    isCompleted -> sem.onSuccess
                    else -> MaterialTheme.colorScheme.onSurfaceVariant
                }
                Column(
                    modifier = Modifier
                        .weight(1f)
                        .clip(MaterialTheme.shapes.medium)
                        .selectable(selected = isCurrent, onClick = { onSelectStep(step) })
                        .padding(vertical = 4.dp, horizontal = 2.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    Box(
                        modifier = Modifier
                            .size(28.dp)
                            .clip(CircleShape)
                            .background(circleBg),
                        contentAlignment = Alignment.Center,
                    ) {
                        if (isCompleted) {
                            Icon(
                                imageVector = Icons.Default.CheckCircle,
                                contentDescription = null,
                                tint = circleFg,
                                modifier = Modifier.size(18.dp),
                            )
                        } else {
                            Text(
                                text = (idx + 1).toString(),
                                style = MaterialTheme.typography.labelMedium.withTabularNumerals(),
                                fontWeight = FontWeight.Bold,
                                color = circleFg,
                            )
                        }
                    }
                    Text(
                        text = stringResource(labelRes),
                        style = MaterialTheme.typography.labelSmall,
                        fontWeight = if (isCurrent) FontWeight.Bold else FontWeight.Medium,
                        color = if (isCurrent) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
                if (idx < steps.lastIndex) {
                    Box(
                        modifier = Modifier
                            .width(18.dp)
                            .height(2.dp)
                            .background(
                                if (idx < currentStep.ordinal) sem.success
                                else MaterialTheme.colorScheme.outlineVariant,
                            ),
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ReadinessCard(
    state: OpeningBalancesUiState,
    onDownloadCombinedTemplate: () -> Unit,
    onOpenEmployeeAdvances: () -> Unit,
) {
    val readiness = state.status?.readiness
    Surface(
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.surfaceContainerLow,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(
            modifier = Modifier.padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = stringResource(R.string.ob_readiness_title),
                style = MaterialTheme.typography.titleMedium,
                fontWeight = FontWeight.Bold,
            )
            if (readiness != null) {
                val checklist = listOf(
                    stringResource(R.string.ob_readiness_branches) to (readiness.activeBranchCount ?: 0),
                    stringResource(R.string.ob_readiness_shops) to (readiness.activeShopCount ?: 0),
                    stringResource(R.string.ob_readiness_godowns) to (readiness.activeWarehouseCount ?: 0),
                    stringResource(R.string.ob_readiness_users) to (readiness.userCount ?: 0),
                    stringResource(R.string.ob_readiness_owners) to (readiness.ownerCount ?: 0),
                    stringResource(R.string.ob_readiness_devices) to (readiness.approvedDeviceCount ?: 0),
                    stringResource(R.string.ob_readiness_customers) to (readiness.customerCount ?: 0),
                    stringResource(R.string.ob_readiness_suppliers) to (readiness.supplierCount ?: 0),
                    stringResource(R.string.ob_readiness_products) to (readiness.productCount ?: 0),
                    stringResource(R.string.ob_readiness_accounts) to (readiness.financialAccountCount ?: 0),
                )
                checklist.chunked(2).forEach { pair ->
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        pair.forEach { (label, count) ->
                            ReadinessCheckTile(
                                label = label,
                                count = count,
                                modifier = Modifier.weight(1f),
                            )
                        }
                        if (pair.size == 1) Spacer(Modifier.weight(1f))
                    }
                }
            }
            state.status?.let { s ->
                HorizontalDivider()
                Text(
                    text = stringResource(R.string.ob_batch_counts_title),
                    style = MaterialTheme.typography.labelLarge,
                    fontWeight = FontWeight.SemiBold,
                )
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    StatusPill(text = "${stringResource(R.string.ob_count_staged)}: ${s.stagedBatchCount ?: 0}", tone = StatusTone.WARNING)
                    StatusPill(text = "${stringResource(R.string.ob_count_posted)}: ${s.postedBatchCount ?: 0}", tone = StatusTone.SUCCESS)
                    StatusPill(text = "${stringResource(R.string.ob_count_discarded)}: ${s.discardedBatchCount ?: 0}", tone = StatusTone.NEUTRAL)
                }
            }
            OutlinedButton(
                onClick = onDownloadCombinedTemplate,
                enabled = !state.isDownloadingTemplate,
                shape = MuhaasibShapeTokens.Pill,
                modifier = Modifier
                    .fillMaxWidth()
                    .heightIn(min = 48.dp),
            ) {
                Icon(Icons.Default.Download, contentDescription = null, modifier = Modifier.size(18.dp))
                Spacer(Modifier.width(6.dp))
                Text(stringResource(R.string.ob_download_combined_template))
            }
            if (!state.lastDownloadedTemplateName.isNullOrBlank()) {
                Text(
                    text = stringResource(R.string.ob_template_ready_format, state.lastDownloadedTemplateName),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.primary,
                )
            }
            Surface(
                shape = MaterialTheme.shapes.small,
                color = MaterialTheme.colorScheme.surfaceVariant,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Icon(
                            Icons.Default.Info,
                            contentDescription = null,
                            modifier = Modifier.size(16.dp),
                            tint = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        Text(
                            text = stringResource(R.string.ob_advances_separate_note),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                    TextButton(onClick = onOpenEmployeeAdvances) {
                        Text(stringResource(R.string.ob_open_employee_advances))
                    }
                }
            }
        }
    }
}

@Composable
private fun SessionConfigCard(
    state: OpeningBalancesUiState,
    onSetAsOfDate: (String) -> Unit,
    onSetControlTotal: (String, String) -> Unit,
    onSaveSession: () -> Unit,
    onNextStep: () -> Unit,
) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(
            modifier = Modifier.padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Text(
                text = stringResource(R.string.ob_session_title),
                style = MaterialTheme.typography.titleSmall,
                fontWeight = FontWeight.Bold,
            )
            OutlinedTextField(
                value = state.asOfDateInput,
                onValueChange = onSetAsOfDate,
                label = { Text(stringResource(R.string.ob_as_of_date_label)) },
                enabled = !state.onboardingCompleted && !state.isSavingSession,
                singleLine = true,
                modifier = Modifier.fillMaxWidth(),
            )
            Text(
                text = stringResource(R.string.ob_control_totals_title),
                style = MaterialTheme.typography.labelLarge,
                fontWeight = FontWeight.SemiBold,
            )
            OpeningBalanceCategories.ordered.forEach { meta ->
                OutlinedTextField(
                    value = state.controlTotalInputs[meta.code].orEmpty(),
                    onValueChange = { onSetControlTotal(meta.code, it) },
                    label = {
                        Text("${localizedCategoryLabel(meta.code)} (${localizedSideLabel(meta.accountSide)})")
                    },
                    enabled = !state.onboardingCompleted && !state.isSavingSession,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Button(
                    onClick = onSaveSession,
                    enabled = !state.onboardingCompleted && !state.isSavingSession,
                    modifier = Modifier.weight(1f),
                ) {
                    Text(stringResource(R.string.ob_save_session))
                }
                OutlinedButton(onClick = onNextStep) {
                    Text(stringResource(R.string.ob_step_next))
                }
            }
        }
    }
}

@Composable
private fun CategoryEntryCard(
    state: OpeningBalancesUiState,
    isReadingFile: Boolean,
    onSelectCategory: (String) -> Unit,
    onDownloadCategoryTemplate: (String, String) -> Unit,
    onSetEntryMode: (OpeningBalanceEntryMode) -> Unit,
    onPickFile: () -> Unit,
    onStageSelectedFile: () -> Unit,
    onAddManualRow: () -> Unit,
    onRemoveManualRow: (String) -> Unit,
    onUpdateManualRowField: (String, String, String) -> Unit,
    onStageManualRows: () -> Unit,
    onBack: () -> Unit,
    onNext: () -> Unit,
) {
    val activeMeta = OpeningBalanceCategories.metaFor(state.selectedCategory)
        ?: OpeningBalanceCategories.ordered.first()
    val reconForCategory = state.reconciliation?.categories?.firstOrNull {
        it.category.equals(activeMeta.code, ignoreCase = true)
    }

    Card(modifier = Modifier.fillMaxWidth()) {
        Column(
            modifier = Modifier.padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                OpeningBalanceCategories.ordered.forEach { meta ->
                    FilterChip(
                        selected = meta.code == activeMeta.code,
                        onClick = { onSelectCategory(meta.code) },
                        label = { Text(localizedCategoryLabel(meta.code)) },
                    )
                }
            }

            Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Text(
                    text = "${localizedCategoryLabel(activeMeta.code)} (${localizedSideLabel(activeMeta.accountSide)} • ${activeMeta.accountCode})",
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.Bold,
                )
                if (reconForCategory != null) {
                    Text(
                        text = "${stringResource(R.string.ob_entered_total)}: ${Formatters.currency(reconForCategory.enteredControlTotal)} • " +
                            "${stringResource(R.string.ob_posted_total)}: ${Formatters.currency(reconForCategory.postedTotal)} • " +
                            "${stringResource(R.string.ob_difference)}: ${formatIsolatedCurrency(reconForCategory.difference)}",
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }

            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(
                    onClick = { onDownloadCategoryTemplate(activeMeta.code, "csv") },
                    enabled = !state.isDownloadingTemplate,
                    modifier = Modifier.weight(1f),
                ) {
                    Icon(Icons.Default.Download, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.ob_download_csv_template))
                }
                OutlinedButton(
                    onClick = { onDownloadCategoryTemplate(activeMeta.code, "xlsx") },
                    enabled = !state.isDownloadingTemplate,
                    modifier = Modifier.weight(1f),
                ) {
                    Icon(Icons.Default.Download, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.ob_download_xlsx_template))
                }
            }

            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FilterChip(
                    selected = state.entryMode == OpeningBalanceEntryMode.UPLOAD_FILE,
                    onClick = { onSetEntryMode(OpeningBalanceEntryMode.UPLOAD_FILE) },
                    label = { Text(stringResource(R.string.ob_mode_upload)) },
                )
                FilterChip(
                    selected = state.entryMode == OpeningBalanceEntryMode.MANUAL_ROWS,
                    onClick = { onSetEntryMode(OpeningBalanceEntryMode.MANUAL_ROWS) },
                    label = { Text(stringResource(R.string.ob_mode_manual)) },
                )
            }

            when (state.entryMode) {
                OpeningBalanceEntryMode.UPLOAD_FILE -> {
                    Text(
                        text = stringResource(R.string.ob_file_limit_hint),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    OutlinedButton(
                        onClick = onPickFile,
                        enabled = !state.onboardingCompleted && !state.isStagingBatch && !isReadingFile,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Icon(Icons.Default.UploadFile, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(6.dp))
                        Text(stringResource(R.string.ob_pick_file))
                    }
                    val picked = state.selectedFile
                    Text(
                        text = if (picked != null) {
                            stringResource(R.string.ob_selected_file_format, picked.fileName, picked.bytes.size)
                        } else {
                            stringResource(R.string.ob_no_file_selected)
                        },
                        style = MaterialTheme.typography.bodySmall,
                    )
                    Button(
                        onClick = onStageSelectedFile,
                        enabled = !state.onboardingCompleted && !state.isStagingBatch && !isReadingFile && picked != null,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text(stringResource(R.string.ob_stage_file_batch))
                    }
                }
                OpeningBalanceEntryMode.MANUAL_ROWS -> {
                    val rows = state.currentManualRows
                    rows.forEachIndexed { idx, row ->
                        Card(
                            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.45f)),
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            Column(
                                modifier = Modifier.padding(10.dp),
                                verticalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Text(
                                        text = stringResource(R.string.ob_row_header_format, idx + 1),
                                        style = MaterialTheme.typography.labelLarge,
                                        fontWeight = FontWeight.SemiBold,
                                    )
                                    if (rows.size > 1 && !state.onboardingCompleted) {
                                        TextButton(onClick = { onRemoveManualRow(row.id) }) {
                                            Icon(Icons.Default.Delete, contentDescription = null, modifier = Modifier.size(16.dp))
                                            Spacer(Modifier.width(4.dp))
                                            Text(stringResource(R.string.ob_remove_row))
                                        }
                                    }
                                }
                                activeMeta.headers.forEach { header ->
                                    OutlinedTextField(
                                        value = row.fields[header].orEmpty(),
                                        onValueChange = { onUpdateManualRowField(row.id, header, it) },
                                        label = { Text(localizedFieldLabel(header)) },
                                        enabled = !state.onboardingCompleted && !state.isStagingBatch,
                                        keyboardOptions = keyboardOptionsForHeader(header),
                                        singleLine = header != "notes" && header != "address",
                                        modifier = Modifier.fillMaxWidth(),
                                    )
                                }
                            }
                        }
                    }
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        OutlinedButton(
                            onClick = onAddManualRow,
                            enabled = !state.onboardingCompleted && !state.isStagingBatch,
                        ) {
                            Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(16.dp))
                            Spacer(Modifier.width(4.dp))
                            Text(stringResource(R.string.ob_add_row))
                        }
                        Button(
                            onClick = onStageManualRows,
                            enabled = !state.onboardingCompleted && !state.isStagingBatch,
                            modifier = Modifier.weight(1f),
                        ) {
                            Text(stringResource(R.string.ob_stage_manual_batch))
                        }
                    }
                }
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                TextButton(onClick = onBack) { Text(stringResource(R.string.ob_step_back)) }
                OutlinedButton(onClick = onNext) { Text(stringResource(R.string.ob_step_next)) }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun BatchFiltersCard(
    statusFilter: String?,
    categoryFilter: String?,
    onSetStatus: (String?) -> Unit,
    onSetCategory: (String?) -> Unit,
) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(
            modifier = Modifier.padding(10.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            Row(
                modifier = Modifier.horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                FilterChip(
                    selected = statusFilter == null,
                    onClick = { onSetStatus(null) },
                    label = { Text(stringResource(R.string.ob_filter_all)) },
                )
                OpeningBalanceBatchStatuses.ordered.forEach { st ->
                    FilterChip(
                        selected = statusFilter.equals(st, ignoreCase = true),
                        onClick = { onSetStatus(st) },
                        label = { Text(localizedBatchStatusLabel(st)) },
                    )
                }
            }
            Row(
                modifier = Modifier.horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                FilterChip(
                    selected = categoryFilter == null,
                    onClick = { onSetCategory(null) },
                    label = { Text(stringResource(R.string.ob_filter_all)) },
                )
                OpeningBalanceCategories.codes.forEach { cat ->
                    FilterChip(
                        selected = categoryFilter.equals(cat, ignoreCase = true),
                        onClick = { onSetCategory(cat) },
                        label = { Text(localizedCategoryLabel(cat)) },
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun BatchSummaryCard(
    batch: OpeningBalanceBatchSummaryDto,
    onClick: () -> Unit,
) {
    Card(onClick = onClick, modifier = Modifier.fillMaxWidth()) {
        Column(
            modifier = Modifier.padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = batch.batchNumber ?: batch.id.orEmpty().take(8),
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.Bold,
                )
                BatchStatusBadge(batch.status.orEmpty())
            }
            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalArrangement = Arrangement.spacedBy(4.dp),
            ) {
                batch.category?.let { StatusChip(localizedCategoryLabel(it)) }
                batch.sourceFormat?.let { StatusChip(localizedSourceFormatLabel(it)) }
                if (batch.status.equals(OpeningBalanceBatchStatuses.STAGED, ignoreCase = true)) {
                    StatusChip(
                        stringResource(
                            if (batch.canCommit == true) R.string.ob_can_commit_yes else R.string.ob_can_commit_no,
                        ),
                    )
                }
                if (batch.idempotentReplay == true) {
                    StatusChip(stringResource(R.string.ob_idempotent_replay_badge))
                }
            }
            Text(
                text = stringResource(
                    R.string.ob_batch_stats_format,
                    batch.totalRows ?: 0,
                    batch.validRows ?: 0,
                    batch.invalidRows ?: 0,
                    batch.duplicateRows ?: 0,
                ),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Text(
                    text = batch.asOfDate.orEmpty(),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                Text(
                    text = Formatters.currency(batch.totalAmount),
                    style = MaterialTheme.typography.bodyMedium,
                    fontWeight = FontWeight.SemiBold,
                )
            }
            if (!batch.fileName.isNullOrBlank()) {
                Text(
                    text = batch.fileName,
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun BatchDetailCard(
    detail: OpeningBalanceBatchDetailDto,
    onboardingCompleted: Boolean,
    isBusy: Boolean,
    onClose: () -> Unit,
    onRequestCommit: (OpeningBalanceBatchSummaryDto) -> Unit,
    onRequestDiscard: (OpeningBalanceBatchSummaryDto) -> Unit,
    onViewJournal: (String) -> Unit,
) {
    val summary = detail.summary ?: return
    val isStaged = summary.status.equals(OpeningBalanceBatchStatuses.STAGED, ignoreCase = true)
    val isPosted = summary.status.equals(OpeningBalanceBatchStatuses.POSTED, ignoreCase = true)
    val lines = detail.lines.orEmpty()

    Card(
        modifier = Modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.5f)),
    ) {
        Column(
            modifier = Modifier.padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = "${stringResource(R.string.ob_batch_detail_title)}: ${summary.batchNumber.orEmpty()}",
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.Bold,
                    )
                    Text(
                        text = "${localizedCategoryLabel(summary.category.orEmpty())} • ${Formatters.currency(summary.totalAmount)}",
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
                IconButton(onClick = onClose) {
                    Icon(Icons.Default.Close, contentDescription = stringResource(R.string.ob_close_detail))
                }
            }
            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalArrangement = Arrangement.spacedBy(4.dp),
            ) {
                BatchStatusBadge(summary.status.orEmpty())
                summary.sourceFormat?.let { StatusChip(localizedSourceFormatLabel(it)) }
                if (summary.idempotentReplay == true) {
                    StatusChip(stringResource(R.string.ob_idempotent_replay_badge))
                }
            }
            Text(
                text = stringResource(
                    R.string.ob_batch_stats_format,
                    summary.totalRows ?: 0,
                    summary.validRows ?: 0,
                    summary.invalidRows ?: 0,
                    summary.duplicateRows ?: 0,
                ),
                style = MaterialTheme.typography.bodySmall,
            )
            if (isStaged && !onboardingCompleted) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Button(
                        onClick = { onRequestCommit(summary) },
                        enabled = !isBusy && summary.canCommit == true,
                        modifier = Modifier.weight(1f),
                    ) {
                        Text(stringResource(R.string.ob_commit_batch))
                    }
                    OutlinedButton(
                        onClick = { onRequestDiscard(summary) },
                        enabled = !isBusy,
                        colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.error),
                    ) {
                        Text(stringResource(R.string.ob_discard_batch))
                    }
                }
            }
            if (isPosted && !summary.id.isNullOrBlank()) {
                OutlinedButton(
                    onClick = { onViewJournal(summary.id) },
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text(stringResource(R.string.ob_tab_journal))
                }
            }
            HorizontalDivider()
            lines.forEach { line ->
                StagedLineRow(line = line)
            }
        }
    }
}

@Composable
private fun StagedLineRow(line: OpeningBalanceStagedLineDto) {
    val valid = line.isValid == true
    val dup = line.isDuplicate == true
    val statusColor = when {
        dup -> MaterialTheme.colorScheme.tertiary
        valid -> MaterialTheme.colorScheme.primary
        else -> MaterialTheme.colorScheme.error
    }
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .padding(vertical = 4.dp),
        verticalArrangement = Arrangement.spacedBy(2.dp),
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                Icon(
                    imageVector = when {
                        dup -> Icons.Default.Warning
                        valid -> Icons.Default.CheckCircle
                        else -> Icons.Default.ErrorOutline
                    },
                    contentDescription = null,
                    tint = statusColor,
                    modifier = Modifier.size(16.dp),
                )
                Text(
                    text = stringResource(R.string.ob_line_label_format, line.lineNumber ?: 0) +
                        (line.externalRef?.takeIf { it.isNotBlank() }?.let { " • $it" }.orEmpty()),
                    style = MaterialTheme.typography.labelLarge,
                    fontWeight = FontWeight.SemiBold,
                )
            }
            Text(
                text = Formatters.currency(line.amount),
                style = MaterialTheme.typography.bodySmall,
                fontWeight = FontWeight.SemiBold,
            )
        }
        val subtitle = buildList {
            if (!line.entityKey.isNullOrBlank()) add(line.entityKey)
            if (line.quantity != null && line.unitCost != null) {
                add(stringResource(R.string.ob_line_qty_cost_format, line.quantity, Formatters.currency(line.unitCost)))
            }
            add(
                stringResource(
                    when {
                        dup -> R.string.ob_line_duplicate
                        valid -> R.string.ob_line_valid
                        else -> R.string.ob_line_invalid
                    },
                ),
            )
        }.joinToString(" • ")
        Text(
            text = subtitle,
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        if (!line.postedRefType.isNullOrBlank() && !line.postedRefId.isNullOrBlank()) {
            Text(
                text = stringResource(R.string.ob_line_posted_ref_format, line.postedRefType, line.postedRefId),
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.primary,
            )
        }
        line.issues.orEmpty().forEach { issue ->
            Text(
                text = "• [${issue.field.orEmpty()} / ${issue.code.orEmpty()}] ${issue.message.orEmpty()}",
                style = MaterialTheme.typography.labelSmall,
                color = if (issue.isDuplicate == true) MaterialTheme.colorScheme.tertiary else MaterialTheme.colorScheme.error,
            )
        }
        HorizontalDivider(modifier = Modifier.padding(top = 4.dp))
    }
}

@Composable
private fun ReconciliationSection(
    report: OpeningBalanceReconciliationReportDto?,
    onboardingCompleted: Boolean,
    signOffNotes: String,
    isSigningOff: Boolean,
    onSetSignOffNotes: (String) -> Unit,
    onRequestSignOff: () -> Unit,
    onBack: (() -> Unit)?,
) {
    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
        if (report == null) {
            EmptyStateCard(stringResource(R.string.ob_batches_empty))
            return@Column
        }
        val tb = report.trialBalance
        Card(modifier = Modifier.fillMaxWidth()) {
            Column(
                modifier = Modifier.padding(12.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = stringResource(R.string.ob_trial_balance_title),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.Bold,
                    )
                    StatusChip(
                        stringResource(
                            if (tb?.isBalanced == true) R.string.ob_balanced_yes else R.string.ob_balanced_no,
                        ),
                    )
                }
                if (tb != null) {
                    KeyValueMoneyRow(stringResource(R.string.ob_total_assets), tb.totalAssets)
                    KeyValueMoneyRow(stringResource(R.string.ob_total_liabilities), tb.totalLiabilities)
                    KeyValueMoneyRow(stringResource(R.string.ob_net_opening_equity), tb.netOpeningEquity, signed = true)
                    HorizontalDivider()
                    KeyValueMoneyRow(stringResource(R.string.ob_total_debits), tb.totalDebits)
                    KeyValueMoneyRow(stringResource(R.string.ob_total_credits), tb.totalCredits)
                    KeyValueMoneyRow(stringResource(R.string.ob_difference), tb.difference, signed = true)
                    if (!tb.lines.isNullOrEmpty()) {
                        HorizontalDivider()
                        tb.lines.forEach { tbLine ->
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Text(
                                    text = "${tbLine.accountCode.orEmpty()} (${localizedSideLabel(tbLine.accountSide.orEmpty())})",
                                    style = MaterialTheme.typography.bodySmall,
                                    modifier = Modifier.weight(1f),
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                                Text(
                                    text = "${stringResource(R.string.ob_debit_label)} ${Formatters.currency(tbLine.debit)} / " +
                                        "${stringResource(R.string.ob_credit_label)} ${Formatters.currency(tbLine.credit)}",
                                    style = MaterialTheme.typography.labelSmall,
                                )
                            }
                        }
                    }
                }
            }
        }

        report.categories.orEmpty().forEach { cat ->
            CategoryReconciliationCard(cat)
        }

        val reasons = report.blockingReasons.orEmpty()
        if (reasons.isNotEmpty() && !onboardingCompleted) {
            Card(
                colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.errorContainer.copy(alpha = 0.65f)),
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Text(
                        text = stringResource(R.string.ob_blocking_reasons_title),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.Bold,
                        color = MaterialTheme.colorScheme.onErrorContainer,
                    )
                    reasons.forEach { reason ->
                        Text(
                            text = "• $reason",
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onErrorContainer,
                        )
                    }
                }
            }
        }

        if (!onboardingCompleted) {
            Card(modifier = Modifier.fillMaxWidth()) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedTextField(
                        value = signOffNotes,
                        onValueChange = { if (it.length <= OpeningBalanceLimits.MAX_NOTES_LENGTH) onSetSignOffNotes(it) },
                        label = { Text(stringResource(R.string.ob_sign_off_notes_label)) },
                        enabled = !isSigningOff,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        if (onBack != null) {
                            TextButton(onClick = onBack) { Text(stringResource(R.string.ob_step_back)) }
                        }
                        Button(
                            onClick = onRequestSignOff,
                            enabled = report.canSignOff == true && !isSigningOff,
                            modifier = Modifier.weight(1f),
                        ) {
                            Text(stringResource(R.string.ob_sign_off_action))
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun CategoryReconciliationCard(cat: OpeningBalanceCategoryReconciliationDto) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = "${localizedCategoryLabel(cat.category.orEmpty())} (${cat.accountCode.orEmpty()})",
                    style = MaterialTheme.typography.bodyMedium,
                    fontWeight = FontWeight.SemiBold,
                )
                StatusChip(
                    stringResource(if (cat.matches == true) R.string.ob_match_yes else R.string.ob_match_no),
                )
            }
            KeyValueMoneyRow(stringResource(R.string.ob_entered_total), cat.enteredControlTotal)
            KeyValueMoneyRow(stringResource(R.string.ob_staged_valid_total), cat.stagedValidTotal)
            KeyValueMoneyRow(stringResource(R.string.ob_posted_total), cat.postedTotal)
            KeyValueMoneyRow(stringResource(R.string.ob_difference), cat.difference, signed = true)
            if ((cat.pendingStagedBatchCount ?: 0) > 0 || (cat.blockingStagedBatchCount ?: 0) > 0) {
                Text(
                    text = stringResource(R.string.ob_pending_batches_format, cat.pendingStagedBatchCount ?: 0) +
                        " • " + stringResource(R.string.ob_blocking_batches_format, cat.blockingStagedBatchCount ?: 0),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.error,
                )
            }
        }
    }
}

@Composable
private fun JournalFiltersCard(
    categoryFilter: String?,
    batchIdFilter: String?,
    onSetCategory: (String?) -> Unit,
    onClearBatchFilter: () -> Unit,
) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            if (!batchIdFilter.isNullOrBlank()) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = stringResource(R.string.ob_journal_batch_filter_format, batchIdFilter.take(8)),
                        style = MaterialTheme.typography.bodySmall,
                    )
                    TextButton(onClick = onClearBatchFilter) {
                        Text(stringResource(R.string.ob_clear_filter))
                    }
                }
            }
            Row(
                modifier = Modifier.horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                FilterChip(
                    selected = categoryFilter == null,
                    onClick = { onSetCategory(null) },
                    label = { Text(stringResource(R.string.ob_filter_all)) },
                )
                OpeningBalanceCategories.codes.forEach { cat ->
                    FilterChip(
                        selected = categoryFilter.equals(cat, ignoreCase = true),
                        onClick = { onSetCategory(cat) },
                        label = { Text(localizedCategoryLabel(cat)) },
                    )
                }
            }
        }
    }
}

@Composable
private fun JournalEntryCard(entry: OpeningBalanceJournalEntryDto) {
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = "${entry.accountCode.orEmpty()} • ${entry.accountName.orEmpty()}",
                    style = MaterialTheme.typography.bodyMedium,
                    fontWeight = FontWeight.SemiBold,
                    modifier = Modifier.weight(1f),
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Text(
                    text = entry.entryDate.orEmpty(),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Text(
                    text = "${localizedCategoryLabel(entry.category.orEmpty())} • ${localizedSideLabel(entry.accountSide.orEmpty())}",
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                val dr = entry.debit ?: BigDecimal.ZERO
                val cr = entry.credit ?: BigDecimal.ZERO
                val amountLabel = if (dr > BigDecimal.ZERO) {
                    "${stringResource(R.string.ob_debit_label)} ${Formatters.currency(dr)}"
                } else {
                    "${stringResource(R.string.ob_credit_label)} ${Formatters.currency(cr)}"
                }
                Text(
                    text = amountLabel,
                    style = MaterialTheme.typography.bodySmall,
                    fontWeight = FontWeight.Bold,
                )
            }
            Text(
                text = "${entry.subLedgerType.orEmpty()} / ${entry.subLedgerRefId.orEmpty()}",
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            if (!entry.notes.isNullOrBlank()) {
                Text(text = entry.notes, style = MaterialTheme.typography.bodySmall)
            }
        }
    }
}

@Composable
private fun SupplierInvoiceImportCard(
    state: OpeningBalancesUiState,
    isReadingCsv: Boolean,
    onSelectSupplier: (String) -> Unit,
    onSetInvoiceNo: (String) -> Unit,
    onSetInvoiceDate: (String) -> Unit,
    onSetSourceRef: (String) -> Unit,
    onPickCsv: () -> Unit,
    onAddLine: () -> Unit,
    onRemoveLine: (String) -> Unit,
    onUpdateLine: (String, (SupplierInvoiceLineDraft) -> SupplierInvoiceLineDraft) -> Unit,
    onSubmit: () -> Unit,
) {
    var supplierMenuExpanded by remember { mutableStateOf(false) }
    val selectedSupplier: SupplierDto? = state.suppliers.firstOrNull { it.id == state.selectedSupplierId }

    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(
                text = stringResource(R.string.ob_si_title),
                style = MaterialTheme.typography.titleSmall,
                fontWeight = FontWeight.Bold,
            )
            Text(
                text = stringResource(R.string.ob_si_subtitle),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            if (state.activeBranchId.isNullOrBlank()) {
                Surface(
                    color = MaterialTheme.colorScheme.errorContainer,
                    shape = MaterialTheme.shapes.small,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text(
                        text = stringResource(R.string.ob_si_no_branch_warning),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onErrorContainer,
                        modifier = Modifier.padding(10.dp),
                    )
                }
            }
            if (state.suppliers.isEmpty() && !state.isLoadingSuppliers) {
                Text(
                    text = stringResource(R.string.ob_si_no_suppliers),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
                )
            } else {
                Box(modifier = Modifier.fillMaxWidth()) {
                    OutlinedButton(
                        onClick = { supplierMenuExpanded = true },
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text(
                            text = "${stringResource(R.string.ob_si_supplier_label)}: ${selectedSupplier?.name ?: "—"}",
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    }
                    DropdownMenu(
                        expanded = supplierMenuExpanded,
                        onDismissRequest = { supplierMenuExpanded = false },
                    ) {
                        state.suppliers.forEach { supplier ->
                            DropdownMenuItem(
                                text = { Text(supplier.name) },
                                onClick = {
                                    onSelectSupplier(supplier.id)
                                    supplierMenuExpanded = false
                                },
                            )
                        }
                    }
                }
            }
            OutlinedTextField(
                value = state.supplierInvoiceNo,
                onValueChange = onSetInvoiceNo,
                label = { Text(stringResource(R.string.ob_si_invoice_no_label)) },
                singleLine = true,
                enabled = !state.isImportingSupplierInvoice,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = state.supplierInvoiceDate,
                onValueChange = onSetInvoiceDate,
                label = { Text(stringResource(R.string.ob_si_invoice_date_label)) },
                singleLine = true,
                enabled = !state.isImportingSupplierInvoice,
                modifier = Modifier.fillMaxWidth(),
            )
            OutlinedTextField(
                value = state.supplierSourceRef,
                onValueChange = onSetSourceRef,
                label = { Text(stringResource(R.string.ob_si_source_ref_label)) },
                singleLine = true,
                enabled = !state.isImportingSupplierInvoice,
                modifier = Modifier.fillMaxWidth(),
            )
            Text(
                text = stringResource(R.string.ob_si_csv_hint),
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            OutlinedButton(
                onClick = onPickCsv,
                enabled = !state.isImportingSupplierInvoice && !isReadingCsv,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Icon(Icons.Default.UploadFile, contentDescription = null, modifier = Modifier.size(18.dp))
                Spacer(Modifier.width(6.dp))
                Text(stringResource(R.string.ob_si_pick_csv))
            }
            state.supplierInvoiceLines.forEachIndexed { idx, line ->
                Card(
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant.copy(alpha = 0.45f)),
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(
                                text = stringResource(R.string.ob_si_line_header_format, idx + 1),
                                style = MaterialTheme.typography.labelLarge,
                                fontWeight = FontWeight.SemiBold,
                            )
                            if (state.supplierInvoiceLines.size > 1) {
                                TextButton(onClick = { onRemoveLine(line.id) }) {
                                    Text(stringResource(R.string.ob_remove_row))
                                }
                            }
                        }
                        OutlinedTextField(
                            value = line.productNameRaw,
                            onValueChange = { v -> onUpdateLine(line.id) { it.copy(productNameRaw = v) } },
                            label = { Text(stringResource(R.string.ob_si_product_name_label)) },
                            singleLine = true,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            OutlinedTextField(
                                value = line.qty,
                                onValueChange = { v -> onUpdateLine(line.id) { it.copy(qty = v) } },
                                label = { Text(stringResource(R.string.ob_si_qty_label)) },
                                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                                singleLine = true,
                                modifier = Modifier.weight(1f),
                            )
                            OutlinedTextField(
                                value = line.rate,
                                onValueChange = { v -> onUpdateLine(line.id) { it.copy(rate = v) } },
                                label = { Text(stringResource(R.string.ob_si_rate_label)) },
                                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                                singleLine = true,
                                modifier = Modifier.weight(1f),
                            )
                        }
                        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            OutlinedTextField(
                                value = line.hsnCode,
                                onValueChange = { v -> onUpdateLine(line.id) { it.copy(hsnCode = v) } },
                                label = { Text(stringResource(R.string.ob_si_hsn_label)) },
                                singleLine = true,
                                modifier = Modifier.weight(1f),
                            )
                            OutlinedTextField(
                                value = line.imei,
                                onValueChange = { v -> onUpdateLine(line.id) { it.copy(imei = v) } },
                                label = { Text(stringResource(R.string.ob_si_imei_label)) },
                                singleLine = true,
                                modifier = Modifier.weight(1f),
                            )
                        }
                    }
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                OutlinedButton(
                    onClick = onAddLine,
                    enabled = !state.isImportingSupplierInvoice,
                ) {
                    Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.ob_si_add_line))
                }
                Button(
                    onClick = onSubmit,
                    enabled = !state.isImportingSupplierInvoice && !isReadingCsv && !state.activeBranchId.isNullOrBlank(),
                    modifier = Modifier.weight(1f),
                ) {
                    Text(stringResource(R.string.ob_si_submit))
                }
            }
        }
    }
}

@Composable
private fun SupplierImportResultCard(
    result: ImportResult,
    isBusy: Boolean,
    onRecheckPending: () -> Unit,
) {
    Card(
        modifier = Modifier.fillMaxWidth(),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
    ) {
        Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(
                text = stringResource(R.string.ob_si_result_title),
                style = MaterialTheme.typography.titleSmall,
                fontWeight = FontWeight.Bold,
            )
            Text(
                text = stringResource(R.string.ob_si_result_status_format, result.status.orEmpty()),
                style = MaterialTheme.typography.bodySmall,
            )
            Text(
                text = stringResource(R.string.ob_si_result_matched_format, result.productsMatched ?: 0),
                style = MaterialTheme.typography.bodySmall,
            )
            Text(
                text = stringResource(R.string.ob_si_result_ambiguous_format, result.productsAmbiguous ?: 0),
                style = MaterialTheme.typography.bodySmall,
            )
            Text(
                text = stringResource(R.string.ob_si_result_purchases_format, result.purchasesCreated ?: 0),
                style = MaterialTheme.typography.bodySmall,
                fontWeight = FontWeight.SemiBold,
            )
            val ambiguous = result.ambiguousLines.orEmpty()
            if (result.status.equals("Pending", ignoreCase = true)) {
                Surface(
                    color = MaterialTheme.colorScheme.tertiaryContainer,
                    shape = MaterialTheme.shapes.small,
                    modifier = Modifier.fillMaxWidth().padding(top = 4.dp),
                ) {
                    Text(
                        text = stringResource(R.string.ob_si_pending_warning),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onTertiaryContainer,
                        modifier = Modifier.padding(8.dp),
                    )
                }
                OutlinedButton(
                    onClick = onRecheckPending,
                    enabled = !isBusy,
                    modifier = Modifier.fillMaxWidth().padding(top = 4.dp),
                ) {
                    Text(stringResource(R.string.ob_si_recheck_pending))
                }
            }
            if (ambiguous.isNotEmpty()) {
                HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                Text(
                    text = stringResource(R.string.ob_si_ambiguous_lines_title),
                    style = MaterialTheme.typography.labelLarge,
                    color = MaterialTheme.colorScheme.error,
                )
                ambiguous.forEach { line ->
                    val detail = if (line.candidateProductIds.isNullOrEmpty()) {
                        stringResource(R.string.ob_si_ambiguous_no_match)
                    } else {
                        stringResource(R.string.ob_si_ambiguous_candidates_format, line.candidateProductIds.joinToString(", "))
                    }
                    Text(
                        text = "• ${line.productNameRaw.orEmpty()}: $detail",
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun OpeningBalanceConfirmationSheet(
    confirmation: OpeningBalanceConfirmation,
    onConfirm: () -> Unit,
    onDismiss: () -> Unit,
) {
    val (title, body) = when (confirmation) {
        is OpeningBalanceConfirmation.CommitBatch ->
            stringResource(R.string.ob_confirm_commit_title) to stringResource(
                R.string.ob_confirm_commit_body,
                confirmation.batchNumber,
                localizedCategoryLabel(confirmation.category),
                confirmation.totalRows,
                Formatters.currency(confirmation.totalAmount),
            )
        is OpeningBalanceConfirmation.DiscardBatch ->
            stringResource(R.string.ob_confirm_discard_title) to stringResource(
                R.string.ob_confirm_discard_body,
                confirmation.batchNumber,
            )
        is OpeningBalanceConfirmation.SignOff ->
            stringResource(R.string.ob_confirm_sign_off_title) to stringResource(R.string.ob_confirm_sign_off_body)
        is OpeningBalanceConfirmation.ImportSupplierInvoice ->
            stringResource(R.string.ob_si_confirm_title) to stringResource(
                R.string.ob_si_confirm_body,
                confirmation.branchName,
                confirmation.supplierName,
                confirmation.invoiceNo,
                confirmation.lines.size,
            )
    }
    val sheetState = rememberGuardedModalSheetState(isBusy = false)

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
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = title,
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
            ) {
                Text(body, style = MaterialTheme.typography.bodyMedium)
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(onClick = onDismiss) {
                    Text(stringResource(R.string.ob_cancel))
                }
                Button(
                    onClick = onConfirm,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.ob_confirm))
                }
            }
        }
    }
}

@Composable
private fun ReadinessCheckTile(
    label: String,
    count: Int,
    modifier: Modifier = Modifier,
) {
    val ok = count > 0
    val sem = MuhaasibThemeTokens.semanticColors
    Surface(
        shape = MaterialTheme.shapes.medium,
        color = if (ok) sem.successContainer.copy(alpha = 0.65f) else sem.warningContainer.copy(alpha = 0.65f),
        contentColor = if (ok) sem.onSuccessContainer else sem.onWarningContainer,
        modifier = modifier,
    ) {
        Row(
            modifier = Modifier.padding(horizontal = 10.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            Icon(
                imageVector = if (ok) Icons.Default.CheckCircle else Icons.Default.Warning,
                contentDescription = null,
                modifier = Modifier.size(16.dp),
            )
            Text(
                text = label,
                style = MaterialTheme.typography.labelSmall,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f),
            )
            Text(
                text = count.toString(),
                style = MaterialTheme.typography.labelMedium.withTabularNumerals(),
                fontWeight = FontWeight.Bold,
            )
        }
    }
}

@Composable
private fun BatchStatusBadge(status: String) {
    val tone = when {
        status.equals(OpeningBalanceBatchStatuses.POSTED, ignoreCase = true) -> StatusTone.SUCCESS
        status.equals(OpeningBalanceBatchStatuses.STAGED, ignoreCase = true) -> StatusTone.WARNING
        else -> StatusTone.NEUTRAL
    }
    StatusPill(text = localizedBatchStatusLabel(status), tone = tone, showDot = true)
}

@Composable
private fun KeyValueMoneyRow(label: String, amount: BigDecimal?, signed: Boolean = false) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
    ) {
        Text(text = label, style = MaterialTheme.typography.bodySmall)
        Text(
            text = if (signed) formatIsolatedCurrency(amount) else Formatters.currency(amount),
            style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
            fontWeight = FontWeight.SemiBold,
        )
    }
}

@Composable
private fun EmptyStateCard(
    message: String,
    subtitle: String = stringResource(R.string.ob_batches_empty_subtitle),
) {
    EmptyState(
        illustrationRes = R.drawable.ic_empty_inbox,
        title = message,
        message = subtitle,
    )
}

/**
 * Isolates signed INR values in Unicode LRI/PDI so RTL locales keep negative signs in front.
 */
private fun formatIsolatedCurrency(amount: BigDecimal?): String {
    val value = (amount ?: BigDecimal.ZERO).setScale(2, RoundingMode.HALF_UP)
    val formatted = Formatters.currency(value)
    return "\u2066$formatted\u2069"
}

private fun keyboardOptionsForHeader(header: String): KeyboardOptions = when (header) {
    "opening_balance", "credit_limit", "sell_price", "gst_rate", "unit_cost" ->
        KeyboardOptions(keyboardType = KeyboardType.Decimal)
    "qty", "account_last4" -> KeyboardOptions(keyboardType = KeyboardType.Number)
    "phone", "customer_phone" -> KeyboardOptions(keyboardType = KeyboardType.Phone)
    "worker_email" -> KeyboardOptions(keyboardType = KeyboardType.Email)
    else -> KeyboardOptions.Default
}

@Composable
internal fun localizedCategoryLabel(category: String): String = when {
    category.equals(OpeningBalanceCategories.CUSTOMERS, ignoreCase = true) -> stringResource(R.string.ob_cat_customers)
    category.equals(OpeningBalanceCategories.SUPPLIERS, ignoreCase = true) -> stringResource(R.string.ob_cat_suppliers)
    category.equals(OpeningBalanceCategories.SAVINGS, ignoreCase = true) -> stringResource(R.string.ob_cat_savings)
    category.equals(OpeningBalanceCategories.INVENTORY, ignoreCase = true) -> stringResource(R.string.ob_cat_inventory)
    category.equals(OpeningBalanceCategories.SHOP_CASH, ignoreCase = true) -> stringResource(R.string.ob_cat_shop_cash)
    category.equals(OpeningBalanceCategories.WORKER_CASH, ignoreCase = true) -> stringResource(R.string.ob_cat_worker_cash)
    category.equals(OpeningBalanceCategories.BANK, ignoreCase = true) -> stringResource(R.string.ob_cat_bank)
    category.equals(OpeningBalanceCategories.UPI, ignoreCase = true) -> stringResource(R.string.ob_cat_upi)
    category.equals(OpeningBalanceCategories.CARD_CLEARING, ignoreCase = true) -> stringResource(R.string.ob_cat_card_clearing)
    category.equals(OpeningBalanceCategories.PENDING_VERIFICATION_CLEARING, ignoreCase = true) ->
        stringResource(R.string.ob_cat_pending_clearing)
    else -> category
}

@Composable
private fun localizedSideLabel(side: String): String = when {
    side.equals(OpeningBalanceAccountSides.ASSET, ignoreCase = true) -> stringResource(R.string.ob_side_asset)
    side.equals(OpeningBalanceAccountSides.LIABILITY, ignoreCase = true) -> stringResource(R.string.ob_side_liability)
    side.equals(OpeningBalanceAccountSides.EQUITY, ignoreCase = true) -> stringResource(R.string.ob_side_equity)
    else -> side
}

@Composable
private fun localizedBatchStatusLabel(status: String): String = when {
    status.equals(OpeningBalanceBatchStatuses.STAGED, ignoreCase = true) -> stringResource(R.string.ob_status_staged)
    status.equals(OpeningBalanceBatchStatuses.POSTED, ignoreCase = true) -> stringResource(R.string.ob_status_posted)
    status.equals(OpeningBalanceBatchStatuses.DISCARDED, ignoreCase = true) -> stringResource(R.string.ob_status_discarded)
    else -> status
}

@Composable
private fun localizedSourceFormatLabel(format: String): String = when {
    format.equals(OpeningBalanceSourceFormats.MANUAL, ignoreCase = true) -> stringResource(R.string.ob_format_manual)
    format.equals(OpeningBalanceSourceFormats.CSV, ignoreCase = true) -> stringResource(R.string.ob_format_csv)
    format.equals(OpeningBalanceSourceFormats.XLSX, ignoreCase = true) -> stringResource(R.string.ob_format_xlsx)
    else -> format
}

@Composable
private fun localizedFieldLabel(header: String): String = when (header) {
    "external_ref" -> stringResource(R.string.ob_field_external_ref)
    "name" -> stringResource(R.string.ob_field_name)
    "phone" -> stringResource(R.string.ob_field_phone)
    "gstin" -> stringResource(R.string.ob_field_gstin)
    "address" -> stringResource(R.string.ob_field_address)
    "labels" -> stringResource(R.string.ob_field_labels)
    "credit_limit" -> stringResource(R.string.ob_field_credit_limit)
    "opening_balance" -> stringResource(R.string.ob_field_opening_balance)
    "brand_or_category" -> stringResource(R.string.ob_field_brand_or_category)
    "customer_phone" -> stringResource(R.string.ob_field_customer_phone)
    "customer_name" -> stringResource(R.string.ob_field_customer_name)
    "branch_code" -> stringResource(R.string.ob_field_branch_code)
    "sku" -> stringResource(R.string.ob_field_sku)
    "product_name" -> stringResource(R.string.ob_field_product_name)
    "category" -> stringResource(R.string.ob_field_category)
    "sell_price" -> stringResource(R.string.ob_field_sell_price)
    "gst_rate" -> stringResource(R.string.ob_field_gst_rate)
    "qty" -> stringResource(R.string.ob_field_qty)
    "unit_cost" -> stringResource(R.string.ob_field_unit_cost)
    "account_code" -> stringResource(R.string.ob_field_account_code)
    "account_name" -> stringResource(R.string.ob_field_account_name)
    "worker_email" -> stringResource(R.string.ob_field_worker_email)
    "bank_name" -> stringResource(R.string.ob_field_bank_name)
    "account_last4" -> stringResource(R.string.ob_field_account_last4)
    "upi_vpa" -> stringResource(R.string.ob_field_upi_vpa)
    "notes" -> stringResource(R.string.ob_field_notes)
    else -> header
}
