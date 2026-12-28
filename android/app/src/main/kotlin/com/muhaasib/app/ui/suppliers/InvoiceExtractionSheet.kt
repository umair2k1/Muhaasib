package com.muhaasib.app.ui.suppliers

import android.Manifest
import android.content.Context
import android.content.pm.PackageManager
import android.net.Uri
import android.provider.OpenableColumns
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.clickable
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.platform.LocalContext
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.ExpenseAttachmentValidator
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.ByteArrayOutputStream
import java.io.File
import java.util.UUID
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.CameraAlt
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.DocumentScanner
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.UploadFile
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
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
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import kotlinx.coroutines.CancellationException
import java.util.Locale
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.data.repository.ExtractionDraftStatuses
import com.muhaasib.app.data.repository.PurchaseDocumentClassifications
import com.muhaasib.app.data.repository.SupplierPaymentModes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.MuhaasibLoadingIndicator
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal

@Composable
fun InvoiceExtractionHost(
    state: InvoiceExtractionUiState,
    viewModel: InvoiceExtractionViewModel,
) {
    if (!state.isSheetOpen) return
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var pendingCapturePath by rememberSaveable { mutableStateOf<String?>(null) }
    val fileReadOrTooLargeMsg = stringResource(R.string.ocr_file_read_or_too_large)
    val cameraPermissionDeniedMsg = stringResource(R.string.expenses_camera_permission_denied)

    val handleUri: (Uri, String?) -> Unit = { uri, fallbackMime ->
        scope.launch {
            val loaded = withContext(Dispatchers.IO) {
                readBoundedInvoiceDocument(context, uri, fallbackMime)
            }
            if (loaded != null) {
                viewModel.extractDocument(loaded.first, loaded.second, loaded.third)
            } else {
                viewModel.reportError(ApiError("attachment_too_large", fileReadOrTooLargeMsg))
            }
        }
    }

    val filePicker = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.OpenDocument(),
    ) { uri ->
        if (uri != null) handleUri(uri, context.contentResolver.getType(uri))
    }

    val cameraLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.TakePicture(),
    ) { saved ->
        val file = pendingCapturePath?.let(::File)
        pendingCapturePath = null
        if (saved && file != null && file.exists()) {
            scope.launch {
                val bytes = withContext(Dispatchers.IO) {
                    try {
                        val size = file.length()
                        if (size <= 0L || size > ExpenseAttachmentValidator.MAX_SIZE_BYTES) {
                            null
                        } else {
                            file.readBytes()
                        }
                    } catch (ce: CancellationException) {
                        throw ce
                    } catch (_: Throwable) {
                        null
                    } finally {
                        file.delete()
                    }
                }
                if (bytes != null) {
                    viewModel.extractDocument(file.name, "image/jpeg", bytes)
                } else {
                    viewModel.reportError(ApiError("attachment_too_large", fileReadOrTooLargeMsg))
                }
            }
        } else {
            file?.delete()
        }
    }

    val launchCamera: () -> Unit = {
        var createdFile: File? = null
        runCatching {
            val dir = File(context.cacheDir, "receipt_captures").apply { mkdirs() }
            val file = File(dir, "invoice_${UUID.randomUUID()}.jpg")
            createdFile = file
            pendingCapturePath = file.absolutePath
            val uri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", file)
            cameraLauncher.launch(uri)
        }.onFailure { err ->
            createdFile?.delete()
            pendingCapturePath = null
            viewModel.reportError(ApiError("camera_unavailable", err.message ?: fileReadOrTooLargeMsg))
        }
    }

    val cameraPermLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.RequestPermission(),
    ) { granted ->
        if (granted) {
            launchCamera()
        } else {
            viewModel.reportError(ApiError("camera_permission_denied", cameraPermissionDeniedMsg))
        }
    }

    InvoiceExtractionSheet(
        state = state,
        onPickFile = {
            filePicker.launch(arrayOf("image/jpeg", "image/png", "image/webp", "application/pdf"))
        },
        onCapturePhoto = {
            if (ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
                launchCamera()
            } else {
                cameraPermLauncher.launch(Manifest.permission.CAMERA)
            }
        },
        onOpenDraft = viewModel::openExistingDraft,
        onBackToList = viewModel::backToDraftList,
        onToggleRawOcr = viewModel::toggleRawOcrText,
        onUpdateHeader = viewModel::updateHeader,
        onAddLine = viewModel::addLine,
        onRemoveLine = viewModel::removeLine,
        onUpdateLine = viewModel::updateLine,
        onAssignProduct = viewModel::assignProductToLine,
        onToggleNewProduct = viewModel::toggleNewProductForLine,
        onSaveReview = viewModel::saveReview,
        onConfirmAndPost = viewModel::confirmAndPost,
        onOpenRejectDialog = viewModel::openRejectDialog,
        onDismissRejectDialog = viewModel::dismissRejectDialog,
        onUpdateRejectReason = viewModel::updateRejectReason,
        onConfirmReject = viewModel::confirmReject,
        onDismissError = viewModel::dismissError,
        onDismiss = viewModel::closeSheet,
    )
}

private fun readBoundedInvoiceDocument(
    context: Context,
    uri: Uri,
    fallbackMime: String?,
): Triple<String, String, ByteArray>? {
    val resolver = context.contentResolver
    val fileName = resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
        if (c.moveToFirst()) c.getString(0) else null
    } ?: "invoice_scan"
    val mime = fallbackMime?.substringBefore(';')?.trim()?.lowercase(Locale.ROOT)
        ?: when (fileName.substringAfterLast('.', "").lowercase(Locale.ROOT)) {
            "pdf" -> "application/pdf"
            "png" -> "image/png"
            "webp" -> "image/webp"
            else -> "image/jpeg"
        }
    val maxBytes = ExpenseAttachmentValidator.MAX_SIZE_BYTES
    val bytes = resolver.openInputStream(uri)?.use { input ->
        val out = ByteArrayOutputStream()
        val buf = ByteArray(8192)
        var total = 0
        while (true) {
            val read = input.read(buf)
            if (read <= 0) break
            total += read
            if (total > maxBytes) return null
            out.write(buf, 0, read)
        }
        out.toByteArray()
    } ?: return null
    if (bytes.isEmpty()) return null
    return Triple(fileName, mime, bytes)
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun InvoiceExtractionSheet(
    state: InvoiceExtractionUiState,
    onPickFile: () -> Unit,
    onCapturePhoto: () -> Unit,
    onOpenDraft: (String) -> Unit,
    onBackToList: () -> Unit,
    onToggleRawOcr: () -> Unit,
    onUpdateHeader: ((InvoiceExtractionUiState) -> InvoiceExtractionUiState) -> Unit,
    onAddLine: () -> Unit,
    onRemoveLine: (String) -> Unit,
    onUpdateLine: (String, (ExtractedReviewLineDraft) -> ExtractedReviewLineDraft) -> Unit,
    onAssignProduct: (String, ProductCacheEntity) -> Unit,
    onToggleNewProduct: (String, Boolean) -> Unit,
    onSaveReview: () -> Unit,
    onConfirmAndPost: () -> Unit,
    onOpenRejectDialog: () -> Unit,
    onDismissRejectDialog: () -> Unit,
    onUpdateRejectReason: (String) -> Unit,
    onConfirmReject: () -> Unit,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
) {
    val busy = state.isExtracting || state.isSubmitting
    val sheetState = rememberGuardedModalSheetState(isBusy = busy)
    var pickerLineId by remember { mutableStateOf<String?>(null) }

    ModalBottomSheet(
        onDismissRequest = { if (!busy) onDismiss() },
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
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    modifier = Modifier.weight(1f),
                ) {
                    Icon(Icons.Default.DocumentScanner, contentDescription = null, tint = MaterialTheme.colorScheme.primary)
                    Text(
                        text = stringResource(R.string.ocr_sheet_title),
                        style = MaterialTheme.typography.titleLarge,
                        fontWeight = FontWeight.Bold,
                    )
                }
                StatusPill(
                    text = stringResource(R.string.ocr_on_device_badge),
                    tone = StatusTone.INFO,
                )
            }

            if (state.error != null) {
                ApiErrorBanner(
                    error = state.error,
                    onDismiss = onDismissError,
                    screenContext = "Invoice OCR",
                )
            }

            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                when (state.step) {
                    InvoiceExtractionStep.CAPTURE_OR_DRAFTS -> CaptureOrDraftsContent(
                        state = state,
                        busy = busy,
                        onPickFile = onPickFile,
                        onCapturePhoto = onCapturePhoto,
                        onOpenDraft = onOpenDraft,
                    )
                    InvoiceExtractionStep.REVIEW_AND_EDIT -> ReviewAndEditContent(
                        state = state,
                        busy = busy,
                        onToggleRawOcr = onToggleRawOcr,
                        onUpdateHeader = onUpdateHeader,
                        onAddLine = onAddLine,
                        onRemoveLine = onRemoveLine,
                        onUpdateLine = onUpdateLine,
                        onToggleNewProduct = onToggleNewProduct,
                        onOpenPicker = { pickerLineId = it },
                    )
                    InvoiceExtractionStep.CONFIRM_AND_POST -> ConfirmAndPostContent(
                        state = state,
                        busy = busy,
                        onUpdateHeader = onUpdateHeader,
                        onEditReviewAgain = { onUpdateHeader { it.copy(step = InvoiceExtractionStep.REVIEW_AND_EDIT, humanConfirmedChecked = false) } },
                    )
                }
            }

            HorizontalDivider()
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                when (state.step) {
                    InvoiceExtractionStep.CAPTURE_OR_DRAFTS -> {
                        TextButton(onClick = onDismiss, enabled = !busy) {
                            Text(stringResource(R.string.action_close))
                        }
                    }
                    InvoiceExtractionStep.REVIEW_AND_EDIT -> {
                        TextButton(onClick = onOpenRejectDialog, enabled = !busy) {
                            Text(stringResource(R.string.ocr_discard_draft))
                        }
                        TextButton(onClick = onBackToList, enabled = !busy) {
                            Text(stringResource(R.string.ocr_back_to_drafts))
                        }
                        Button(
                            onClick = onSaveReview,
                            enabled = !busy && state.isOnline,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) {
                            Text(stringResource(R.string.ocr_save_review))
                        }
                    }
                    InvoiceExtractionStep.CONFIRM_AND_POST -> {
                        TextButton(onClick = onOpenRejectDialog, enabled = !busy) {
                            Text(stringResource(R.string.ocr_discard_draft))
                        }
                        TextButton(onClick = onBackToList, enabled = !busy) {
                            Text(stringResource(R.string.ocr_back_to_drafts))
                        }
                        Button(
                            onClick = onConfirmAndPost,
                            enabled = !busy && state.isOnline && state.humanConfirmedChecked,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) {
                            Text(stringResource(R.string.ocr_confirm_and_post))
                        }
                    }
                }
            }
        }
    }

    pickerLineId?.let { lineId ->
        LocalProductPickerDialog(
            products = state.cachedProducts,
            onSelect = { product ->
                onAssignProduct(lineId, product)
                pickerLineId = null
            },
            onDismiss = { pickerLineId = null },
        )
    }

    if (state.showRejectDialog) {
        AlertDialog(
            onDismissRequest = onDismissRejectDialog,
            properties = androidx.compose.ui.window.DialogProperties(usePlatformDefaultWidth = false),
            modifier = Modifier
                .fillMaxWidth(0.92f)
                .imePadding(),
            title = { Text(stringResource(R.string.ocr_discard_draft)) },
            text = {
                OutlinedTextField(
                    value = state.rejectReasonText,
                    onValueChange = onUpdateRejectReason,
                    label = { Text(stringResource(R.string.ocr_reject_reason_label)) },
                    modifier = Modifier.fillMaxWidth(),
                )
            },
            confirmButton = {
                Button(
                    onClick = onConfirmReject,
                    enabled = !state.isSubmitting && state.rejectReasonText.isNotBlank(),
                ) {
                    Text(stringResource(R.string.ocr_discard_confirm))
                }
            },
            dismissButton = {
                TextButton(onClick = onDismissRejectDialog) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }
}

@Composable
private fun CaptureOrDraftsContent(
    state: InvoiceExtractionUiState,
    busy: Boolean,
    onPickFile: () -> Unit,
    onCapturePhoto: () -> Unit,
    onOpenDraft: (String) -> Unit,
) {
    Surface(
        shape = MaterialTheme.shapes.medium,
        color = MaterialTheme.colorScheme.secondaryContainer,
        contentColor = MaterialTheme.colorScheme.onSecondaryContainer,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Text(
            text = stringResource(R.string.ocr_privacy_hint),
            style = MaterialTheme.typography.bodySmall,
            modifier = Modifier.padding(12.dp),
        )
    }

    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
        Button(
            onClick = onCapturePhoto,
            enabled = !busy,
            shape = MuhaasibShapeTokens.Pill,
            modifier = Modifier.weight(1f).heightIn(min = 48.dp),
        ) {
            Icon(Icons.Default.CameraAlt, contentDescription = null, modifier = Modifier.size(18.dp))
            Spacer(Modifier.width(6.dp))
            Text(stringResource(R.string.ocr_capture_photo))
        }
        OutlinedButton(
            onClick = onPickFile,
            enabled = !busy,
            shape = MuhaasibShapeTokens.Pill,
            modifier = Modifier.weight(1f).heightIn(min = 48.dp),
        ) {
            Icon(Icons.Default.UploadFile, contentDescription = null, modifier = Modifier.size(18.dp))
            Spacer(Modifier.width(6.dp))
            Text(stringResource(R.string.ocr_import_file))
        }
    }

    if (state.isExtracting) {
        Row(
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp),
            modifier = Modifier.padding(vertical = 8.dp),
        ) {
            MuhaasibLoadingIndicator(size = 24.dp)
            Text(stringResource(R.string.ocr_extracting_progress), style = MaterialTheme.typography.bodyMedium)
        }
    }

    val preview = state.localPreviewOnly
    if (preview != null) {
        Surface(
            shape = MaterialTheme.shapes.medium,
            color = MaterialTheme.colorScheme.secondaryContainer,
            contentColor = MaterialTheme.colorScheme.onSecondaryContainer,
            modifier = Modifier.fillMaxWidth(),
        ) {
            Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                Text(
                    text = stringResource(R.string.ocr_offline_preview_heading),
                    style = MaterialTheme.typography.labelLarge,
                    fontWeight = FontWeight.SemiBold,
                )
                if (state.templateId != null || state.usedAiFallback || state.mathVerified || state.mathDiscrepancy != null) {
                    Row(
                        modifier = Modifier.horizontalScroll(rememberScrollState()),
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        state.templateId?.let { tid ->
                            StatusPill(text = tid.uppercase(Locale.ROOT).replace('_', ' '), tone = StatusTone.INFO)
                        }
                        if (state.usedAiFallback) {
                            StatusPill(text = stringResource(R.string.ocr_ai_fallback_badge), tone = StatusTone.PRIMARY)
                        }
                        if (state.mathVerified) {
                            StatusPill(text = stringResource(R.string.ocr_math_verified_badge), tone = StatusTone.SUCCESS)
                        } else if (state.mathDiscrepancy != null) {
                            StatusPill(
                                text = stringResource(R.string.ocr_math_mismatch_badge, Formatters.currency(state.mathDiscrepancy)),
                                tone = StatusTone.WARNING,
                            )
                        }
                    }
                }
                val headerInvoice = state.supplierInvoiceNo.ifBlank {
                    stringResource(R.string.suppliers_invoice_unbilled_title)
                }
                Text(
                    text = stringResource(R.string.ocr_confirm_invoice_summary, headerInvoice, state.purchaseDate),
                    style = MaterialTheme.typography.bodySmall,
                    fontWeight = FontWeight.Medium,
                )
                if (state.supplierName.isNotBlank() || state.supplierGstin.isNotBlank()) {
                    Text(
                        text = listOf(state.supplierName, state.supplierGstin)
                            .filter { it.isNotBlank() }
                            .joinToString(" • "),
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
                preview.printedBillTotal?.let { total ->
                    Text(
                        text = stringResource(R.string.suppliers_grand_total_label, Formatters.currency(total)),
                        style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                        fontWeight = FontWeight.SemiBold,
                    )
                }
                if (state.lines.isNotEmpty()) {
                    HorizontalDivider()
                    state.lines.forEachIndexed { idx, line ->
                        Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                            Text(
                                text = "${idx + 1}. ${line.rawDescription.ifBlank { line.productName }}",
                                style = MaterialTheme.typography.bodySmall,
                                fontWeight = FontWeight.Medium,
                            )
                            Text(
                                text = stringResource(
                                    R.string.ocr_offline_preview_line_meta,
                                    line.qtyText,
                                    line.unit,
                                    line.purchaseRateText,
                                    line.gstRateText,
                                ),
                                style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                                color = MaterialTheme.colorScheme.onSecondaryContainer,
                            )
                        }
                    }
                }
            }
        }
    }

    HorizontalDivider()
    Text(
        text = stringResource(R.string.ocr_saved_drafts_heading),
        style = MaterialTheme.typography.labelLarge,
        fontWeight = FontWeight.SemiBold,
    )

    if (state.isLoadingDrafts) {
        MuhaasibLoadingIndicator(size = 24.dp)
    } else if (state.drafts.isEmpty()) {
        Text(
            text = stringResource(R.string.ocr_no_drafts),
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
    } else {
        state.drafts.forEach { draft ->
            val tone = when (draft.status) {
                ExtractionDraftStatuses.REVIEWED_AWAITING_CONFIRMATION -> StatusTone.INFO
                ExtractionDraftStatuses.CONFIRMED_POSTED -> StatusTone.SUCCESS
                ExtractionDraftStatuses.REJECTED -> StatusTone.ERROR
                else -> StatusTone.WARNING
            }
            val draftId = draft.id
            val interactive = draftId != null && (
                draft.status == ExtractionDraftStatuses.DRAFT_PENDING_REVIEW ||
                    draft.status == ExtractionDraftStatuses.REVIEWED_AWAITING_CONFIRMATION
                )
            Surface(
                shape = MaterialTheme.shapes.medium,
                color = MaterialTheme.colorScheme.surfaceContainer,
                modifier = Modifier
                    .fillMaxWidth()
                    .clip(MaterialTheme.shapes.medium)
                    .clickable(enabled = interactive && !busy) { if (draftId != null) onOpenDraft(draftId) },
            ) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            text = draft.supplierInvoiceNo?.takeIf { it.isNotBlank() }
                                ?: draft.supplierName?.takeIf { it.isNotBlank() }
                                ?: stringResource(R.string.suppliers_invoice_unbilled_title),
                            style = MaterialTheme.typography.bodyMedium,
                            fontWeight = FontWeight.SemiBold,
                            modifier = Modifier.weight(1f),
                        )
                        StatusPill(text = draft.status.orEmpty().replace('_', ' '), tone = tone)
                    }
                    val lineCount = draft.lineCount ?: 0
                    val uncertain = draft.uncertainLineCount ?: 0
                    Text(
                        text = if (uncertain > 0) {
                            stringResource(R.string.ocr_draft_line_count_uncertain, lineCount, uncertain)
                        } else {
                            stringResource(R.string.ocr_draft_line_count, lineCount)
                        },
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun ReviewAndEditContent(
    state: InvoiceExtractionUiState,
    busy: Boolean,
    onToggleRawOcr: () -> Unit,
    onUpdateHeader: ((InvoiceExtractionUiState) -> InvoiceExtractionUiState) -> Unit,
    onAddLine: () -> Unit,
    onRemoveLine: (String) -> Unit,
    onUpdateLine: (String, (ExtractedReviewLineDraft) -> ExtractedReviewLineDraft) -> Unit,
    onToggleNewProduct: (String, Boolean) -> Unit,
    onOpenPicker: (String) -> Unit,
) {
    var supplierExpanded by remember { mutableStateOf(false) }

    Text(
        text = stringResource(R.string.ocr_review_step_hint),
        style = MaterialTheme.typography.bodySmall,
        color = MaterialTheme.colorScheme.onSurfaceVariant,
    )
    if (state.templateId != null || state.usedAiFallback || state.mathVerified || state.mathDiscrepancy != null) {
        Row(
            modifier = Modifier.horizontalScroll(rememberScrollState()),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            state.templateId?.let { tid ->
                StatusPill(text = tid.uppercase().replace('_', ' '), tone = StatusTone.INFO)
            }
            if (state.usedAiFallback) {
                StatusPill(text = stringResource(R.string.ocr_ai_fallback_badge), tone = StatusTone.PRIMARY)
            }
            if (state.mathVerified) {
                StatusPill(text = stringResource(R.string.ocr_math_verified_badge), tone = StatusTone.SUCCESS)
            } else if (state.mathDiscrepancy != null) {
                StatusPill(
                    text = stringResource(R.string.ocr_math_mismatch_badge, Formatters.currency(state.mathDiscrepancy)),
                    tone = StatusTone.WARNING,
                )
            }
        }
    }
    if (!state.aiFallbackNote.isNullOrBlank()) {
        Text(
            text = state.aiFallbackNote,
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
    }
    if (state.sourceFileName.isNotBlank()) {
        Text(
            text = stringResource(R.string.ocr_source_file_label, state.sourceFileName),
            style = MaterialTheme.typography.labelMedium,
            color = MaterialTheme.colorScheme.primary,
        )
    }
    if (state.rawOcrText.isNotBlank()) {
        TextButton(onClick = onToggleRawOcr) {
            Text(
                if (state.showRawOcrText) {
                    stringResource(R.string.ocr_hide_raw_text)
                } else {
                    stringResource(R.string.ocr_show_raw_text)
                },
            )
        }
        if (state.showRawOcrText) {
            Surface(
                shape = MaterialTheme.shapes.small,
                color = MaterialTheme.colorScheme.surfaceContainerHighest,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Text(
                    text = state.rawOcrText,
                    style = MaterialTheme.typography.bodySmall,
                    modifier = Modifier.padding(10.dp),
                )
            }
        }
    }

    ExposedDropdownMenuBox(
        expanded = supplierExpanded && !busy,
        onExpandedChange = { if (!busy) supplierExpanded = !supplierExpanded },
        modifier = Modifier.fillMaxWidth(),
    ) {
        val label = state.suppliers.find { it.id == state.supplierId }?.name
            ?: state.supplierName.ifBlank { stringResource(R.string.suppliers_walk_in_supplier) }
        OutlinedTextField(
            value = label,
            onValueChange = {},
            readOnly = true,
            enabled = !busy,
            label = { Text(stringResource(R.string.suppliers_supplier_label)) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = supplierExpanded) },
            modifier = Modifier.menuAnchor(ExposedDropdownMenuAnchorType.PrimaryNotEditable).fillMaxWidth(),
        )
        ExposedDropdownMenu(expanded = supplierExpanded && !busy, onDismissRequest = { supplierExpanded = false }) {
            DropdownMenuItem(
                text = { Text(stringResource(R.string.suppliers_walk_in_supplier)) },
                onClick = {
                    onUpdateHeader { it.copy(supplierId = null) }
                    supplierExpanded = false
                },
            )
            state.suppliers.forEach { sup ->
                DropdownMenuItem(
                    text = { Text(sup.name) },
                    onClick = {
                        onUpdateHeader { it.copy(supplierId = sup.id, supplierName = sup.name, supplierPhone = sup.phone.orEmpty()) }
                        supplierExpanded = false
                    },
                )
            }
        }
    }

    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        PurchaseDocumentClassifications.all.forEach { cls ->
            FilterChip(
                selected = state.documentClassification == cls,
                enabled = !busy,
                onClick = { onUpdateHeader { it.copy(documentClassification = cls) } },
                label = { Text(cls) },
            )
        }
    }

    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        OutlinedTextField(
            value = state.supplierInvoiceNo,
            onValueChange = { v -> onUpdateHeader { it.copy(supplierInvoiceNo = v) } },
            label = { Text(stringResource(R.string.suppliers_invoice_no_label)) },
            singleLine = true,
            enabled = !busy,
            modifier = Modifier.weight(1f),
        )
        OutlinedTextField(
            value = state.purchaseDate,
            onValueChange = { v -> onUpdateHeader { it.copy(purchaseDate = v) } },
            label = { Text(stringResource(R.string.suppliers_date_label)) },
            singleLine = true,
            enabled = !busy,
            modifier = Modifier.weight(1f),
        )
    }

    HorizontalDivider()
    state.lines.forEachIndexed { idx, line ->
        val tone = when {
            line.isNewProduct && line.newProductName.isNotBlank() -> StatusTone.PRIMARY
            line.isNewProduct -> StatusTone.ERROR
            line.productId.isBlank() -> StatusTone.ERROR
            line.originallyUncertain && !line.uncertainMatchAcknowledged -> StatusTone.WARNING
            line.originallyUncertain -> StatusTone.INFO
            else -> StatusTone.SUCCESS
        }
        Surface(
            shape = MaterialTheme.shapes.medium,
            color = MaterialTheme.colorScheme.surfaceContainer,
            modifier = Modifier.fillMaxWidth(),
        ) {
            Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(stringResource(R.string.suppliers_line_number, idx + 1), fontWeight = FontWeight.SemiBold)
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        StatusPill(
                            text = if (line.isNewProduct) {
                                stringResource(R.string.suppliers_auto_created_badge)
                            } else {
                                "${line.matchStatus} ${line.matchConfidencePercent}%"
                            },
                            tone = tone,
                        )
                        if (state.lines.size > 1) {
                            IconButton(onClick = { onRemoveLine(line.localId) }, enabled = !busy) {
                                Icon(Icons.Default.Delete, contentDescription = stringResource(R.string.action_delete))
                            }
                        }
                    }
                }
                if (line.rawDescription.isNotBlank()) {
                    Text(
                        text = line.rawDescription,
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    FilterChip(
                        selected = line.isNewProduct,
                        enabled = !busy,
                        onClick = { onToggleNewProduct(line.localId, !line.isNewProduct) },
                        label = { Text(stringResource(R.string.suppliers_new_product_toggle)) },
                    )
                    if (!line.isNewProduct) {
                        OutlinedButton(
                            onClick = { onOpenPicker(line.localId) },
                            enabled = !busy,
                            modifier = Modifier.weight(1f),
                        ) {
                            Icon(Icons.Default.Search, contentDescription = null, modifier = Modifier.size(16.dp))
                            Spacer(Modifier.width(6.dp))
                            Text(
                                text = line.productName.ifBlank { stringResource(R.string.suppliers_pick_product) },
                                modifier = Modifier.weight(1f),
                            )
                        }
                    }
                }
                if (line.isNewProduct) {
                    OutlinedTextField(
                        value = line.newProductName,
                        onValueChange = { v -> onUpdateLine(line.localId) { it.copy(newProductName = v) } },
                        label = { Text(stringResource(R.string.suppliers_new_product_name_label)) },
                        singleLine = true,
                        enabled = !busy,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        OutlinedTextField(
                            value = line.newProductCategory,
                            onValueChange = { v -> onUpdateLine(line.localId) { it.copy(newProductCategory = v) } },
                            label = { Text(stringResource(R.string.suppliers_new_product_category_label)) },
                            singleLine = true,
                            enabled = !busy,
                            modifier = Modifier.weight(1f),
                        )
                        OutlinedTextField(
                            value = line.newProductBarcode,
                            onValueChange = { v -> onUpdateLine(line.localId) { it.copy(newProductBarcode = v) } },
                            label = { Text(stringResource(R.string.suppliers_new_product_barcode_label)) },
                            singleLine = true,
                            enabled = !busy,
                            modifier = Modifier.weight(1f),
                        )
                    }
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        OutlinedTextField(
                            value = line.newProductSellPriceText,
                            onValueChange = { v -> onUpdateLine(line.localId) { it.copy(newProductSellPriceText = v) } },
                            label = { Text(stringResource(R.string.suppliers_new_product_sell_price_label)) },
                            singleLine = true,
                            enabled = !busy,
                            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                            modifier = Modifier.weight(1f),
                        )
                        OutlinedTextField(
                            value = line.mrpText,
                            onValueChange = { v -> onUpdateLine(line.localId) { it.copy(mrpText = v) } },
                            label = { Text(stringResource(R.string.ocr_line_mrp_label)) },
                            singleLine = true,
                            enabled = !busy,
                            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                            modifier = Modifier.weight(1f),
                        )
                        OutlinedTextField(
                            value = line.newProductExchangePriceText,
                            onValueChange = { v -> onUpdateLine(line.localId) { it.copy(newProductExchangePriceText = v) } },
                            label = { Text(stringResource(R.string.suppliers_new_product_exchange_price_label)) },
                            singleLine = true,
                            enabled = !busy,
                            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                            modifier = Modifier.weight(1f),
                        )
                    }
                } else if (line.originallyUncertain && line.productId.isNotBlank()) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Checkbox(
                            checked = line.uncertainMatchAcknowledged,
                            enabled = !busy,
                            onCheckedChange = { checked ->
                                onUpdateLine(line.localId) { it.copy(uncertainMatchAcknowledged = checked) }
                            },
                        )
                        Text(
                            text = stringResource(R.string.ocr_ack_uncertain_line),
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                }
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    OutlinedTextField(
                        value = line.qtyText,
                        onValueChange = { v -> onUpdateLine(line.localId) { it.copy(qtyText = v) } },
                        label = { Text(stringResource(R.string.suppliers_qty_label)) },
                        singleLine = true,
                        enabled = !busy,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = line.purchaseRateText,
                        onValueChange = { v -> onUpdateLine(line.localId) { it.copy(purchaseRateText = v) } },
                        label = { Text(stringResource(R.string.suppliers_rate_label)) },
                        singleLine = true,
                        enabled = !busy,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = line.lineDiscountText,
                        onValueChange = { v -> onUpdateLine(line.localId) { it.copy(lineDiscountText = v) } },
                        label = { Text(stringResource(R.string.ocr_line_discount_label)) },
                        singleLine = true,
                        enabled = !busy,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = line.gstRateText,
                        onValueChange = { v -> onUpdateLine(line.localId) { it.copy(gstRateText = v) } },
                        label = { Text(stringResource(R.string.suppliers_gst_rate_label)) },
                        singleLine = true,
                        enabled = !busy,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                        modifier = Modifier.weight(0.8f),
                    )
                }
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    if (!line.isNewProduct && line.mrpText.isNotBlank()) {
                        OutlinedTextField(
                            value = line.mrpText,
                            onValueChange = {},
                            label = { Text(stringResource(R.string.ocr_line_mrp_label)) },
                            singleLine = true,
                            readOnly = true,
                            enabled = false,
                            modifier = Modifier.weight(1f),
                        )
                    }
                    OutlinedTextField(
                        value = line.hsnCode,
                        onValueChange = { v -> onUpdateLine(line.localId) { it.copy(hsnCode = v) } },
                        label = { Text(stringResource(R.string.suppliers_hsn_label)) },
                        singleLine = true,
                        enabled = !busy,
                        modifier = Modifier.weight(1f),
                    )
                    OutlinedTextField(
                        value = line.unit,
                        onValueChange = { v -> onUpdateLine(line.localId) { it.copy(unit = v) } },
                        label = { Text(stringResource(R.string.suppliers_unit_label)) },
                        singleLine = true,
                        enabled = !busy,
                        modifier = Modifier.weight(0.8f),
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = if (line.isTaxCreditable) {
                            stringResource(R.string.suppliers_tax_creditable)
                        } else {
                            stringResource(R.string.suppliers_tax_non_creditable)
                        },
                        style = MaterialTheme.typography.bodySmall,
                    )
                    Switch(
                        checked = line.isTaxCreditable,
                        enabled = !busy,
                        onCheckedChange = { checked -> onUpdateLine(line.localId) { it.copy(isTaxCreditable = checked) } },
                    )
                }
            }
        }
    }

    OutlinedButton(onClick = onAddLine, enabled = !busy, modifier = Modifier.fillMaxWidth()) {
        Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(16.dp))
        Spacer(Modifier.width(4.dp))
        Text(stringResource(R.string.suppliers_add_line))
    }

    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        OutlinedTextField(
            value = state.freightText,
            onValueChange = { v -> onUpdateHeader { it.copy(freightText = v) } },
            label = { Text(stringResource(R.string.suppliers_freight_label)) },
            singleLine = true,
            enabled = !busy,
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
            modifier = Modifier.weight(1f),
        )
        OutlinedTextField(
            value = state.purchaseDiscountText,
            onValueChange = { v -> onUpdateHeader { it.copy(purchaseDiscountText = v) } },
            label = { Text(stringResource(R.string.suppliers_discount_label)) },
            singleLine = true,
            enabled = !busy,
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
            modifier = Modifier.weight(1f),
        )
        OutlinedTextField(
            value = state.otherAdjustmentsText,
            onValueChange = { v -> onUpdateHeader { it.copy(otherAdjustmentsText = v) } },
            label = { Text(stringResource(R.string.ocr_other_adjustments_label)) },
            singleLine = true,
            enabled = !busy,
            modifier = Modifier.weight(1f),
        )
    }

    OutlinedTextField(
        value = state.printedBillTotalText,
        onValueChange = { v -> onUpdateHeader { it.copy(printedBillTotalText = v) } },
        label = { Text(stringResource(R.string.suppliers_printed_bill_total_label)) },
        singleLine = true,
        enabled = !busy,
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
        modifier = Modifier.fillMaxWidth(),
    )

    OutlinedTextField(
        value = state.amountPaidText,
        onValueChange = { v -> onUpdateHeader { it.copy(amountPaidText = v) } },
        label = { Text(stringResource(R.string.suppliers_amount_paid_label)) },
        singleLine = true,
        enabled = !busy,
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
        modifier = Modifier.fillMaxWidth(),
    )
    if ((state.amountPaidText.trim().toBigDecimalOrNull() ?: BigDecimal.ZERO) > BigDecimal.ZERO) {
        Row(
            modifier = Modifier.horizontalScroll(rememberScrollState()),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            SupplierPaymentModes.paidModes.forEach { mode ->
                FilterChip(
                    selected = state.paymentMode == mode,
                    enabled = !busy,
                    onClick = { onUpdateHeader { it.copy(paymentMode = mode) } },
                    label = { Text(mode) },
                )
            }
        }
    }
    val showDuplicateOverrideInReview =
        state.error?.code in setOf("duplicate_supplier_invoice", "duplicate_override_reason_required") ||
            state.duplicateOverrideReason.isNotBlank()
    if (showDuplicateOverrideInReview) {
        OutlinedTextField(
            value = state.duplicateOverrideReason,
            onValueChange = { v -> onUpdateHeader { it.copy(duplicateOverrideReason = v) } },
            label = { Text(stringResource(R.string.suppliers_duplicate_override_label)) },
            supportingText = { Text(stringResource(R.string.suppliers_duplicate_override_hint)) },
            enabled = !busy,
            modifier = Modifier.fillMaxWidth(),
        )
    }
}

@Composable
private fun ConfirmAndPostContent(
    state: InvoiceExtractionUiState,
    busy: Boolean,
    onUpdateHeader: ((InvoiceExtractionUiState) -> InvoiceExtractionUiState) -> Unit,
    onEditReviewAgain: () -> Unit,
) {
    val draft = state.activeDraft ?: return
    val total = draft.computedTotalAmount ?: BigDecimal.ZERO
    val duplicateConflict =
        state.error?.code in setOf("duplicate_supplier_invoice", "duplicate_override_reason_required")
    Surface(
        shape = MaterialTheme.shapes.medium,
        color = MaterialTheme.colorScheme.secondaryContainer,
        contentColor = MaterialTheme.colorScheme.onSecondaryContainer,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(modifier = Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(stringResource(R.string.ocr_confirm_heading), style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
            Text(stringResource(R.string.ocr_source_file_label, draft.sourceAttachment?.originalFileName.orEmpty()), style = MaterialTheme.typography.bodySmall)
            Text(
                text = stringResource(R.string.ocr_sha256_label, draft.sourceAttachment?.plaintextSha256.orEmpty().take(16)),
                style = MaterialTheme.typography.labelSmall,
            )
            HorizontalDivider()
            Text(
                text = stringResource(
                    R.string.ocr_confirm_invoice_summary,
                    draft.supplierInvoiceNo?.takeIf { it.isNotBlank() }
                        ?: stringResource(R.string.suppliers_invoice_unbilled_title),
                    draft.purchaseDate.orEmpty(),
                ),
                style = MaterialTheme.typography.bodyMedium,
            )
            Text(
                text = stringResource(R.string.ocr_confirm_lines_summary, draft.lineCount ?: 0),
                style = MaterialTheme.typography.bodyMedium,
            )
            Text(
                text = stringResource(R.string.suppliers_grand_total_label, Formatters.currency(total)),
                style = MaterialTheme.typography.titleMedium.withTabularNumerals(),
                fontWeight = FontWeight.Bold,
            )
        }
    }

    if (duplicateConflict || state.duplicateOverrideReason.isNotBlank()) {
        OutlinedTextField(
            value = state.duplicateOverrideReason,
            onValueChange = { v -> onUpdateHeader { it.copy(duplicateOverrideReason = v) } },
            label = { Text(stringResource(R.string.suppliers_duplicate_override_label)) },
            supportingText = if (duplicateConflict) {
                { Text(stringResource(R.string.suppliers_duplicate_override_hint)) }
            } else {
                null
            },
            enabled = !busy,
            modifier = Modifier.fillMaxWidth(),
        )
    }

    Row(
        verticalAlignment = Alignment.CenterVertically,
        modifier = Modifier
            .fillMaxWidth()
            .clickable(enabled = !busy) { onUpdateHeader { it.copy(humanConfirmedChecked = !it.humanConfirmedChecked) } },
    ) {
        Checkbox(
            checked = state.humanConfirmedChecked,
            enabled = !busy,
            onCheckedChange = { checked -> onUpdateHeader { it.copy(humanConfirmedChecked = checked) } },
        )
        Text(
            text = stringResource(R.string.ocr_human_confirm_checkbox),
            style = MaterialTheme.typography.bodyMedium,
        )
    }

    TextButton(onClick = onEditReviewAgain, enabled = !busy) {
        Text(stringResource(R.string.ocr_edit_review_again))
    }
}

@Composable
private fun LocalProductPickerDialog(
    products: List<ProductCacheEntity>,
    onSelect: (ProductCacheEntity) -> Unit,
    onDismiss: () -> Unit,
) {
    var query by remember { mutableStateOf("") }
    val filtered = remember(products, query) {
        val q = query.trim().lowercase(Locale.ROOT)
        if (q.isEmpty()) products.take(40)
        else products.filter {
            it.name.lowercase(Locale.ROOT).contains(q) || (it.hsnCode?.lowercase(Locale.ROOT)?.contains(q) == true)
        }.take(40)
    }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.suppliers_pick_product)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(
                    value = query,
                    onValueChange = { query = it },
                    label = { Text(stringResource(R.string.suppliers_search_product_hint)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                Column(
                    modifier = Modifier.heightIn(max = 280.dp).verticalScroll(rememberScrollState()),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    filtered.forEach { product ->
                        Surface(
                            shape = MaterialTheme.shapes.small,
                            color = MaterialTheme.colorScheme.surfaceContainer,
                            modifier = Modifier
                                .fillMaxWidth()
                                .clickable { onSelect(product) },
                        ) {
                            Column(modifier = Modifier.padding(10.dp)) {
                                Text(product.name, fontWeight = FontWeight.Medium)
                                Text(
                                    text = "${product.hsnCode ?: ""} • GST ${product.gstRate.stripTrailingZeros().toPlainString()}%",
                                    style = MaterialTheme.typography.bodySmall,
                                )
                            }
                        }
                    }
                }
            }
        },
        confirmButton = {},
        dismissButton = {
            TextButton(onClick = onDismiss) { Text(stringResource(R.string.action_close)) }
        },
    )
}
