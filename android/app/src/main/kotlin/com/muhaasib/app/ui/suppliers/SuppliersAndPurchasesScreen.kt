package com.muhaasib.app.ui.suppliers

import android.Manifest
import android.content.Context
import android.content.pm.PackageManager
import android.net.Uri
import android.provider.OpenableColumns
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Archive
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.Payments
import androidx.compose.material.icons.filled.Print
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExposedDropdownMenu
import androidx.compose.material3.ExposedDropdownMenuAnchorType
import androidx.compose.material3.ExposedDropdownMenuBox
import androidx.compose.material3.ExposedDropdownMenuDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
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
import androidx.compose.runtime.saveable.listSaver
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import com.muhaasib.app.R
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.ExpenseAttachmentValidator
import com.muhaasib.app.data.repository.PurchaseInvoiceDetailDto
import com.muhaasib.app.data.repository.PurchaseInvoiceSummaryItemDto
import com.muhaasib.app.data.repository.PurchaseItemDto
import com.muhaasib.app.data.repository.SupplierDto
import com.muhaasib.app.data.repository.SupplierReturnSummary
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.InitialsAvatar
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.ScreenFabContainer
import com.muhaasib.app.ui.components.SkeletonListPlaceholder
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.ByteArrayOutputStream
import java.io.File
import java.util.Locale
import java.util.UUID

private data class AttachmentTarget(
    val purchaseId: String? = null,
    val draftKey: String? = null,
    val invoiceId: String? = null,
    val invoiceDraftKey: String? = null,
    val boxLabelLineId: String? = null,
)

private val AttachmentTargetSaver = listSaver<AttachmentTarget?, String?>(
    save = { target ->
        if (target == null) {
            emptyList()
        } else {
            listOf(
                target.purchaseId,
                target.draftKey,
                target.invoiceId,
                target.invoiceDraftKey,
                target.boxLabelLineId,
            )
        }
    },
    restore = { list ->
        if (list.size < 5) {
            null
        } else {
            AttachmentTarget(
                purchaseId = list[0],
                draftKey = list[1],
                invoiceId = list[2],
                invoiceDraftKey = list[3],
                boxLabelLineId = list[4],
            )
        }
    },
)

@Composable
fun SuppliersAndPurchasesScreen(
    state: SuppliersUiState,
    activeBranchName: String?,
    onSelectTab: (SuppliersTab) -> Unit,
    onRefreshAll: () -> Unit,
    onSyncProducts: () -> Unit,
    // Suppliers
    onSupplierSearchChanged: (String) -> Unit,
    onSearchSuppliers: () -> Unit,
    onLoadMoreSuppliers: () -> Unit,
    onOpenCreateSupplier: () -> Unit,
    onOpenEditSupplier: (SupplierDto) -> Unit,
    onUpdateSupplierForm: ((SupplierFormDraft) -> SupplierFormDraft) -> Unit,
    onDismissSupplierForm: () -> Unit,
    onSubmitSupplierForm: () -> Unit,
    onOpenSupplierDetail: (SupplierDto) -> Unit,
    onCloseSupplierDetail: () -> Unit,
    onSetLedgerTypeFilter: (String?) -> Unit,
    onLoadMoreSupplierTxns: () -> Unit,
    onOpenRecordTransaction: (SupplierDto) -> Unit,
    onUpdateTransactionDraft: ((SupplierTransactionDraft) -> SupplierTransactionDraft) -> Unit,
    onDismissTransactionDialog: () -> Unit,
    onDiscardTransactionRetry: () -> Unit,
    onSubmitTransaction: () -> Unit,
    onRequestTransactionApproval: () -> Unit,
    // Purchases
    onSetPurchaseBranchScoped: (Boolean) -> Unit,
    onSetPurchaseClassificationFilter: (PurchaseClassificationFilter) -> Unit,
    onLoadMorePurchases: () -> Unit,
    onOpenNewPurchase: () -> Unit,
    onUpdatePurchaseDraft: ((PurchaseFormDraft) -> PurchaseFormDraft) -> Unit,
    onSetPurchaseDraftAttachment: (String, String, ByteArray, String?) -> Unit,
    onReportAttachmentError: (ApiError) -> Unit,
    onDismissPurchaseDialog: () -> Unit,
    onDiscardPurchaseRetry: () -> Unit,
    onSubmitPurchase: () -> Unit,
    onRequestPurchaseApproval: () -> Unit,
    onOpenPurchaseDetail: (PurchaseItemDto) -> Unit,
    onClosePurchaseDetail: () -> Unit,
    onUploadDetailAttachment: (String, String, String, ByteArray) -> Unit,
    onRetryDetailAttachment: () -> Unit,
    onOpenReclassifyDialog: (PurchaseItemDto) -> Unit,
    onUpdateReclassifyDraft: ((ReclassifyPurchaseDraft) -> ReclassifyPurchaseDraft) -> Unit,
    onDismissReclassifyDialog: () -> Unit,
    onDiscardReclassifyRetry: () -> Unit = {},
    onSubmitReclassify: () -> Unit,
    // Returns
    onSelectReturnsSupplier: (String) -> Unit,
    onRefreshReturns: () -> Unit,
    onLoadMoreReturns: () -> Unit = {},
    onOpenCreateReturn: () -> Unit,
    onUpdateReturnDraft: ((SupplierReturnDraft) -> SupplierReturnDraft) -> Unit,
    onAddReturnLine: () -> Unit,
    onRemoveReturnLine: (String) -> Unit,
    onUpdateReturnLine: (String, (ReturnLineDraft) -> ReturnLineDraft) -> Unit,
    onDismissReturnDialog: () -> Unit,
    onDiscardReturnRetry: () -> Unit = {},
    onSubmitReturn: () -> Unit,
    onPrintReturnNotePdf: (SupplierReturnSummary) -> Unit,
    onArchiveReturnNotePdf: (SupplierReturnSummary) -> Unit,
    // Multi-line Purchase Invoices (with optional defaults for existing tests)
    onLoadMorePurchaseInvoices: () -> Unit = {},
    onOpenNewPurchaseInvoice: () -> Unit = {},
    onUpdatePurchaseInvoiceDraft: ((PurchaseInvoiceFormDraft) -> PurchaseInvoiceFormDraft) -> Unit = {},
    onAddPurchaseInvoiceLine: () -> Unit = {},
    onRemovePurchaseInvoiceLine: (String) -> Unit = {},
    onUpdatePurchaseInvoiceLine: (String, (PurchaseInvoiceLineDraft) -> PurchaseInvoiceLineDraft) -> Unit = { _, _ -> },
    onSelectProductForInvoiceLine: (String, PickerProductItem) -> Unit = { _, _ -> },
    onStartNewProductForInvoiceLine: (String, String) -> Unit = { _, _ -> },
    onPurchaseBarcodeScanned: (String) -> Unit = {},
    onSearchHsn: (String) -> Unit = {},
    onApplyBoxLabelOcr: (String, com.muhaasib.app.ocr.BoxLabelExtract) -> Unit = { _, _ -> },
    onSearchPickerProducts: (String) -> Unit = {},
    onSetPurchaseInvoiceDraftAttachment: (String, String, ByteArray, String?) -> Unit = { _, _, _, _ -> },
    onDismissPurchaseInvoiceDialog: () -> Unit = {},
    onDiscardPurchaseInvoiceRetry: () -> Unit = {},
    onSubmitPurchaseInvoice: () -> Unit = {},
    onRequestPurchaseInvoiceApproval: () -> Unit = {},
    onOpenPurchaseInvoiceDetail: (PurchaseInvoiceSummaryItemDto) -> Unit = {},
    onClosePurchaseInvoiceDetail: () -> Unit = {},
    onUploadDetailInvoiceAttachment: (String, String, String, ByteArray) -> Unit = { _, _, _, _ -> },
    onRetryDetailInvoiceAttachment: () -> Unit = {},
    onOpenReclassifyInvoiceDialog: (PurchaseInvoiceDetailDto) -> Unit = {},
    onUpdateReclassifyInvoiceDraft: ((ReclassifyPurchaseInvoiceDraft) -> ReclassifyPurchaseInvoiceDraft) -> Unit = {},
    onDismissReclassifyInvoiceDialog: () -> Unit = {},
    onDiscardReclassifyInvoiceRetry: () -> Unit = {},
    onSubmitReclassifyInvoice: () -> Unit = {},
    // Dismiss errors
    onDismissSuppliersError: () -> Unit,
    onDismissSupplierDetailError: () -> Unit,
    onDismissPurchasesError: () -> Unit,
    onDismissPurchaseDetailError: () -> Unit,
    onDismissReturnsError: () -> Unit,
    onDismissActionError: () -> Unit,
    ocrAvailable: Boolean = false,
    pendingOcrDraftCount: Int = 0,
    onOpenInvoiceOcr: () -> Unit = {},
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val activeLocale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)

    var pendingCapturePath by rememberSaveable { mutableStateOf<String?>(null) }
    var pendingAttachmentTarget by rememberSaveable(stateSaver = AttachmentTargetSaver) {
        mutableStateOf<AttachmentTarget?>(null)
    }

    val boxLabelOcrFailedMsg = stringResource(R.string.suppliers_box_label_ocr_failed)
    val ocrDisabledMsg = stringResource(R.string.ocr_disabled_message)
    val fileReadOrTooLargeMsg = stringResource(R.string.ocr_file_read_or_too_large)
    val handlePickedBytes: (AttachmentTarget?, String, String, ByteArray) -> Unit = { target, name, mime, bytes ->
        when {
            target == null -> Unit
            target.boxLabelLineId != null -> {
                scope.launch {
                    val ocrEnabled = withContext(Dispatchers.IO) {
                        com.muhaasib.app.ocr.OcrPreferences(context.applicationContext)
                            .load()
                            .enableInvoiceOcr
                    }
                    if (!ocrEnabled) {
                        onReportAttachmentError(ApiError("ocr_disabled", ocrDisabledMsg))
                        return@launch
                    }
                    val ocrResult = withContext(Dispatchers.IO) {
                        try {
                            val bridge = com.muhaasib.app.ocr.InvoiceOcrEngineProvider.create(context)
                            if (!bridge.isModulePresent) error(boxLabelOcrFailedMsg)
                            val raw = bridge.extractInvoice(bytes, mime, emptyList()).rawOcrText
                            Result.success(com.muhaasib.app.ocr.BoxLabelParser.parse(raw))
                        } catch (ce: CancellationException) {
                            throw ce
                        } catch (err: Throwable) {
                            Result.failure(err)
                        }
                    }
                    ocrResult.fold(
                        onSuccess = { extract ->
                            if (extract.suggestedName == null &&
                                extract.suggestedMrp == null &&
                                extract.suggestedHsnCode == null &&
                                extract.suggestedGstRate == null
                            ) {
                                onReportAttachmentError(ApiError("box_label_empty", boxLabelOcrFailedMsg))
                            } else {
                                onApplyBoxLabelOcr(target.boxLabelLineId, extract)
                            }
                        },
                        onFailure = { err ->
                            onReportAttachmentError(ApiError("box_label_ocr_failed", err.message ?: boxLabelOcrFailedMsg))
                        },
                    )
                }
            }
            target.invoiceId != null -> {
                if (state.selectedPurchaseInvoice?.id == target.invoiceId) {
                    onUploadDetailInvoiceAttachment(target.invoiceId, name, mime, bytes)
                } else {
                    onReportAttachmentError(
                        ApiError("attachment_target_changed", "The purchase invoice changed before the file was read."),
                    )
                }
            }
            target.invoiceDraftKey != null -> {
                if (state.purchaseInvoiceFormDraft?.idempotencyKey == target.invoiceDraftKey) {
                    onSetPurchaseInvoiceDraftAttachment(name, mime, bytes, target.invoiceDraftKey)
                } else {
                    onReportAttachmentError(
                        ApiError("attachment_target_changed", "The purchase invoice draft changed before the file was read."),
                    )
                }
            }
            target.purchaseId != null -> {
                if (state.selectedPurchase?.id == target.purchaseId) {
                    onUploadDetailAttachment(target.purchaseId, name, mime, bytes)
                } else {
                    onReportAttachmentError(
                        ApiError("attachment_target_changed", "The purchase changed before the file was read."),
                    )
                }
            }
            target.draftKey != null -> {
                if (state.purchaseFormDraft?.idempotencyKey == target.draftKey) {
                    onSetPurchaseDraftAttachment(name, mime, bytes, target.draftKey)
                } else {
                    onReportAttachmentError(
                        ApiError("attachment_target_changed", "The purchase draft changed before the file was read."),
                    )
                }
            }
        }
    }

    val filePickerLauncher = rememberLauncherForActivityResult(ActivityResultContracts.GetContent()) { uri: Uri? ->
        val capturedTarget = pendingAttachmentTarget
        pendingAttachmentTarget = null
        if (uri != null) {
            scope.launch {
                val readResult = withContext(Dispatchers.IO) { readAttachmentUri(context, uri) }
                readResult.fold(
                    onSuccess = { (name, mime, bytes) -> handlePickedBytes(capturedTarget, name, mime, bytes) },
                    onFailure = { err ->
                        onReportAttachmentError(
                            ApiError("attachment_read_failed", err.message ?: "Unable to read selected file."),
                        )
                    },
                )
            }
        }
    }

    val cameraLauncher = rememberLauncherForActivityResult(ActivityResultContracts.TakePicture()) { saved ->
        val file = pendingCapturePath?.let(::File)
        val capturedTarget = pendingAttachmentTarget
        pendingCapturePath = null
        pendingAttachmentTarget = null
        if (saved && file != null && file.exists()) {
            scope.launch {
                val bytesResult = withContext(Dispatchers.IO) {
                    try {
                        val size = file.length()
                        if (size <= 0L || size > ExpenseAttachmentValidator.MAX_SIZE_BYTES) {
                            Result.failure(IllegalStateException(fileReadOrTooLargeMsg))
                        } else {
                            Result.success(file.readBytes())
                        }
                    } catch (ce: CancellationException) {
                        throw ce
                    } catch (err: Throwable) {
                        Result.failure(err)
                    } finally {
                        file.delete()
                    }
                }
                bytesResult.fold(
                    onSuccess = { bytes ->
                        handlePickedBytes(capturedTarget, "invoice-${System.currentTimeMillis()}.jpg", "image/jpeg", bytes)
                    },
                    onFailure = { err ->
                        onReportAttachmentError(
                            ApiError("attachment_read_failed", err.message ?: fileReadOrTooLargeMsg),
                        )
                    },
                )
            }
        } else {
            file?.delete()
        }
    }

    val launchCameraCapture: (AttachmentTarget) -> Unit = { target ->
        pendingAttachmentTarget = target
        var createdFile: File? = null
        runCatching {
            val dir = File(context.cacheDir, "receipts").apply { mkdirs() }
            val file = File(dir, "invoice-${UUID.randomUUID()}.jpg")
            createdFile = file
            pendingCapturePath = file.absolutePath
            val uri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", file)
            cameraLauncher.launch(uri)
        }.onFailure { err ->
            createdFile?.delete()
            pendingCapturePath = null
            pendingAttachmentTarget = null
            onReportAttachmentError(
                ApiError("camera_unavailable", err.message ?: "Camera is unavailable on this device."),
            )
        }
    }

    val cameraPermissionDeniedMessage = stringResource(R.string.expenses_camera_permission_denied)
    val cameraPermissionLauncher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        val target = pendingAttachmentTarget
        if (granted && target != null) {
            launchCameraCapture(target)
        } else {
            pendingAttachmentTarget = null
            onReportAttachmentError(
                ApiError("camera_permission_denied", cameraPermissionDeniedMessage),
            )
        }
    }

    val startCamera: (AttachmentTarget) -> Unit = { target ->
        pendingAttachmentTarget = target
        if (ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
            launchCameraCapture(target)
        } else {
            cameraPermissionLauncher.launch(Manifest.permission.CAMERA)
        }
    }

    val startFilePicker: (AttachmentTarget) -> Unit = { target ->
        pendingAttachmentTarget = target
        filePickerLauncher.launch("*/*")
    }

    val suppliersFabLabel = when (state.activeTab) {
        SuppliersTab.SUPPLIERS -> stringResource(R.string.suppliers_add_supplier)
        SuppliersTab.PURCHASES -> stringResource(R.string.suppliers_new_purchase)
        SuppliersTab.RETURNS -> stringResource(R.string.suppliers_new_return)
    }

    ScreenFabContainer(
        fabSpec = RootFabSpec(
            icon = Icons.Default.Add,
            contentDescription = suppliersFabLabel,
            onClick = {
                when (state.activeTab) {
                    SuppliersTab.SUPPLIERS -> onOpenCreateSupplier()
                    SuppliersTab.PURCHASES -> onOpenNewPurchaseInvoice()
                    SuppliersTab.RETURNS -> onOpenCreateReturn()
                }
            },
        ),
    ) {
        Column(modifier = Modifier.fillMaxSize()) {
            if (state.actionError != null) {
                ApiErrorBanner(
                    error = state.actionError,
                    onDismiss = onDismissActionError,
                    screenContext = "Suppliers & Purchases",
                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 6.dp),
                )
            }

            PrimaryTabRow(selectedTabIndex = state.activeTab.ordinal) {
                Tab(
                    selected = state.activeTab == SuppliersTab.SUPPLIERS,
                    onClick = { onSelectTab(SuppliersTab.SUPPLIERS) },
                    text = { Text(stringResource(R.string.suppliers_tab_suppliers), maxLines = 1, overflow = TextOverflow.Ellipsis) },
                )
                Tab(
                    selected = state.activeTab == SuppliersTab.PURCHASES,
                    onClick = { onSelectTab(SuppliersTab.PURCHASES) },
                    text = { Text(stringResource(R.string.suppliers_tab_purchases), maxLines = 1, overflow = TextOverflow.Ellipsis) },
                )
                Tab(
                    selected = state.activeTab == SuppliersTab.RETURNS,
                    onClick = { onSelectTab(SuppliersTab.RETURNS) },
                    text = { Text(stringResource(R.string.suppliers_tab_returns), maxLines = 1, overflow = TextOverflow.Ellipsis) },
                )
            }

            when (state.activeTab) {
                SuppliersTab.SUPPLIERS -> SuppliersTabContent(
                    state = state,
                    onSearchChanged = onSupplierSearchChanged,
                    onSearch = onSearchSuppliers,
                    onRefresh = onRefreshAll,
                    onLoadMore = onLoadMoreSuppliers,
                    onOpenSupplier = onOpenSupplierDetail,
                    onEditSupplier = onOpenEditSupplier,
                    onRecordPayment = onOpenRecordTransaction,
                    onDismissError = onDismissSuppliersError,
                )
                SuppliersTab.PURCHASES -> PurchaseInvoicesTabContent(
                    state = state,
                    activeBranchName = activeBranchName,
                    onSetBranchScoped = onSetPurchaseBranchScoped,
                    onSetFilter = onSetPurchaseClassificationFilter,
                    onRefresh = onRefreshAll,
                    onLoadMore = onLoadMorePurchaseInvoices,
                    onOpenInvoice = onOpenPurchaseInvoiceDetail,
                    onDismissError = onDismissPurchasesError,
                    ocrAvailable = ocrAvailable,
                    pendingOcrDraftCount = pendingOcrDraftCount,
                    onOpenInvoiceOcr = onOpenInvoiceOcr,
                )
                SuppliersTab.RETURNS -> ReturnsTabContent(
                    state = state,
                    locale = activeLocale,
                    todayLabel = todayLabel,
                    yesterdayLabel = yesterdayLabel,
                    onSelectSupplier = onSelectReturnsSupplier,
                    onRefresh = onRefreshReturns,
                    onLoadMore = onLoadMoreReturns,
                    onPrintPdf = onPrintReturnNotePdf,
                    onArchivePdf = onArchiveReturnNotePdf,
                    onDismissError = onDismissReturnsError,
                )
            }
        }
    }

    // ─── Sheets & Dialogs ─────────────────────────────────────────────────────

    state.supplierFormDraft?.let { draft ->
        SupplierFormSheet(
            draft = draft,
            onUpdate = onUpdateSupplierForm,
            onDismiss = onDismissSupplierForm,
            onSubmit = onSubmitSupplierForm,
        )
    }

    state.selectedSupplier?.let { supplier ->
        SupplierDetailSheet(
            supplier = supplier,
            state = state,
            locale = activeLocale,
            todayLabel = todayLabel,
            yesterdayLabel = yesterdayLabel,
            onClose = onCloseSupplierDetail,
            onEdit = { onOpenEditSupplier(supplier) },
            onRecordTransaction = { onOpenRecordTransaction(supplier) },
            onSelectTypeFilter = onSetLedgerTypeFilter,
            onLoadMore = onLoadMoreSupplierTxns,
            onDismissError = onDismissSupplierDetailError,
        )
    }

    state.transactionDraft?.let { draft ->
        RecordSupplierTransactionSheet(
            draft = draft,
            paymentAccounts = state.paymentAccounts,
            approvedApprovals = state.approvedApprovalsForSupplier(draft.supplierId),
            branchId = state.activeBranchId,
            onUpdate = onUpdateTransactionDraft,
            onRequestApproval = onRequestTransactionApproval,
            onDiscardRetry = onDiscardTransactionRetry,
            onDismiss = onDismissTransactionDialog,
            onSubmit = onSubmitTransaction,
        )
    }

    state.purchaseInvoiceFormDraft?.let { draft ->
        PurchaseInvoiceFormDialog(
            draft = draft,
            isOnline = state.isOnline,
            isOwner = state.isOwner,
            suppliers = state.suppliers,
            paymentAccounts = state.paymentAccounts,
            approvedApprovals = state.approvedApprovalsForSupplier(draft.supplierId),
            branchId = state.activeBranchId,
            pickerQuery = state.pickerQuery,
            pickerResults = state.pickerResults,
            isSearchingProducts = state.isSearchingProducts,
            isSyncingProducts = state.isSyncingProducts,
            onSyncProducts = onSyncProducts,
            onPickerQueryChanged = onSearchPickerProducts,
            onUpdate = onUpdatePurchaseInvoiceDraft,
            onAddLine = onAddPurchaseInvoiceLine,
            onRemoveLine = onRemovePurchaseInvoiceLine,
            onUpdateLine = onUpdatePurchaseInvoiceLine,
            onSelectProductForLine = onSelectProductForInvoiceLine,
            onStartNewProductForLine = onStartNewProductForInvoiceLine,
            onPurchaseBarcodeScanned = onPurchaseBarcodeScanned,
            isLookingUpBarcode = state.isLookingUpBarcode,
            hsnQuery = state.hsnSearchQuery,
            hsnResults = state.hsnResults,
            isSearchingHsn = state.isSearchingHsn,
            onSearchHsn = onSearchHsn,
            onScanBoxLabel = { lineId -> startCamera(AttachmentTarget(boxLabelLineId = lineId)) },
            onPickAttachment = { startFilePicker(AttachmentTarget(invoiceDraftKey = draft.idempotencyKey)) },
            onCaptureAttachment = { startCamera(AttachmentTarget(invoiceDraftKey = draft.idempotencyKey)) },
            onRequestApproval = onRequestPurchaseInvoiceApproval,
            onDiscardRetry = onDiscardPurchaseInvoiceRetry,
            onDismiss = onDismissPurchaseInvoiceDialog,
            onSubmit = onSubmitPurchaseInvoice,
        )
    }

    state.selectedPurchaseInvoice?.let { invoice ->
        PurchaseInvoiceDetailDialog(
            invoice = invoice,
            attachments = state.selectedPurchaseInvoiceAttachments,
            isLoadingAttachments = state.isLoadingPurchaseInvoiceAttachments,
            isUploading = state.isUploadingPurchaseInvoiceAttachment,
            hasFailedUpload = state.failedPurchaseInvoiceAttachment != null,
            error = state.purchaseInvoiceDetailError,
            onPickAttachment = { startFilePicker(AttachmentTarget(invoiceId = invoice.id)) },
            onCaptureAttachment = { startCamera(AttachmentTarget(invoiceId = invoice.id)) },
            onRetryUpload = onRetryDetailInvoiceAttachment,
            onOpenReclassify = { onOpenReclassifyInvoiceDialog(invoice) },
            onDismissError = onDismissPurchaseDetailError,
            onClose = onClosePurchaseInvoiceDetail,
        )
    }

    state.reclassifyInvoiceDraft?.let { draft ->
        ReclassifyPurchaseInvoiceDialog(
            draft = draft,
            isOwner = state.isOwner,
            onUpdate = onUpdateReclassifyInvoiceDraft,
            onDiscardRetry = onDiscardReclassifyInvoiceRetry,
            onDismiss = onDismissReclassifyInvoiceDialog,
            onSubmit = onSubmitReclassifyInvoice,
        )
    }

    state.purchaseFormDraft?.let { draft ->
        NewPurchaseSheet(
            draft = draft,
            products = state.products,
            suppliers = state.suppliers,
            paymentAccounts = state.paymentAccounts,
            approvedApprovals = state.approvedApprovalsForSupplier(draft.supplierId),
            branchId = state.activeBranchId,
            isSyncingProducts = state.isSyncingProducts,
            onSyncProducts = onSyncProducts,
            onUpdate = onUpdatePurchaseDraft,
            onPickAttachment = { startFilePicker(AttachmentTarget(draftKey = draft.idempotencyKey)) },
            onCaptureAttachment = { startCamera(AttachmentTarget(draftKey = draft.idempotencyKey)) },
            onRequestApproval = onRequestPurchaseApproval,
            onDiscardRetry = onDiscardPurchaseRetry,
            onDismiss = onDismissPurchaseDialog,
            onSubmit = onSubmitPurchase,
        )
    }

    state.selectedPurchase?.let { purchase ->
        val productName = state.products.find { it.id == purchase.productId }?.name ?: purchase.productId.take(8)
        PurchaseDetailSheet(
            purchase = purchase,
            productName = productName,
            locale = activeLocale,
            todayLabel = todayLabel,
            yesterdayLabel = yesterdayLabel,
            attachments = state.selectedPurchaseAttachments,
            isLoadingAttachments = state.isLoadingPurchaseAttachments,
            isUploading = state.isUploadingPurchaseAttachment,
            hasFailedUpload = state.failedPurchaseAttachment != null,
            error = state.purchaseDetailError,
            onPickAttachment = { startFilePicker(AttachmentTarget(purchaseId = purchase.id)) },
            onCaptureAttachment = { startCamera(AttachmentTarget(purchaseId = purchase.id)) },
            onRetryUpload = onRetryDetailAttachment,
            onOpenReclassify = { onOpenReclassifyDialog(purchase) },
            onDismissError = onDismissPurchaseDetailError,
            onClose = onClosePurchaseDetail,
        )
    }

    state.reclassifyDraft?.let { draft ->
        ReclassifyPurchaseSheet(
            draft = draft,
            onUpdate = onUpdateReclassifyDraft,
            onDiscardRetry = onDiscardReclassifyRetry,
            onDismiss = onDismissReclassifyDialog,
            onSubmit = onSubmitReclassify,
        )
    }

    state.returnDraft?.let { draft ->
        CreateSupplierReturnSheet(
            draft = draft,
            suppliers = state.suppliers,
            products = state.products,
            onUpdate = onUpdateReturnDraft,
            onAddLine = onAddReturnLine,
            onRemoveLine = onRemoveReturnLine,
            onUpdateLine = onUpdateReturnLine,
            onDiscardRetry = onDiscardReturnRetry,
            onDismiss = onDismissReturnDialog,
            onSubmit = onSubmitReturn,
        )
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun SuppliersTabContent(
    state: SuppliersUiState,
    onSearchChanged: (String) -> Unit,
    onSearch: () -> Unit,
    onRefresh: () -> Unit,
    onLoadMore: () -> Unit,
    onOpenSupplier: (SupplierDto) -> Unit,
    onEditSupplier: (SupplierDto) -> Unit,
    onRecordPayment: (SupplierDto) -> Unit,
    onDismissError: () -> Unit,
) {
    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 16.dp),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            OutlinedTextField(
                value = state.supplierSearch,
                onValueChange = onSearchChanged,
                placeholder = {
                    Text(
                        stringResource(R.string.suppliers_search_hint),
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                },
                singleLine = true,
                shape = MuhaasibShapeTokens.Pill,
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                keyboardActions = KeyboardActions(onSearch = { onSearch() }),
                modifier = Modifier.weight(1f),
                trailingIcon = {
                    IconButton(onClick = onSearch, modifier = Modifier.size(48.dp)) {
                        Icon(Icons.Default.Search, contentDescription = stringResource(R.string.action_search))
                    }
                },
            )
            IconButton(onClick = onRefresh, modifier = Modifier.size(48.dp)) {
                if (state.isLoadingSuppliers) {
                    MuhaasibLoadingIndicator(size = 20.dp)
                } else {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }
        }

        if (state.suppliersError != null) {
            ApiErrorBanner(
                error = state.suppliersError,
                actionLabel = stringResource(R.string.action_retry),
                onAction = onSearch,
                onDismiss = onDismissError,
                screenContext = "Suppliers",
                modifier = Modifier.padding(bottom = 8.dp),
            )
        }

        PullToRefreshBox(
            isRefreshing = state.isLoadingSuppliers && state.suppliers.isNotEmpty(),
            onRefresh = onRefresh,
            modifier = Modifier
                .weight(1f)
                .fillMaxWidth(),
        ) {
            when {
                state.isLoadingSuppliers && state.suppliers.isEmpty() -> SkeletonListPlaceholder(rowCount = 5)
                state.suppliers.isEmpty() -> Box(
                    modifier = Modifier
                        .fillMaxSize()
                        .padding(bottom = 80.dp),
                    contentAlignment = Alignment.Center,
                ) {
                    EmptyState(
                        illustrationRes = R.drawable.ic_empty_search,
                        title = stringResource(R.string.suppliers_empty_list),
                        message = stringResource(R.string.suppliers_empty_subtitle),
                    )
                }
                else -> LazyColumn(
                    modifier = Modifier.fillMaxSize(),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                    contentPadding = PaddingValues(bottom = 96.dp),
                ) {
                    items(state.suppliers, key = { it.id }) { supplier ->
                        Surface(
                            shape = MaterialTheme.shapes.large,
                            color = MaterialTheme.colorScheme.surfaceContainerLow,
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(MaterialTheme.shapes.large)
                                .clickable { onOpenSupplier(supplier) },
                        ) {
                            Column(
                                modifier = Modifier.padding(16.dp),
                                verticalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    InitialsAvatar(name = supplier.name, size = 44.dp)
                                    Column(modifier = Modifier.weight(1f)) {
                                        Text(
                                            text = supplier.name,
                                            style = MaterialTheme.typography.titleMedium,
                                            fontWeight = FontWeight.SemiBold,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                        )
                                        val sub = listOfNotNull(supplier.brandOrCategory, supplier.phone)
                                            .filter { it.isNotBlank() }
                                            .joinToString(" • ")
                                        if (sub.isNotEmpty()) {
                                            Text(
                                                sub,
                                                style = MaterialTheme.typography.bodySmall,
                                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                        }
                                    }
                                    IconButton(
                                        onClick = { onEditSupplier(supplier) },
                                        modifier = Modifier.size(48.dp),
                                    ) {
                                        Icon(Icons.Default.Edit, contentDescription = stringResource(R.string.action_edit))
                                    }
                                    IconButton(
                                        onClick = { onRecordPayment(supplier) },
                                        modifier = Modifier.size(48.dp),
                                    ) {
                                        Icon(
                                            Icons.Default.Payments,
                                            contentDescription = stringResource(R.string.suppliers_record_payment),
                                            tint = MaterialTheme.colorScheme.primary,
                                        )
                                    }
                                }
                                if (!supplier.address.isNullOrBlank()) {
                                    Text(
                                        text = supplier.address,
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                        maxLines = 2,
                                        overflow = TextOverflow.Ellipsis,
                                    )
                                }
                            }
                        }
                    }
                    if (state.suppliersHasMore) {
                        item("load_more_suppliers") {
                            OutlinedButton(
                                onClick = onLoadMore,
                                enabled = !state.isLoadingSuppliers,
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .heightIn(min = 48.dp)
                                    .padding(vertical = 4.dp),
                            ) {
                                Text(stringResource(R.string.action_load_more))
                            }
                        }
                    }
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ReturnsTabContent(
    state: SuppliersUiState,
    locale: Locale,
    todayLabel: String,
    yesterdayLabel: String,
    onSelectSupplier: (String) -> Unit,
    onRefresh: () -> Unit,
    onLoadMore: () -> Unit,
    onPrintPdf: (SupplierReturnSummary) -> Unit,
    onArchivePdf: (SupplierReturnSummary) -> Unit,
    onDismissError: () -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val selectedName = state.suppliers.find { it.id == state.returnsSupplierId }?.name
        ?: stringResource(R.string.suppliers_select_supplier)

    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 16.dp),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            ExposedDropdownMenuBox(
                expanded = expanded,
                onExpandedChange = { expanded = !expanded },
                modifier = Modifier.weight(1f),
            ) {
                OutlinedTextField(
                    value = selectedName,
                    onValueChange = {},
                    readOnly = true,
                    label = { Text(stringResource(R.string.suppliers_supplier_label)) },
                    trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded) },
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier
                        .menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable)
                        .fillMaxWidth(),
                )
                ExposedDropdownMenu(
                    expanded = expanded,
                    onDismissRequest = { expanded = false },
                ) {
                    state.suppliers.forEach { supplier ->
                        DropdownMenuItem(
                            text = { Text(supplier.name) },
                            onClick = {
                                onSelectSupplier(supplier.id)
                                expanded = false
                            },
                        )
                    }
                }
            }
            IconButton(onClick = onRefresh, modifier = Modifier.size(48.dp)) {
                if (state.isLoadingReturns) {
                    MuhaasibLoadingIndicator(size = 20.dp)
                } else {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }
        }

        if (state.returnsError != null) {
            ApiErrorBanner(
                error = state.returnsError,
                actionLabel = stringResource(R.string.action_retry),
                onAction = onRefresh,
                onDismiss = onDismissError,
                screenContext = "Supplier Returns",
                modifier = Modifier.padding(bottom = 8.dp),
            )
        }

        PullToRefreshBox(
            isRefreshing = state.isLoadingReturns && state.visibleReturns.isNotEmpty(),
            onRefresh = onRefresh,
            modifier = Modifier
                .weight(1f)
                .fillMaxWidth(),
        ) {
            when {
                state.isLoadingReturns && state.visibleReturns.isEmpty() -> SkeletonListPlaceholder(rowCount = 4)
                state.visibleReturns.isEmpty() -> Box(
                    modifier = Modifier
                        .fillMaxSize()
                        .padding(bottom = 80.dp),
                    contentAlignment = Alignment.Center,
                ) {
                    EmptyState(
                        illustrationRes = R.drawable.ic_empty_inbox,
                        title = stringResource(R.string.suppliers_empty_returns),
                        message = stringResource(R.string.suppliers_returns_hint),
                    )
                }
                else -> LazyColumn(
                    modifier = Modifier.fillMaxSize(),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                    contentPadding = PaddingValues(bottom = 96.dp),
                ) {
                    items(state.visibleReturns, key = { it.returnId }) { ret ->
                        val isBusy = state.busyReturnId == ret.returnId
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
                                        text = ret.returnNumber,
                                        style = MaterialTheme.typography.titleMedium,
                                        fontWeight = FontWeight.SemiBold,
                                    )
                                    CurrencyText(
                                        amount = ret.totalAmount,
                                        style = MaterialTheme.typography.titleMedium,
                                    )
                                }
                                Row(
                                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    Text(
                                        text = MuhaasibDateFormatters.friendlyDate(
                                            isoDate = ret.returnDate,
                                            locale = locale,
                                            todayLabel = todayLabel,
                                            yesterdayLabel = yesterdayLabel,
                                        ),
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                    ret.settlementType?.takeIf { it.isNotBlank() }?.let { st ->
                                        StatusPill(
                                            text = st,
                                            tone = StatusTone.INFO,
                                        )
                                    }
                                }
                                if (!ret.reason.isNullOrBlank()) {
                                    Text(
                                        ret.reason,
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.End,
                                ) {
                                    TextButton(onClick = { onPrintPdf(ret) }, enabled = !isBusy) {
                                        Icon(Icons.Default.Print, contentDescription = null, modifier = Modifier.size(16.dp))
                                        Spacer(Modifier.width(4.dp))
                                        Text(stringResource(R.string.suppliers_print_return_note))
                                    }
                                    TextButton(onClick = { onArchivePdf(ret) }, enabled = !isBusy) {
                                        Icon(Icons.Default.Archive, contentDescription = null, modifier = Modifier.size(16.dp))
                                        Spacer(Modifier.width(4.dp))
                                        Text(stringResource(R.string.suppliers_archive_return_note))
                                    }
                                }
                            }
                        }
                    }
                    if (state.returnsHasMore) {
                        item("load_more_returns") {
                            OutlinedButton(
                                onClick = onLoadMore,
                                enabled = !state.isLoadingReturns,
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .heightIn(min = 48.dp)
                                    .padding(vertical = 4.dp),
                            ) {
                                Text(stringResource(R.string.action_load_more))
                            }
                        }
                    }
                }
            }
        }
    }
}

internal fun readAttachmentUri(context: Context, uri: Uri): Result<Triple<String, String, ByteArray>> = runCatching {
    val resolver = context.contentResolver
    var fileName = "invoice"
    resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { cursor ->
        if (cursor.moveToFirst()) {
            val idx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
            if (idx >= 0 && !cursor.isNull(idx)) {
                fileName = cursor.getString(idx)
            }
        }
    }
    val mimeType = resolver.getType(uri)?.trim()?.lowercase(Locale.ROOT)
        ?: ExpenseAttachmentValidator.inferContentTypeFromName(fileName)
        ?: "application/octet-stream"
    val maxBytes = ExpenseAttachmentValidator.MAX_SIZE_BYTES + 1L
    val out = ByteArrayOutputStream()
    resolver.openInputStream(uri)?.use { input ->
        val buf = ByteArray(8192)
        var total = 0L
        while (true) {
            val read = input.read(buf)
            if (read <= 0) break
            total += read
            if (total > maxBytes) {
                error("Attachment exceeds maximum allowed size of 10 MB.")
            }
            out.write(buf, 0, read)
        }
    } ?: error("Unable to open selected file.")
    Triple(fileName, mimeType, out.toByteArray())
}
