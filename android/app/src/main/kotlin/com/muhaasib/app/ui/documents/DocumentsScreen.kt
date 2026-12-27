package com.muhaasib.app.ui.documents

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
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
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.filled.FindInPage
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.UploadFile
import androidx.compose.material.icons.filled.VerifiedUser
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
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
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.DocumentAttachmentDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.data.repository.DocumentLimits
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLinearLoadingIndicator
import com.muhaasib.app.ui.components.OwnerOnlyAccessCard
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.openingbalances.OpeningBalanceFileHelper
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import kotlinx.coroutines.launch

private data class DocumentActionTarget(
    val id: String,
    val fileName: String,
)

private data class PendingDocumentReplacement(
    val target: DocumentActionTarget,
    val file: PickedReplacementFile,
)

@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
@Composable
fun DocumentsScreen(
    state: DocumentsUiState,
    onLookupIdChange: (String) -> Unit,
    onLookup: (String?) -> Unit,
    onDownload: () -> Unit,
    onRemove: (String, String, () -> Unit) -> Unit,
    onReplace: (String, PickedReplacementFile, String, () -> Unit) -> Unit,
    onIncludeRemovedChange: (Boolean) -> Unit,
    onVerifyIntegrity: () -> Unit,
    onReportActionError: (ApiError) -> Unit,
    onDismissLookupError: () -> Unit,
    onDismissVerificationError: () -> Unit,
    onDismissActionError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    if (!state.isOwner) {
        OwnerOnlyAccessCard(
            title = stringResource(R.string.wave_d_owner_only_title),
            message = stringResource(R.string.wave_d_owner_only_message),
            modifier = modifier,
        )
        return
    }

    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val activeLocale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)
    var removeTarget by remember { mutableStateOf<DocumentActionTarget?>(null) }
    var replacePickerTarget by remember { mutableStateOf<DocumentActionTarget?>(null) }
    var pendingReplacement by remember { mutableStateOf<PendingDocumentReplacement?>(null) }

    val replacePicker = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.OpenDocument(),
    ) { uri ->
        val capturedTarget = replacePickerTarget
        replacePickerTarget = null
        if (uri == null || capturedTarget == null) return@rememberLauncherForActivityResult
        scope.launch {
            when (
                val picked = OpeningBalanceFileHelper.readPickedDocument(
                    context = context,
                    uri = uri,
                    maxBytes = DocumentLimits.MAX_UPLOAD_BYTES,
                )
            ) {
                is AppResult.Success -> {
                    pendingReplacement = PendingDocumentReplacement(
                        target = capturedTarget,
                        file = PickedReplacementFile(
                            fileName = picked.value.fileName,
                            contentType = picked.value.contentType,
                            bytes = picked.value.bytes,
                        ),
                    )
                }
                is AppResult.Failure -> onReportActionError(picked.error)
            }
        }
    }

    Column(modifier = modifier.fillMaxSize()) {
        if (state.isLoadingDocument || state.isDownloading || state.isMutating || state.isVerifying) {
            MuhaasibLinearLoadingIndicator()
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            if (state.actionError != null) {
                item(key = "docs-action-err") {
                    ApiErrorBanner(
                        error = state.actionError,
                        onDismiss = onDismissActionError,
                        screenContext = "Documents Archive",
                    )
                }
            }
            if (state.lookupError != null) {
                item(key = "docs-lookup-err") {
                    ApiErrorBanner(
                        error = state.lookupError,
                        onDismiss = onDismissLookupError,
                        actionLabel = stringResource(R.string.action_retry),
                        onAction = { onLookup(null) },
                        screenContext = "Documents / Lookup",
                    )
                }
            }

            item(key = "docs-lookup") {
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
                            text = stringResource(R.string.docs_lookup_title),
                            style = MaterialTheme.typography.titleMedium,
                            fontWeight = FontWeight.SemiBold,
                        )
                        OutlinedTextField(
                            value = state.lookupIdInput,
                            onValueChange = onLookupIdChange,
                            label = { Text(stringResource(R.string.docs_attachment_id_label)) },
                            singleLine = true,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        Button(
                            enabled = !state.isLoadingDocument && state.lookupIdInput.isNotBlank(),
                            onClick = { onLookup(null) },
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) {
                            Icon(Icons.Default.FindInPage, contentDescription = null, modifier = Modifier.size(18.dp))
                            Spacer(Modifier.width(6.dp))
                            Text(stringResource(R.string.docs_action_lookup))
                        }
                    }
                }
            }

            state.activeDocument?.let { doc ->
                item(key = "docs-active") {
                    DocumentDetailCard(
                        doc = doc,
                        isDownloading = state.isDownloading,
                        isMutating = state.isMutating,
                        onDownload = onDownload,
                        onOpenReplacement = { onLookup(it) },
                        onReplaceClick = {
                            val docId = doc.id ?: return@DocumentDetailCard
                            replacePickerTarget = DocumentActionTarget(
                                id = docId,
                                fileName = doc.originalFileName.orEmpty(),
                            )
                            replacePicker.launch(DocumentLimits.allowedMimeTypes.toTypedArray())
                        },
                        onRemoveClick = {
                            val docId = doc.id ?: return@DocumentDetailCard
                            removeTarget = DocumentActionTarget(
                                id = docId,
                                fileName = doc.originalFileName.orEmpty(),
                            )
                        },
                    )
                }
            }

            if (state.recentLookups.isNotEmpty()) {
                item(key = "docs-recent-header") {
                    Text(
                        text = stringResource(R.string.docs_recent_title),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                        color = MaterialTheme.colorScheme.primary,
                    )
                }
                items(state.recentLookups, key = { "recent-${it.id}" }) { item ->
                    Surface(
                        shape = MaterialTheme.shapes.large,
                        color = MaterialTheme.colorScheme.surfaceContainerLow,
                        modifier = Modifier
                            .fillMaxWidth()
                            .clip(MaterialTheme.shapes.large)
                            .clickable { onLookup(item.id) },
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(14.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(item.originalFileName.orEmpty(), style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Medium)
                                Text(
                                    "${item.ownerType.orEmpty()} • ${item.documentKind.orEmpty()}",
                                    style = MaterialTheme.typography.labelSmall,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                            Spacer(Modifier.width(8.dp))
                            StatusPill(
                                text = item.status.orEmpty(),
                                tone = documentStatusTone(item.status),
                                showDot = true,
                            )
                        }
                    }
                }
            }

            item(key = "docs-integrity") {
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
                            text = stringResource(R.string.docs_integrity_title),
                            style = MaterialTheme.typography.titleMedium,
                            fontWeight = FontWeight.SemiBold,
                        )
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(
                                text = stringResource(R.string.docs_include_removed),
                                modifier = Modifier.weight(1f),
                            )
                            Switch(
                                checked = state.includeRemovedInVerification,
                                onCheckedChange = onIncludeRemovedChange,
                            )
                        }
                        Button(
                            enabled = !state.isVerifying,
                            onClick = onVerifyIntegrity,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) {
                            Icon(Icons.Default.VerifiedUser, contentDescription = null, modifier = Modifier.size(18.dp))
                            Spacer(Modifier.width(6.dp))
                            Text(stringResource(R.string.docs_verify_integrity))
                        }
                        if (state.verificationError != null) {
                            ApiErrorBanner(
                                error = state.verificationError,
                                onDismiss = onDismissVerificationError,
                                actionLabel = stringResource(R.string.action_retry),
                                onAction = onVerifyIntegrity,
                                screenContext = "Documents / Integrity",
                            )
                        }
                        state.verificationResult?.let { res ->
                            val hasIssues = (res.issueCount ?: 0) > 0
                            val scopeLabel = stringResource(
                                if (state.verificationScopeIncludeRemoved == true) {
                                    R.string.docs_integrity_scope_all
                                } else {
                                    R.string.docs_integrity_scope_active
                                },
                            )
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(
                                    text = stringResource(
                                        R.string.docs_integrity_summary_format,
                                        res.totalChecked ?: 0,
                                        res.validCount ?: 0,
                                        res.issueCount ?: 0,
                                    ),
                                    style = MaterialTheme.typography.bodyMedium.withTabularNumerals(),
                                    fontWeight = FontWeight.SemiBold,
                                    modifier = Modifier.weight(1f),
                                )
                                StatusPill(
                                    text = stringResource(if (hasIssues) R.string.status_mismatch else R.string.status_verified),
                                    tone = if (hasIssues) StatusTone.ERROR else StatusTone.SUCCESS,
                                    showDot = true,
                                )
                            }
                            val friendlyTime = res.verifiedAt?.toString()?.let { iso ->
                                MuhaasibDateFormatters.friendlyDateTime(
                                    isoTimestamp = iso,
                                    locale = activeLocale,
                                    todayLabel = todayLabel,
                                    yesterdayLabel = yesterdayLabel,
                                ).orEmpty()
                            }.orEmpty()
                            Text(
                                text = stringResource(
                                    R.string.docs_integrity_verified_at_format,
                                    scopeLabel,
                                    friendlyTime,
                                ),
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                            if (state.verificationStale) {
                                Text(
                                    text = stringResource(R.string.docs_integrity_stale_warning),
                                    style = MaterialTheme.typography.labelSmall,
                                    color = MaterialTheme.colorScheme.error,
                                )
                            }
                            res.issues.orEmpty().forEach { issue ->
                                Surface(
                                    shape = MaterialTheme.shapes.medium,
                                    color = MaterialTheme.colorScheme.errorContainer,
                                    contentColor = MaterialTheme.colorScheme.onErrorContainer,
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .clip(MaterialTheme.shapes.medium)
                                        .clickable { issue.attachmentId?.let(onLookup) },
                                ) {
                                    Column(modifier = Modifier.padding(12.dp)) {
                                        Text(
                                            text = "${issue.ownerType.orEmpty()} • ${issue.issueCode.orEmpty()}",
                                            style = MaterialTheme.typography.labelMedium,
                                            fontWeight = FontWeight.Bold,
                                        )
                                        Text(
                                            text = issue.detail.orEmpty(),
                                            style = MaterialTheme.typography.bodySmall,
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

    removeTarget?.let { target ->
        var reason by remember(target.id) { mutableStateOf("") }
        val sheetState = rememberGuardedModalSheetState(isBusy = state.isMutating)
        ModalBottomSheet(
            onDismissRequest = { if (!state.isMutating) removeTarget = null },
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
                    text = stringResource(R.string.docs_remove_confirm_title),
                    style = MaterialTheme.typography.titleLarge,
                    fontWeight = FontWeight.Bold,
                )
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .weight(1f, fill = false)
                        .verticalScroll(rememberScrollState()),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    if (state.actionError != null) {
                        ApiErrorBanner(
                            error = state.actionError,
                            onDismiss = onDismissActionError,
                            screenContext = "Documents / Remove",
                        )
                    }
                    Text(
                        text = stringResource(R.string.docs_remove_target_format, target.fileName, target.id.take(8)),
                        style = MaterialTheme.typography.labelMedium,
                        fontWeight = FontWeight.SemiBold,
                    )
                    Text(stringResource(R.string.docs_remove_confirm_body))
                    OutlinedTextField(
                        value = reason,
                        onValueChange = { reason = it },
                        label = { Text(stringResource(R.string.docs_reason_label)) },
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                ) {
                    TextButton(enabled = !state.isMutating, onClick = { removeTarget = null }) {
                        Text(stringResource(R.string.action_cancel))
                    }
                    Button(
                        enabled = !state.isMutating && reason.isNotBlank(),
                        onClick = { onRemove(target.id, reason) { removeTarget = null } },
                        colors = ButtonDefaults.buttonColors(containerColor = MaterialTheme.colorScheme.error),
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.docs_action_remove))
                    }
                }
            }
        }
    }

    pendingReplacement?.let { replacement ->
        var reason by remember(replacement.target.id) { mutableStateOf("") }
        val sheetState = rememberGuardedModalSheetState(isBusy = state.isMutating)
        ModalBottomSheet(
            onDismissRequest = { if (!state.isMutating) pendingReplacement = null },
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
                    text = stringResource(R.string.docs_replace_confirm_title),
                    style = MaterialTheme.typography.titleLarge,
                    fontWeight = FontWeight.Bold,
                )
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .weight(1f, fill = false)
                        .verticalScroll(rememberScrollState()),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    if (state.actionError != null) {
                        ApiErrorBanner(
                            error = state.actionError,
                            onDismiss = onDismissActionError,
                            screenContext = "Documents / Replace",
                        )
                    }
                    Text(
                        text = stringResource(
                            R.string.docs_replace_target_format,
                            replacement.target.fileName,
                            replacement.target.id.take(8),
                        ),
                        style = MaterialTheme.typography.labelMedium,
                        fontWeight = FontWeight.SemiBold,
                    )
                    Text(
                        stringResource(
                            R.string.docs_replace_file_format,
                            replacement.file.fileName,
                            replacement.file.bytes.size,
                        ),
                    )
                    OutlinedTextField(
                        value = reason,
                        onValueChange = { reason = it },
                        label = { Text(stringResource(R.string.docs_reason_label)) },
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                ) {
                    TextButton(enabled = !state.isMutating, onClick = { pendingReplacement = null }) {
                        Text(stringResource(R.string.action_cancel))
                    }
                    Button(
                        enabled = !state.isMutating && reason.isNotBlank(),
                        onClick = {
                            onReplace(replacement.target.id, replacement.file, reason) { pendingReplacement = null }
                        },
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.docs_action_replace))
                    }
                }
            }
        }
    }
}

private fun documentStatusTone(status: String?): StatusTone = when (status?.lowercase()) {
    "active", "verified" -> StatusTone.SUCCESS
    "removed", "deleted", "mismatch" -> StatusTone.ERROR
    "replaced" -> StatusTone.WARNING
    else -> StatusTone.NEUTRAL
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun DocumentDetailCard(
    doc: DocumentAttachmentDto,
    isDownloading: Boolean,
    isMutating: Boolean,
    onDownload: () -> Unit,
    onOpenReplacement: (String) -> Unit,
    onReplaceClick: () -> Unit,
    onRemoveClick: () -> Unit,
) {
    val isActive = doc.status.equals("Active", ignoreCase = true)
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
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = doc.originalFileName.orEmpty(),
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier.weight(1f),
                )
                Spacer(Modifier.width(8.dp))
                StatusPill(
                    text = doc.status.orEmpty(),
                    tone = documentStatusTone(doc.status),
                    showDot = true,
                )
            }
            Text(
                "${doc.ownerType.orEmpty()} • ${doc.documentKind.orEmpty()} • ${doc.contentType.orEmpty()} • ${doc.sizeBytes ?: 0} B",
                style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            Surface(
                shape = MaterialTheme.shapes.medium,
                color = MaterialTheme.colorScheme.surfaceContainer,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Text(
                    text = "SHA-256: ${doc.plaintextSha256.orEmpty().take(24)}…",
                    style = MaterialTheme.typography.labelSmall.copy(fontFamily = FontFamily.Monospace),
                    modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
                )
            }
            if (doc.isEncrypted == true) {
                StatusPill(
                    text = stringResource(R.string.docs_encrypted_format, doc.encryptionKeyVersion ?: 0),
                    tone = StatusTone.PRIMARY,
                    icon = Icons.Default.Lock,
                )
            }
            doc.removalReason?.takeIf { it.isNotBlank() }?.let { reason ->
                Text(
                    text = stringResource(R.string.docs_removal_reason_format, reason),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
                )
            }
            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Button(
                    enabled = !isDownloading,
                    onClick = onDownload,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Icon(Icons.Default.Download, contentDescription = null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(stringResource(R.string.docs_action_download))
                }
                if (isActive) {
                    OutlinedButton(
                        enabled = !isMutating,
                        onClick = onReplaceClick,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Icon(Icons.Default.UploadFile, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(6.dp))
                        Text(stringResource(R.string.docs_action_replace))
                    }
                    TextButton(
                        enabled = !isMutating,
                        onClick = onRemoveClick,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(
                            stringResource(R.string.docs_action_remove),
                            color = MaterialTheme.colorScheme.error,
                        )
                    }
                }
                doc.replacedByAttachmentId?.takeIf { it.isNotBlank() }?.let { replacementId ->
                    OutlinedButton(
                        onClick = { onOpenReplacement(replacementId) },
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.docs_view_replacement))
                    }
                }
            }
        }
    }
}
