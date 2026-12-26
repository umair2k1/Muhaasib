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
import androidx.compose.material.icons.filled.Archive
import androidx.compose.material.icons.filled.AttachFile
import androidx.compose.material.icons.filled.CameraAlt
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.LocalShipping
import androidx.compose.material.icons.filled.Payments
import androidx.compose.material.icons.filled.Print
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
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
import androidx.compose.material3.Tab
import androidx.compose.material3.TabRow
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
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
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.data.repository.ExpenseAttachmentValidator
import com.muhaasib.app.data.repository.PurchaseDocumentClassifications
import com.muhaasib.app.data.repository.PurchaseItemDto
import com.muhaasib.app.data.repository.SupplierDto
import com.muhaasib.app.data.repository.SupplierLedgerEntryTypes
import com.muhaasib.app.data.repository.SupplierPaymentModes
import com.muhaasib.app.data.repository.SupplierReturnSettlementTypes
import com.muhaasib.app.data.repository.SupplierReturnSummary
import com.muhaasib.app.data.repository.SupplierTransactionDto
import com.muhaasib.app.data.repository.SupplierTransactionTypes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.ScreenFabContainer
import com.muhaasib.app.ui.components.Formatters
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.ByteArrayOutputStream
import java.io.File
import java.math.BigDecimal
import java.util.UUID

private data class AttachmentTarget(
    val purchaseId: String? = null,
    val draftKey: String? = null,
    val invoiceId: String? = null,
    val invoiceDraftKey: String? = null,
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
    onSearchPickerProducts: (String) -> Unit = {},
    onSetPurchaseInvoiceDraftAttachment: (String, String, ByteArray, String?) -> Unit = { _, _, _, _ -> },
    onDismissPurchaseInvoiceDialog: () -> Unit = {},
    onDiscardPurchaseInvoiceRetry: () -> Unit = {},
    onSubmitPurchaseInvoice: () -> Unit = {},
    onRequestPurchaseInvoiceApproval: () -> Unit = {},
    onOpenPurchaseInvoiceDetail: (com.muhaasib.app.data.repository.PurchaseInvoiceSummaryItemDto) -> Unit = {},
    onClosePurchaseInvoiceDetail: () -> Unit = {},
    onUploadDetailInvoiceAttachment: (String, String, String, ByteArray) -> Unit = { _, _, _, _ -> },
    onRetryDetailInvoiceAttachment: () -> Unit = {},
    onOpenReclassifyInvoiceDialog: (com.muhaasib.app.data.repository.PurchaseInvoiceDetailDto) -> Unit = {},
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
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var pendingCaptureFile by remember { mutableStateOf<File?>(null) }
    var pendingAttachmentTarget by remember { mutableStateOf<AttachmentTarget?>(null) }

    val handlePickedBytes: (AttachmentTarget?, String, String, ByteArray) -> Unit = { target, name, mime, bytes ->
        when {
            target == null -> Unit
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
        val file = pendingCaptureFile
        val capturedTarget = pendingAttachmentTarget
        pendingCaptureFile = null
        pendingAttachmentTarget = null
        if (saved && file != null && file.exists()) {
            scope.launch {
                val bytesResult = withContext(Dispatchers.IO) {
                    runCatching { file.readBytes() }.also { file.delete() }
                }
                bytesResult.fold(
                    onSuccess = { bytes ->
                        handlePickedBytes(capturedTarget, "invoice-${System.currentTimeMillis()}.jpg", "image/jpeg", bytes)
                    },
                    onFailure = { err ->
                        onReportAttachmentError(
                            ApiError("attachment_read_failed", err.message ?: "Unable to read captured photo."),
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
        runCatching {
            val dir = File(context.cacheDir, "receipts").apply { mkdirs() }
            val file = File(dir, "invoice-${UUID.randomUUID()}.jpg")
            pendingCaptureFile = file
            val uri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", file)
            cameraLauncher.launch(uri)
        }.onFailure { err ->
            pendingCaptureFile?.delete()
            pendingCaptureFile = null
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
        Column(
            modifier = Modifier.fillMaxSize(),
        ) {
            if (state.actionError != null) {
                ApiErrorBanner(
                    error = state.actionError,
                    onDismiss = onDismissActionError,
                    screenContext = "Suppliers & Purchases",
                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 6.dp),
                )
            }

            TabRow(selectedTabIndex = state.activeTab.ordinal) {
                Tab(
                    selected = state.activeTab == SuppliersTab.SUPPLIERS,
                    onClick = { onSelectTab(SuppliersTab.SUPPLIERS) },
                    text = { Text(stringResource(R.string.suppliers_tab_suppliers)) },
                )
                Tab(
                    selected = state.activeTab == SuppliersTab.PURCHASES,
                    onClick = { onSelectTab(SuppliersTab.PURCHASES) },
                    text = { Text(stringResource(R.string.suppliers_tab_purchases)) },
                )
                Tab(
                    selected = state.activeTab == SuppliersTab.RETURNS,
                    onClick = { onSelectTab(SuppliersTab.RETURNS) },
                    text = { Text(stringResource(R.string.suppliers_tab_returns)) },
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
                )
                SuppliersTab.RETURNS -> ReturnsTabContent(
                    state = state,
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

    // ─── Dialogs ──────────────────────────────────────────────────────────────

    state.supplierFormDraft?.let { draft ->
        SupplierFormDialog(
            draft = draft,
            onUpdate = onUpdateSupplierForm,
            onDismiss = onDismissSupplierForm,
            onSubmit = onSubmitSupplierForm,
        )
    }

    state.selectedSupplier?.let { supplier ->
        SupplierDetailDialog(
            supplier = supplier,
            state = state,
            onClose = onCloseSupplierDetail,
            onEdit = { onOpenEditSupplier(supplier) },
            onRecordTransaction = { onOpenRecordTransaction(supplier) },
            onSelectTypeFilter = onSetLedgerTypeFilter,
            onLoadMore = onLoadMoreSupplierTxns,
            onDismissError = onDismissSupplierDetailError,
        )
    }

    state.transactionDraft?.let { draft ->
        RecordSupplierTransactionDialog(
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
        NewPurchaseDialog(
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
        PurchaseDetailDialog(
            purchase = purchase,
            productName = productName,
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
        ReclassifyPurchaseDialog(
            draft = draft,
            onUpdate = onUpdateReclassifyDraft,
            onDiscardRetry = onDiscardReclassifyRetry,
            onDismiss = onDismissReclassifyDialog,
            onSubmit = onSubmitReclassify,
        )
    }

    state.returnDraft?.let { draft ->
        CreateSupplierReturnDialog(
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

// ─── Suppliers Tab ────────────────────────────────────────────────────────────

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
    Column(modifier = Modifier.fillMaxSize().padding(horizontal = 12.dp)) {
        Row(
            modifier = Modifier.fillMaxWidth().padding(vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            OutlinedTextField(
                value = state.supplierSearch,
                onValueChange = onSearchChanged,
                label = { Text(stringResource(R.string.suppliers_search_hint)) },
                singleLine = true,
                modifier = Modifier.weight(1f),
                trailingIcon = {
                    IconButton(onClick = onSearch) {
                        Icon(Icons.Default.Search, contentDescription = stringResource(R.string.action_search))
                    }
                },
            )
            IconButton(onClick = onRefresh) {
                Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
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

        if (state.isLoadingSuppliers && state.suppliers.isEmpty()) {
            Column(
                modifier = Modifier.fillMaxWidth().padding(32.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
            ) { CircularProgressIndicator() }
        } else if (state.suppliers.isEmpty()) {
            EmptyStateCard(text = stringResource(R.string.suppliers_empty_list))
        } else {
            LazyColumn(
                modifier = Modifier.fillMaxSize(),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                items(state.suppliers, key = { it.id }) { supplier ->
                    Card(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable { onOpenSupplier(supplier) },
                    ) {
                        Column(modifier = Modifier.padding(12.dp)) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(
                                        text = supplier.name,
                                        style = MaterialTheme.typography.titleMedium,
                                        fontWeight = FontWeight.SemiBold,
                                    )
                                    val sub = listOfNotNull(supplier.brandOrCategory, supplier.phone)
                                        .filter { it.isNotBlank() }
                                        .joinToString(" • ")
                                    if (sub.isNotEmpty()) {
                                        Text(sub, style = MaterialTheme.typography.bodySmall)
                                    }
                                }
                                Row {
                                    IconButton(onClick = { onEditSupplier(supplier) }) {
                                        Icon(Icons.Default.Edit, contentDescription = stringResource(R.string.action_edit))
                                    }
                                    IconButton(onClick = { onRecordPayment(supplier) }) {
                                        Icon(Icons.Default.Payments, contentDescription = stringResource(R.string.suppliers_record_payment))
                                    }
                                }
                            }
                            if (!supplier.address.isNullOrBlank()) {
                                Text(
                                    text = supplier.address,
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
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
                            modifier = Modifier.fillMaxWidth().padding(vertical = 8.dp),
                        ) {
                            Text(stringResource(R.string.action_load_more))
                        }
                    }
                }
                item("suppliers_spacer") { Spacer(Modifier.height(72.dp)) }
            }
        }
    }
}

// ─── Purchases Tab ────────────────────────────────────────────────────────────

@Composable
private fun PurchasesTabContent(
    state: SuppliersUiState,
    activeBranchName: String?,
    onSetBranchScoped: (Boolean) -> Unit,
    onSetFilter: (PurchaseClassificationFilter) -> Unit,
    onRefresh: () -> Unit,
    onLoadMore: () -> Unit,
    onOpenPurchase: (PurchaseItemDto) -> Unit,
    onDismissError: () -> Unit,
) {
    Column(modifier = Modifier.fillMaxSize().padding(horizontal = 12.dp)) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .horizontalScroll(rememberScrollState())
                .padding(vertical = 8.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            FilterChip(
                selected = state.purchaseBranchScoped,
                onClick = { onSetBranchScoped(!state.purchaseBranchScoped) },
                label = {
                    Text(
                        if (state.purchaseBranchScoped) {
                            activeBranchName ?: stringResource(R.string.suppliers_filter_this_shop)
                        } else {
                            stringResource(R.string.suppliers_filter_all_shops)
                        },
                    )
                },
            )
            PurchaseClassificationFilter.entries.forEach { filter ->
                FilterChip(
                    selected = state.purchaseClassificationFilter == filter,
                    onClick = { onSetFilter(filter) },
                    label = {
                        Text(
                            when (filter) {
                                PurchaseClassificationFilter.ALL -> stringResource(R.string.suppliers_filter_all)
                                PurchaseClassificationFilter.UNBILLED -> stringResource(R.string.suppliers_class_unbilled)
                                PurchaseClassificationFilter.INVOICED -> stringResource(R.string.suppliers_class_invoiced)
                            },
                        )
                    },
                )
            }
            IconButton(onClick = onRefresh) {
                Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
            }
        }

        if (state.purchasesError != null) {
            ApiErrorBanner(
                error = state.purchasesError,
                actionLabel = stringResource(R.string.action_retry),
                onAction = onRefresh,
                onDismiss = onDismissError,
                screenContext = "Purchases",
                modifier = Modifier.padding(bottom = 8.dp),
            )
        }

        if (state.isLoadingPurchases && state.purchases.isEmpty()) {
            Column(
                modifier = Modifier.fillMaxWidth().padding(32.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
            ) { CircularProgressIndicator() }
        } else if (state.purchases.isEmpty()) {
            EmptyStateCard(text = stringResource(R.string.suppliers_empty_purchases))
        } else {
            LazyColumn(
                modifier = Modifier.fillMaxSize(),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                items(state.purchases, key = { it.id }) { purchase ->
                    val productName = state.products.find { it.id == purchase.productId }?.name
                        ?: purchase.productId.take(8)
                    val party = purchase.supplierName ?: purchase.sellerName
                        ?: stringResource(R.string.suppliers_walk_in_supplier)
                    Card(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clickable { onOpenPurchase(purchase) },
                    ) {
                        Column(modifier = Modifier.padding(12.dp)) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(
                                    text = productName,
                                    style = MaterialTheme.typography.titleMedium,
                                    fontWeight = FontWeight.SemiBold,
                                    modifier = Modifier.weight(1f),
                                )
                                AssistChip(
                                    onClick = {},
                                    label = { Text(purchase.documentClassification, style = MaterialTheme.typography.labelSmall) },
                                )
                            }
                            Text(
                                text = "$party • ${purchase.purchaseDate} • Qty ${purchase.qty}",
                                style = MaterialTheme.typography.bodySmall,
                            )
                            Spacer(Modifier.height(4.dp))
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                Text(
                                    text = stringResource(R.string.suppliers_total_label, Formatters.currency(purchase.totalAmount)),
                                    style = MaterialTheme.typography.bodyMedium,
                                    fontWeight = FontWeight.Medium,
                                )
                                if (purchase.outstandingAmount > BigDecimal.ZERO) {
                                    Text(
                                        text = stringResource(R.string.suppliers_due_label, Formatters.currency(purchase.outstandingAmount)),
                                        style = MaterialTheme.typography.bodySmall,
                                        color = MaterialTheme.colorScheme.error,
                                        fontWeight = FontWeight.SemiBold,
                                    )
                                }
                            }
                        }
                    }
                }
                if (state.purchasesHasMore) {
                    item("load_more_purchases") {
                        OutlinedButton(
                            onClick = onLoadMore,
                            enabled = !state.isLoadingPurchases,
                            modifier = Modifier.fillMaxWidth().padding(vertical = 8.dp),
                        ) {
                            Text(stringResource(R.string.action_load_more))
                        }
                    }
                }
                item("purchases_spacer") { Spacer(Modifier.height(72.dp)) }
            }
        }
    }
}

// ─── Returns Tab ──────────────────────────────────────────────────────────────

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ReturnsTabContent(
    state: SuppliersUiState,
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

    Column(modifier = Modifier.fillMaxSize().padding(horizontal = 12.dp)) {
        Row(
            modifier = Modifier.fillMaxWidth().padding(vertical = 8.dp),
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
                    modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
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
            IconButton(onClick = onRefresh) {
                Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
            }
        }

        Text(
            text = stringResource(R.string.suppliers_returns_hint),
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            modifier = Modifier.padding(bottom = 8.dp),
        )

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

        if (state.isLoadingReturns && state.visibleReturns.isEmpty()) {
            Column(
                modifier = Modifier.fillMaxWidth().padding(32.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
            ) { CircularProgressIndicator() }
        } else if (state.visibleReturns.isEmpty()) {
            EmptyStateCard(text = stringResource(R.string.suppliers_empty_returns))
        } else {
            LazyColumn(
                modifier = Modifier.fillMaxSize(),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                items(state.visibleReturns, key = { it.returnId }) { ret ->
                    val isBusy = state.busyReturnId == ret.returnId
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Column(modifier = Modifier.padding(12.dp)) {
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
                                Text(
                                    text = Formatters.currency(ret.totalAmount),
                                    style = MaterialTheme.typography.titleSmall,
                                    fontWeight = FontWeight.Bold,
                                )
                            }
                            Text(
                                text = listOfNotNull(ret.returnDate, ret.settlementType).joinToString(" • "),
                                style = MaterialTheme.typography.bodySmall,
                            )
                            if (!ret.reason.isNullOrBlank()) {
                                Text(ret.reason, style = MaterialTheme.typography.bodySmall)
                            }
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.End,
                            ) {
                                TextButton(
                                    onClick = { onPrintPdf(ret) },
                                    enabled = !isBusy,
                                ) {
                                    Icon(Icons.Default.Print, contentDescription = null, modifier = Modifier.size(16.dp))
                                    Spacer(Modifier.width(4.dp))
                                    Text(stringResource(R.string.suppliers_print_return_note))
                                }
                                TextButton(
                                    onClick = { onArchivePdf(ret) },
                                    enabled = !isBusy,
                                ) {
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
                            modifier = Modifier.fillMaxWidth().padding(vertical = 8.dp),
                        ) {
                            Text(stringResource(R.string.action_load_more))
                        }
                    }
                }
                item("returns_spacer") { Spacer(Modifier.height(72.dp)) }
            }
        }
    }
}

// ─── Dialogs ──────────────────────────────────────────────────────────────────

@Composable
private fun SupplierFormDialog(
    draft: SupplierFormDraft,
    onUpdate: ((SupplierFormDraft) -> SupplierFormDraft) -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    val inputsEnabled = !draft.isSubmitting
    AlertDialog(
        onDismissRequest = { if (!draft.isSubmitting) onDismiss() },
        title = {
            Text(
                stringResource(
                    if (draft.editingSupplierId == null) R.string.suppliers_add_supplier else R.string.suppliers_edit_supplier,
                ),
            )
        },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (draft.error != null) {
                    ApiErrorBanner(error = draft.error, screenContext = "Supplier Form")
                }
                OutlinedTextField(
                    value = draft.name,
                    onValueChange = { v -> onUpdate { it.copy(name = v) } },
                    label = { Text(stringResource(R.string.suppliers_name_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.phone,
                    onValueChange = { v -> onUpdate { it.copy(phone = v) } },
                    label = { Text(stringResource(R.string.suppliers_phone_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Phone),
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.brandOrCategory,
                    onValueChange = { v -> onUpdate { it.copy(brandOrCategory = v) } },
                    label = { Text(stringResource(R.string.suppliers_brand_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.address,
                    onValueChange = { v -> onUpdate { it.copy(address = v) } },
                    label = { Text(stringResource(R.string.suppliers_address_label)) },
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                    label = { Text(stringResource(R.string.suppliers_notes_label)) },
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !draft.isSubmitting) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !draft.isSubmitting) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

@Composable
private fun SupplierDetailDialog(
    supplier: SupplierDto,
    state: SuppliersUiState,
    onClose: () -> Unit,
    onEdit: () -> Unit,
    onRecordTransaction: () -> Unit,
    onSelectTypeFilter: (String?) -> Unit,
    onLoadMore: () -> Unit,
    onDismissError: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onClose,
        title = {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(supplier.name, modifier = Modifier.weight(1f))
                IconButton(onClick = onEdit) {
                    Icon(Icons.Default.Edit, contentDescription = stringResource(R.string.action_edit))
                }
            }
        },
        text = {
            Column(
                modifier = Modifier.fillMaxWidth().verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (state.supplierDetailError != null) {
                    ApiErrorBanner(
                        error = state.supplierDetailError,
                        onDismiss = onDismissError,
                        screenContext = "Supplier Ledger",
                    )
                }
                Card(
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer),
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(modifier = Modifier.padding(12.dp)) {
                        Text(
                            text = stringResource(R.string.suppliers_payable_balance),
                            style = MaterialTheme.typography.labelMedium,
                        )
                        Text(
                            text = Formatters.currency(state.selectedSupplierPayable ?: BigDecimal.ZERO),
                            style = MaterialTheme.typography.headlineSmall,
                            fontWeight = FontWeight.Bold,
                        )
                    }
                }
                Button(onClick = onRecordTransaction, modifier = Modifier.fillMaxWidth()) {
                    Icon(Icons.Default.Payments, contentDescription = null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(stringResource(R.string.suppliers_record_transaction))
                }
                Row(
                    modifier = Modifier.horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    FilterChip(
                        selected = state.ledgerTypeFilter == null,
                        onClick = { onSelectTypeFilter(null) },
                        label = { Text(stringResource(R.string.suppliers_filter_all)) },
                    )
                    SupplierLedgerEntryTypes.all.forEach { entryType ->
                        FilterChip(
                            selected = state.ledgerTypeFilter == entryType,
                            onClick = { onSelectTypeFilter(entryType) },
                            label = { Text(entryType) },
                        )
                    }
                }
                HorizontalDivider()
                if (state.isLoadingSupplierDetail && state.selectedSupplierTxns.isEmpty()) {
                    CircularProgressIndicator(modifier = Modifier.align(Alignment.CenterHorizontally))
                } else if (state.selectedSupplierTxns.isEmpty()) {
                    Text(
                        text = stringResource(R.string.suppliers_empty_ledger),
                        style = MaterialTheme.typography.bodySmall,
                    )
                } else {
                    state.selectedSupplierTxns.forEach { txn ->
                        SupplierLedgerRow(txn)
                        HorizontalDivider()
                    }
                    if (state.txnsHasMore) {
                        OutlinedButton(
                            onClick = onLoadMore,
                            enabled = !state.isLoadingSupplierDetail,
                            modifier = Modifier.fillMaxWidth(),
                        ) { Text(stringResource(R.string.action_load_more)) }
                    }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onClose) { Text(stringResource(R.string.action_close)) }
        },
    )
}

@Composable
private fun SupplierLedgerRow(txn: SupplierTransactionDto) {
    val isCredit = txn.credit > BigDecimal.ZERO
    Column(modifier = Modifier.fillMaxWidth().padding(vertical = 4.dp)) {
        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Text(txn.type, style = MaterialTheme.typography.labelLarge, fontWeight = FontWeight.SemiBold)
            Text(
                text = (if (isCredit) "+" else "-") + Formatters.currency(txn.amount),
                style = MaterialTheme.typography.bodyMedium,
                color = if (isCredit) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.primary,
                fontWeight = FontWeight.SemiBold,
            )
        }
        val meta = listOfNotNull(txn.txnDate, txn.paymentMode, txn.referenceNo)
            .filter { it.isNotBlank() }
            .joinToString(" • ")
        if (meta.isNotEmpty()) {
            Text(meta, style = MaterialTheme.typography.bodySmall)
        }
        if (!txn.approvalRequestId.isNullOrBlank()) {
            Text(
                text = stringResource(R.string.suppliers_approval_linked, txn.approvalRequestId.take(8)),
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.primary,
            )
        }
        if (!txn.notes.isNullOrBlank()) {
            Text(txn.notes, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

@Composable
private fun RecordSupplierTransactionDialog(
    draft: SupplierTransactionDraft,
    paymentAccounts: List<FinancialAccountDto>,
    approvedApprovals: List<ApprovalRequestDto>,
    branchId: String?,
    onUpdate: ((SupplierTransactionDraft) -> SupplierTransactionDraft) -> Unit,
    onRequestApproval: () -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    val isPayment = draft.type == SupplierTransactionTypes.PAYMENT
    val busy = draft.isSubmitting || draft.isRequestingApproval
    val inputsEnabled = !busy && !draft.hasUnresolvedAttempt
    val compatibleAccounts = remember(paymentAccounts, draft.paymentMode, branchId) {
        paymentAccounts.filter { SupplierPaymentModes.isAccountCompatible(it, draft.paymentMode, branchId) }
    }

    AlertDialog(
        onDismissRequest = { if (!busy) onDismiss() },
        title = { Text(stringResource(R.string.suppliers_record_transaction)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (draft.error != null) {
                    ApiErrorBanner(error = draft.error, screenContext = "Supplier Payment")
                }
                Text(draft.supplierName, fontWeight = FontWeight.SemiBold)
                Row(
                    modifier = Modifier.horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    SupplierTransactionTypes.all.forEach { t ->
                        FilterChip(
                            selected = draft.type == t,
                            enabled = inputsEnabled,
                            onClick = { onUpdate { it.copy(type = t) } },
                            label = { Text(t) },
                        )
                    }
                }
                OutlinedTextField(
                    value = draft.amountText,
                    onValueChange = { v -> onUpdate { it.copy(amountText = v) } },
                    label = { Text(stringResource(R.string.suppliers_amount_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    modifier = Modifier.fillMaxWidth(),
                )
                if (isPayment) {
                    Row(
                        modifier = Modifier.horizontalScroll(rememberScrollState()),
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        SupplierPaymentModes.paidModes.forEach { mode ->
                            FilterChip(
                                selected = draft.paymentMode == mode,
                                enabled = inputsEnabled,
                                onClick = { onUpdate { it.copy(paymentMode = mode, paymentAccountId = null) } },
                                label = { Text(mode) },
                            )
                        }
                    }
                    if (compatibleAccounts.isNotEmpty()) {
                        PaymentAccountDropdown(
                            accounts = compatibleAccounts,
                            selectedId = draft.paymentAccountId,
                            enabled = inputsEnabled,
                            onSelect = { id -> onUpdate { it.copy(paymentAccountId = id) } },
                        )
                    }
                    if (approvedApprovals.isNotEmpty()) {
                        ApprovalDropdown(
                            approvals = approvedApprovals,
                            selectedId = draft.approvalRequestId,
                            enabled = inputsEnabled,
                            onSelect = { id -> onUpdate { it.copy(approvalRequestId = id) } },
                        )
                    }
                    if (draft.needsOwnerApproval) {
                        OutlinedTextField(
                            value = draft.approvalReason,
                            onValueChange = { v -> onUpdate { it.copy(approvalReason = v) } },
                            label = { Text(stringResource(R.string.suppliers_approval_reason_label)) },
                            enabled = inputsEnabled,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        OutlinedButton(
                            onClick = onRequestApproval,
                            enabled = !busy && !draft.hasUnresolvedAttempt,
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            Text(stringResource(R.string.suppliers_request_approval))
                        }
                    }
                }
                OutlinedTextField(
                    value = draft.txnDate,
                    onValueChange = { v -> onUpdate { it.copy(txnDate = v) } },
                    label = { Text(stringResource(R.string.suppliers_date_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.referenceNo,
                    onValueChange = { v -> onUpdate { it.copy(referenceNo = v) } },
                    label = { Text(stringResource(R.string.suppliers_reference_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                    label = { Text(stringResource(R.string.suppliers_notes_label)) },
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (draft.hasUnresolvedAttempt) {
                    TextButton(onClick = onDiscardRetry, enabled = !busy) {
                        Text(stringResource(R.string.suppliers_discard_retry))
                    }
                }
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !busy) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !busy) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun NewPurchaseDialog(
    draft: PurchaseFormDraft,
    products: List<ProductCacheEntity>,
    suppliers: List<SupplierDto>,
    paymentAccounts: List<FinancialAccountDto>,
    approvedApprovals: List<ApprovalRequestDto>,
    branchId: String?,
    isSyncingProducts: Boolean,
    onSyncProducts: () -> Unit,
    onUpdate: ((PurchaseFormDraft) -> PurchaseFormDraft) -> Unit,
    onPickAttachment: () -> Unit,
    onCaptureAttachment: () -> Unit,
    onRequestApproval: () -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    var productExpanded by remember { mutableStateOf(false) }
    var supplierExpanded by remember { mutableStateOf(false) }
    val preview = draft.preview
    val amountPaidVal = draft.amountPaidText.trim().toBigDecimalOrNull() ?: BigDecimal.ZERO
    val hasUpfrontPayment = amountPaidVal > BigDecimal.ZERO
    val busy = draft.isSubmitting || draft.isRequestingApproval
    val inputsEnabled = !busy && !draft.hasUnresolvedAttempt
    val compatibleAccounts = remember(paymentAccounts, draft.paymentMode, branchId) {
        paymentAccounts.filter { SupplierPaymentModes.isAccountCompatible(it, draft.paymentMode, branchId) }
    }

    AlertDialog(
        onDismissRequest = { if (!busy) onDismiss() },
        title = { Text(stringResource(R.string.suppliers_new_purchase)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (draft.error != null) {
                    ApiErrorBanner(error = draft.error, screenContext = "New Purchase")
                }
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    ExposedDropdownMenuBox(
                        expanded = productExpanded && inputsEnabled,
                        onExpandedChange = { if (inputsEnabled) productExpanded = !productExpanded },
                        modifier = Modifier.weight(1f),
                    ) {
                        OutlinedTextField(
                            value = draft.productName.ifBlank { stringResource(R.string.suppliers_select_product) },
                            onValueChange = {},
                            readOnly = true,
                            enabled = inputsEnabled,
                            label = { Text(stringResource(R.string.suppliers_product_label)) },
                            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = productExpanded) },
                            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
                        )
                        ExposedDropdownMenu(
                            expanded = productExpanded && inputsEnabled,
                            onDismissRequest = { productExpanded = false },
                        ) {
                            products.forEach { product ->
                                DropdownMenuItem(
                                    text = { Text(product.name) },
                                    onClick = {
                                        onUpdate {
                                            it.copy(
                                                productId = product.id,
                                                productName = product.name,
                                                purchaseRateText = product.purchasePrice.stripTrailingZeros().toPlainString(),
                                            )
                                        }
                                        productExpanded = false
                                    },
                                )
                            }
                        }
                    }
                    IconButton(onClick = onSyncProducts, enabled = !isSyncingProducts && inputsEnabled) {
                        Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                    }
                }

                ExposedDropdownMenuBox(
                    expanded = supplierExpanded && inputsEnabled,
                    onExpandedChange = { if (inputsEnabled) supplierExpanded = !supplierExpanded },
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    val supplierLabel = suppliers.find { it.id == draft.supplierId }?.name
                        ?: stringResource(R.string.suppliers_walk_in_supplier)
                    OutlinedTextField(
                        value = supplierLabel,
                        onValueChange = {},
                        readOnly = true,
                        enabled = inputsEnabled,
                        label = { Text(stringResource(R.string.suppliers_supplier_label)) },
                        trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = supplierExpanded) },
                        modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
                    )
                    ExposedDropdownMenu(
                        expanded = supplierExpanded && inputsEnabled,
                        onDismissRequest = { supplierExpanded = false },
                    ) {
                        DropdownMenuItem(
                            text = { Text(stringResource(R.string.suppliers_walk_in_supplier)) },
                            onClick = {
                                onUpdate { it.copy(supplierId = null) }
                                supplierExpanded = false
                            },
                        )
                        suppliers.forEach { supplier ->
                            DropdownMenuItem(
                                text = { Text(supplier.name) },
                                onClick = {
                                    onUpdate {
                                        it.copy(
                                            supplierId = supplier.id,
                                            supplierName = supplier.name,
                                            supplierPhone = supplier.phone.orEmpty(),
                                            supplierAddress = supplier.address.orEmpty(),
                                        )
                                    }
                                    supplierExpanded = false
                                },
                            )
                        }
                    }
                }

                if (draft.supplierId == null) {
                    OutlinedTextField(
                        value = draft.supplierName,
                        onValueChange = { v -> onUpdate { it.copy(supplierName = v) } },
                        label = { Text(stringResource(R.string.suppliers_seller_name_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }

                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedTextField(
                        value = draft.qtyText,
                        onValueChange = { v -> onUpdate { it.copy(qtyText = v) } },
                        label = { Text(stringResource(R.string.suppliers_qty_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = draft.purchaseRateText,
                        onValueChange = { v -> onUpdate { it.copy(purchaseRateText = v) } },
                        label = { Text(stringResource(R.string.suppliers_rate_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.weight(1f),
                    )
                }

                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    PurchaseDocumentClassifications.all.forEach { cls ->
                        FilterChip(
                            selected = draft.documentClassification == cls,
                            enabled = inputsEnabled,
                            onClick = { onUpdate { it.copy(documentClassification = cls) } },
                            label = { Text(cls) },
                        )
                    }
                }

                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedTextField(
                        value = draft.supplierInvoiceNo,
                        onValueChange = { v -> onUpdate { it.copy(supplierInvoiceNo = v) } },
                        label = { Text(stringResource(R.string.suppliers_invoice_no_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = draft.purchaseDate,
                        onValueChange = { v -> onUpdate { it.copy(purchaseDate = v) } },
                        label = { Text(stringResource(R.string.suppliers_date_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        modifier = Modifier.weight(1f),
                    )
                }

                Text(stringResource(R.string.suppliers_landed_cost_heading), style = MaterialTheme.typography.labelLarge)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedTextField(
                        value = draft.freightText,
                        onValueChange = { v -> onUpdate { it.copy(freightText = v) } },
                        label = { Text(stringResource(R.string.suppliers_freight_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = draft.purchaseDiscountText,
                        onValueChange = { v -> onUpdate { it.copy(purchaseDiscountText = v) } },
                        label = { Text(stringResource(R.string.suppliers_discount_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.weight(1f),
                    )
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedTextField(
                        value = draft.nonCreditableTaxText,
                        onValueChange = { v -> onUpdate { it.copy(nonCreditableTaxText = v) } },
                        label = { Text(stringResource(R.string.suppliers_tax_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = draft.otherAdjustmentsText,
                        onValueChange = { v -> onUpdate { it.copy(otherAdjustmentsText = v) } },
                        label = { Text(stringResource(R.string.suppliers_adjustments_label)) },
                        singleLine = true,
                        enabled = inputsEnabled,
                        modifier = Modifier.weight(1f),
                    )
                }

                OutlinedTextField(
                    value = draft.amountPaidText,
                    onValueChange = { v -> onUpdate { it.copy(amountPaidText = v) } },
                    label = { Text(stringResource(R.string.suppliers_amount_paid_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    modifier = Modifier.fillMaxWidth(),
                )

                if (hasUpfrontPayment) {
                    Row(
                        modifier = Modifier.horizontalScroll(rememberScrollState()),
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        SupplierPaymentModes.paidModes.forEach { mode ->
                            FilterChip(
                                selected = draft.paymentMode == mode,
                                enabled = inputsEnabled,
                                onClick = { onUpdate { it.copy(paymentMode = mode, paymentAccountId = null) } },
                                label = { Text(mode) },
                            )
                        }
                    }
                    if (compatibleAccounts.isNotEmpty()) {
                        PaymentAccountDropdown(
                            accounts = compatibleAccounts,
                            selectedId = draft.paymentAccountId,
                            enabled = inputsEnabled,
                            onSelect = { id -> onUpdate { it.copy(paymentAccountId = id) } },
                        )
                    }
                    if (approvedApprovals.isNotEmpty()) {
                        ApprovalDropdown(
                            approvals = approvedApprovals,
                            selectedId = draft.approvalRequestId,
                            enabled = inputsEnabled,
                            onSelect = { id -> onUpdate { it.copy(approvalRequestId = id) } },
                        )
                    }
                    if (draft.needsOwnerApproval) {
                        OutlinedTextField(
                            value = draft.approvalReason,
                            onValueChange = { v -> onUpdate { it.copy(approvalReason = v) } },
                            label = { Text(stringResource(R.string.suppliers_approval_reason_label)) },
                            enabled = inputsEnabled,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        OutlinedButton(
                            onClick = onRequestApproval,
                            enabled = !busy && !draft.hasUnresolvedAttempt,
                            modifier = Modifier.fillMaxWidth(),
                        ) { Text(stringResource(R.string.suppliers_request_approval)) }
                    }
                }

                if (preview != null) {
                    Card(
                        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(modifier = Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                            Text(
                                text = stringResource(R.string.suppliers_total_label, Formatters.currency(preview.totalLandedCost)),
                                fontWeight = FontWeight.SemiBold,
                            )
                            Text(
                                text = stringResource(R.string.suppliers_unit_cost_label, Formatters.currency(preview.recognizedUnitCost)),
                                style = MaterialTheme.typography.bodySmall,
                            )
                            Text(
                                text = stringResource(R.string.suppliers_due_label, Formatters.currency(preview.outstandingAmount)),
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                    }
                }

                OutlinedTextField(
                    value = draft.imeisText,
                    onValueChange = { v -> onUpdate { it.copy(imeisText = v) } },
                    label = { Text(stringResource(R.string.suppliers_imeis_label)) },
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )

                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(onClick = onPickAttachment, enabled = inputsEnabled, modifier = Modifier.weight(1f)) {
                        Icon(Icons.Default.AttachFile, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.suppliers_attach_invoice))
                    }
                    OutlinedButton(onClick = onCaptureAttachment, enabled = inputsEnabled, modifier = Modifier.weight(1f)) {
                        Icon(Icons.Default.CameraAlt, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.suppliers_capture_invoice))
                    }
                }
                draft.attachment?.let { att ->
                    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.SpaceBetween, modifier = Modifier.fillMaxWidth()) {
                        Text(att.fileName, style = MaterialTheme.typography.bodySmall, modifier = Modifier.weight(1f))
                        IconButton(onClick = { onUpdate { it.copy(attachment = null) } }, enabled = inputsEnabled) {
                            Icon(Icons.Default.Close, contentDescription = stringResource(R.string.action_close))
                        }
                    }
                }
                if (draft.hasUnresolvedAttempt) {
                    TextButton(onClick = onDiscardRetry, enabled = !busy) {
                        Text(stringResource(R.string.suppliers_discard_retry))
                    }
                }
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !busy) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !busy) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

@Composable
private fun PurchaseDetailDialog(
    purchase: PurchaseItemDto,
    productName: String,
    attachments: List<DocumentAttachmentDto>,
    isLoadingAttachments: Boolean,
    isUploading: Boolean,
    hasFailedUpload: Boolean,
    error: ApiError?,
    onPickAttachment: () -> Unit,
    onCaptureAttachment: () -> Unit,
    onRetryUpload: () -> Unit,
    onOpenReclassify: () -> Unit,
    onDismissError: () -> Unit,
    onClose: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onClose,
        title = { Text(productName) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(
                        error = error,
                        actionLabel = if (hasFailedUpload) stringResource(R.string.action_retry) else null,
                        onAction = if (hasFailedUpload) onRetryUpload else null,
                        onDismiss = onDismissError,
                        screenContext = "Purchase Detail",
                    )
                }
                Text("${purchase.purchaseDate} • ${purchase.documentClassification}", fontWeight = FontWeight.SemiBold)
                if (!purchase.supplierInvoiceNo.isNullOrBlank()) {
                    Text(stringResource(R.string.suppliers_invoice_display, purchase.supplierInvoiceNo))
                }
                Text("Qty: ${purchase.qty} × ${Formatters.currency(purchase.purchaseRate)}")
                Text(stringResource(R.string.suppliers_total_label, Formatters.currency(purchase.totalAmount)))
                Text(stringResource(R.string.suppliers_unit_cost_label, Formatters.currency(purchase.recognizedUnitCost)))
                Text("Paid: ${Formatters.currency(purchase.amountPaid)} (${purchase.paymentMode})")
                Text(stringResource(R.string.suppliers_due_label, Formatters.currency(purchase.outstandingAmount)))
                if (!purchase.supplierPaymentApprovalRequestId.isNullOrBlank()) {
                    Text(
                        text = stringResource(R.string.suppliers_approval_linked, purchase.supplierPaymentApprovalRequestId.take(8)),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.primary,
                    )
                }
                if (purchase.documentClassification == PurchaseDocumentClassifications.UNBILLED) {
                    Button(onClick = onOpenReclassify, modifier = Modifier.fillMaxWidth()) {
                        Text(stringResource(R.string.suppliers_reclassify_to_invoiced))
                    }
                }
                HorizontalDivider()
                Text(stringResource(R.string.suppliers_attachments_heading), style = MaterialTheme.typography.labelLarge)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton(onClick = onPickAttachment, enabled = !isUploading, modifier = Modifier.weight(1f)) {
                        Icon(Icons.Default.AttachFile, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.suppliers_attach_invoice))
                    }
                    OutlinedButton(onClick = onCaptureAttachment, enabled = !isUploading, modifier = Modifier.weight(1f)) {
                        Icon(Icons.Default.CameraAlt, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.suppliers_capture_invoice))
                    }
                }
                if (isLoadingAttachments || isUploading) {
                    CircularProgressIndicator(modifier = Modifier.size(20.dp))
                }
                attachments.forEach { att ->
                    Text(
                        text = "• ${att.originalFileName ?: att.id.orEmpty()}",
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onClose) { Text(stringResource(R.string.action_close)) }
        },
    )
}

@Composable
private fun ReclassifyPurchaseDialog(
    draft: ReclassifyPurchaseDraft,
    onUpdate: ((ReclassifyPurchaseDraft) -> ReclassifyPurchaseDraft) -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    val inputsEnabled = !draft.isSubmitting && !draft.hasUnresolvedAttempt
    AlertDialog(
        onDismissRequest = { if (!draft.isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.suppliers_reclassify_to_invoiced)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (draft.error != null) {
                    ApiErrorBanner(error = draft.error, screenContext = "Reclassify Purchase")
                }
                OutlinedTextField(
                    value = draft.supplierInvoiceNo,
                    onValueChange = { v -> onUpdate { it.copy(supplierInvoiceNo = v) } },
                    label = { Text(stringResource(R.string.suppliers_invoice_no_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.reason,
                    onValueChange = { v -> onUpdate { it.copy(reason = v) } },
                    label = { Text(stringResource(R.string.suppliers_reason_label)) },
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (draft.hasUnresolvedAttempt) {
                    TextButton(onClick = onDiscardRetry, enabled = !draft.isSubmitting) {
                        Text(stringResource(R.string.suppliers_discard_retry))
                    }
                }
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !draft.isSubmitting) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !draft.isSubmitting) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun CreateSupplierReturnDialog(
    draft: SupplierReturnDraft,
    suppliers: List<SupplierDto>,
    products: List<ProductCacheEntity>,
    onUpdate: ((SupplierReturnDraft) -> SupplierReturnDraft) -> Unit,
    onAddLine: () -> Unit,
    onRemoveLine: (String) -> Unit,
    onUpdateLine: (String, (ReturnLineDraft) -> ReturnLineDraft) -> Unit,
    onDiscardRetry: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: () -> Unit,
) {
    var supplierExpanded by remember { mutableStateOf(false) }
    val inputsEnabled = !draft.isSubmitting && !draft.hasUnresolvedAttempt
    val selectedSupplierName = suppliers.find { it.id == draft.supplierId }?.name
        ?: stringResource(R.string.suppliers_select_supplier)

    AlertDialog(
        onDismissRequest = { if (!draft.isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.suppliers_new_return)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (draft.error != null) {
                    ApiErrorBanner(error = draft.error, screenContext = "New Supplier Return")
                }
                ExposedDropdownMenuBox(
                    expanded = supplierExpanded && inputsEnabled,
                    onExpandedChange = { if (inputsEnabled) supplierExpanded = !supplierExpanded },
                ) {
                    OutlinedTextField(
                        value = selectedSupplierName,
                        onValueChange = {},
                        readOnly = true,
                        enabled = inputsEnabled,
                        label = { Text(stringResource(R.string.suppliers_supplier_label)) },
                        trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = supplierExpanded) },
                        modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
                    )
                    ExposedDropdownMenu(
                        expanded = supplierExpanded && inputsEnabled,
                        onDismissRequest = { supplierExpanded = false },
                    ) {
                        suppliers.forEach { supplier ->
                            DropdownMenuItem(
                                text = { Text(supplier.name) },
                                onClick = {
                                    onUpdate { it.copy(supplierId = supplier.id) }
                                    supplierExpanded = false
                                },
                            )
                        }
                    }
                }
                OutlinedTextField(
                    value = draft.returnDate,
                    onValueChange = { v -> onUpdate { it.copy(returnDate = v) } },
                    label = { Text(stringResource(R.string.suppliers_date_label)) },
                    singleLine = true,
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )
                Row(
                    modifier = Modifier.horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    SupplierReturnSettlementTypes.all.forEach { type ->
                        FilterChip(
                            selected = draft.settlementType == type,
                            enabled = inputsEnabled,
                            onClick = { onUpdate { it.copy(settlementType = type) } },
                            label = { Text(type) },
                        )
                    }
                }
                OutlinedTextField(
                    value = draft.reason,
                    onValueChange = { v -> onUpdate { it.copy(reason = v) } },
                    label = { Text(stringResource(R.string.suppliers_reason_label)) },
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = draft.notes,
                    onValueChange = { v -> onUpdate { it.copy(notes = v) } },
                    label = { Text(stringResource(R.string.suppliers_notes_label)) },
                    enabled = inputsEnabled,
                    modifier = Modifier.fillMaxWidth(),
                )
                HorizontalDivider()
                draft.lines.forEachIndexed { idx, line ->
                    ReturnLineEditor(
                        index = idx,
                        line = line,
                        products = products,
                        enabled = inputsEnabled,
                        canRemove = draft.lines.size > 1,
                        onRemove = { onRemoveLine(line.localId) },
                        onUpdate = { transform -> onUpdateLine(line.localId, transform) },
                    )
                }
                OutlinedButton(onClick = onAddLine, enabled = inputsEnabled, modifier = Modifier.fillMaxWidth()) {
                    Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.suppliers_add_return_line))
                }
                Text(
                    text = stringResource(R.string.suppliers_total_label, Formatters.currency(draft.estimatedTotal)),
                    fontWeight = FontWeight.Bold,
                )
                if (draft.hasUnresolvedAttempt) {
                    TextButton(onClick = onDiscardRetry, enabled = !draft.isSubmitting) {
                        Text(stringResource(R.string.suppliers_discard_retry))
                    }
                }
            }
        },
        confirmButton = {
            Button(onClick = onSubmit, enabled = !draft.isSubmitting) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !draft.isSubmitting) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ReturnLineEditor(
    index: Int,
    line: ReturnLineDraft,
    products: List<ProductCacheEntity>,
    enabled: Boolean,
    canRemove: Boolean,
    onRemove: () -> Unit,
    onUpdate: ((ReturnLineDraft) -> ReturnLineDraft) -> Unit,
) {
    var productExpanded by remember { mutableStateOf(false) }
    Card(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(8.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text("#${index + 1}", fontWeight = FontWeight.SemiBold)
                if (canRemove) {
                    IconButton(onClick = onRemove, enabled = enabled) {
                        Icon(Icons.Default.Delete, contentDescription = stringResource(R.string.action_delete))
                    }
                }
            }
            if (products.isNotEmpty()) {
                ExposedDropdownMenuBox(
                    expanded = productExpanded && enabled,
                    onExpandedChange = { if (enabled) productExpanded = !productExpanded },
                ) {
                    OutlinedTextField(
                        value = products.find { it.id == line.productId }?.name
                            ?: stringResource(R.string.suppliers_select_product_optional),
                        onValueChange = {},
                        readOnly = true,
                        enabled = enabled,
                        trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = productExpanded) },
                        modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
                    )
                    ExposedDropdownMenu(
                        expanded = productExpanded && enabled,
                        onDismissRequest = { productExpanded = false },
                    ) {
                        DropdownMenuItem(
                            text = { Text(stringResource(R.string.suppliers_manual_item)) },
                            onClick = {
                                onUpdate { it.copy(productId = null) }
                                productExpanded = false
                            },
                        )
                        products.forEach { product ->
                            DropdownMenuItem(
                                text = { Text(product.name) },
                                onClick = {
                                    onUpdate {
                                        it.copy(
                                            productId = product.id,
                                            itemName = product.name,
                                            purchasePriceText = product.purchasePrice.stripTrailingZeros().toPlainString(),
                                            returnRateText = product.purchasePrice.stripTrailingZeros().toPlainString(),
                                        )
                                    }
                                    productExpanded = false
                                },
                            )
                        }
                    }
                }
            }
            OutlinedTextField(
                value = line.itemName,
                onValueChange = { v -> onUpdate { it.copy(itemName = v) } },
                label = { Text(stringResource(R.string.suppliers_item_name_label)) },
                singleLine = true,
                enabled = enabled,
                modifier = Modifier.fillMaxWidth(),
            )
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                OutlinedTextField(
                    value = line.qtyText,
                    onValueChange = { v -> onUpdate { it.copy(qtyText = v) } },
                    label = { Text(stringResource(R.string.suppliers_qty_label)) },
                    singleLine = true,
                    enabled = enabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                    modifier = Modifier.weight(1f),
                )
                OutlinedTextField(
                    value = line.returnRateText,
                    onValueChange = { v -> onUpdate { it.copy(returnRateText = v) } },
                    label = { Text(stringResource(R.string.suppliers_return_rate_label)) },
                    singleLine = true,
                    enabled = enabled,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    modifier = Modifier.weight(1f),
                )
            }
            OutlinedTextField(
                value = line.imeisText,
                onValueChange = { v -> onUpdate { it.copy(imeisText = v) } },
                label = { Text(stringResource(R.string.suppliers_imeis_label)) },
                singleLine = true,
                enabled = enabled,
                modifier = Modifier.fillMaxWidth(),
            )
        }
    }
}

// ─── Shared Dropdowns & Helpers ───────────────────────────────────────────────

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun PaymentAccountDropdown(
    accounts: List<FinancialAccountDto>,
    selectedId: String?,
    enabled: Boolean = true,
    onSelect: (String?) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val selectedName = accounts.find { it.id == selectedId }?.name
        ?: stringResource(R.string.suppliers_payment_account_auto)
    ExposedDropdownMenuBox(
        expanded = expanded && enabled,
        onExpandedChange = { if (enabled) expanded = !expanded },
    ) {
        OutlinedTextField(
            value = selectedName,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(stringResource(R.string.suppliers_payment_account_label)) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded) },
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(
            expanded = expanded && enabled,
            onDismissRequest = { expanded = false },
        ) {
            DropdownMenuItem(
                text = { Text(stringResource(R.string.suppliers_payment_account_auto)) },
                onClick = {
                    onSelect(null)
                    expanded = false
                },
            )
            accounts.forEach { account ->
                DropdownMenuItem(
                    text = { Text(account.name ?: account.code.orEmpty()) },
                    onClick = {
                        onSelect(account.id)
                        expanded = false
                    },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ApprovalDropdown(
    approvals: List<ApprovalRequestDto>,
    selectedId: String?,
    enabled: Boolean = true,
    onSelect: (String?) -> Unit,
) {
    var expanded by remember { mutableStateOf(false) }
    val selectedLabel = approvals.find { it.id == selectedId }?.let { req ->
        "${Formatters.currency(req.requestedValue)} (${req.id?.take(8).orEmpty()})"
    } ?: stringResource(R.string.suppliers_approval_none)
    ExposedDropdownMenuBox(
        expanded = expanded && enabled,
        onExpandedChange = { if (enabled) expanded = !expanded },
    ) {
        OutlinedTextField(
            value = selectedLabel,
            onValueChange = {},
            readOnly = true,
            enabled = enabled,
            label = { Text(stringResource(R.string.suppliers_approval_select_label)) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = expanded) },
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(
            expanded = expanded && enabled,
            onDismissRequest = { expanded = false },
        ) {
            DropdownMenuItem(
                text = { Text(stringResource(R.string.suppliers_approval_none)) },
                onClick = {
                    onSelect(null)
                    expanded = false
                },
            )
            approvals.forEach { req ->
                DropdownMenuItem(
                    text = { Text("${Formatters.currency(req.requestedValue)} • ${req.requestReason.orEmpty()}") },
                    onClick = {
                        onSelect(req.id)
                        expanded = false
                    },
                )
            }
        }
    }
}

@Composable
private fun EmptyStateCard(text: String) {
    Card(modifier = Modifier.fillMaxWidth().padding(vertical = 16.dp)) {
        Row(
            modifier = Modifier.fillMaxWidth().padding(20.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Icon(Icons.Default.LocalShipping, contentDescription = null)
            Text(text, style = MaterialTheme.typography.bodyMedium)
        }
    }
}

private fun readAttachmentUri(context: Context, uri: Uri): Result<Triple<String, String, ByteArray>> = runCatching {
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
    val mimeType = resolver.getType(uri)?.trim()?.lowercase()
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
