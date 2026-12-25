package com.muhaasib.app.ui.documents

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.filled.FindInPage
import androidx.compose.material.icons.filled.UploadFile
import androidx.compose.material.icons.filled.VerifiedUser
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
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
import com.muhaasib.app.ui.components.OwnerOnlyAccessCard
import com.muhaasib.app.ui.openingbalances.OpeningBalanceFileHelper
import kotlinx.coroutines.launch

private data class DocumentActionTarget(
    val id: String,
    val fileName: String,
)

private data class PendingDocumentReplacement(
    val target: DocumentActionTarget,
    val file: PickedReplacementFile,
)

@OptIn(ExperimentalLayoutApi::class)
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
            LinearProgressIndicator(modifier = Modifier.fillMaxWidth())
        }

        LazyColumn(
            modifier = Modifier
                .fillMaxSize()
                .padding(12.dp),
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
                Card(
                    modifier = Modifier.fillMaxWidth(),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
                ) {
                    Column(
                        modifier = Modifier.padding(12.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Text(
                            text = stringResource(R.string.docs_lookup_title),
                            style = MaterialTheme.typography.titleSmall,
                            fontWeight = FontWeight.Bold,
                        )
                        OutlinedTextField(
                            value = state.lookupIdInput,
                            onValueChange = onLookupIdChange,
                            label = { Text(stringResource(R.string.docs_attachment_id_label)) },
                            singleLine = true,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        Button(
                            enabled = !state.isLoadingDocument && state.lookupIdInput.isNotBlank(),
                            onClick = { onLookup(null) },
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
                    )
                }
                items(state.recentLookups, key = { "recent-${it.id}" }) { item ->
                    Card(
                        onClick = { onLookup(item.id) },
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(10.dp),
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
                            AssistChip(onClick = {}, label = { Text(item.status.orEmpty()) })
                        }
                    }
                }
            }

            item(key = "docs-integrity") {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(
                        modifier = Modifier.padding(12.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Text(
                            text = stringResource(R.string.docs_integrity_title),
                            style = MaterialTheme.typography.titleSmall,
                            fontWeight = FontWeight.Bold,
                        )
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Switch(
                                checked = state.includeRemovedInVerification,
                                onCheckedChange = onIncludeRemovedChange,
                            )
                            Spacer(Modifier.width(8.dp))
                            Text(stringResource(R.string.docs_include_removed))
                        }
                        Button(enabled = !state.isVerifying, onClick = onVerifyIntegrity) {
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
                            val scopeLabel = stringResource(
                                if (state.verificationScopeIncludeRemoved == true) {
                                    R.string.docs_integrity_scope_all
                                } else {
                                    R.string.docs_integrity_scope_active
                                },
                            )
                            Text(
                                text = stringResource(
                                    R.string.docs_integrity_summary_format,
                                    res.totalChecked ?: 0,
                                    res.validCount ?: 0,
                                    res.issueCount ?: 0,
                                ),
                                style = MaterialTheme.typography.bodyMedium,
                                fontWeight = FontWeight.SemiBold,
                            )
                            Text(
                                text = stringResource(
                                    R.string.docs_integrity_verified_at_format,
                                    scopeLabel,
                                    res.verifiedAt?.toString().orEmpty(),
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
                                Card(
                                    onClick = { issue.attachmentId?.let(onLookup) },
                                    modifier = Modifier.fillMaxWidth(),
                                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.errorContainer),
                                ) {
                                    Column(modifier = Modifier.padding(10.dp)) {
                                        Text(
                                            text = "${issue.ownerType.orEmpty()} • ${issue.issueCode.orEmpty()}",
                                            style = MaterialTheme.typography.labelMedium,
                                            fontWeight = FontWeight.Bold,
                                            color = MaterialTheme.colorScheme.onErrorContainer,
                                        )
                                        Text(
                                            text = issue.detail.orEmpty(),
                                            style = MaterialTheme.typography.bodySmall,
                                            color = MaterialTheme.colorScheme.onErrorContainer,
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
        AlertDialog(
            onDismissRequest = { if (!state.isMutating) removeTarget = null },
            title = { Text(stringResource(R.string.docs_remove_confirm_title)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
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
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
            },
            confirmButton = {
                Button(
                    enabled = !state.isMutating && reason.isNotBlank(),
                    onClick = { onRemove(target.id, reason) { removeTarget = null } },
                ) {
                    Text(stringResource(R.string.docs_action_remove))
                }
            },
            dismissButton = {
                TextButton(enabled = !state.isMutating, onClick = { removeTarget = null }) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }

    pendingReplacement?.let { replacement ->
        var reason by remember(replacement.target.id) { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { if (!state.isMutating) pendingReplacement = null },
            title = { Text(stringResource(R.string.docs_replace_confirm_title)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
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
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
            },
            confirmButton = {
                Button(
                    enabled = !state.isMutating && reason.isNotBlank(),
                    onClick = {
                        onReplace(replacement.target.id, replacement.file, reason) { pendingReplacement = null }
                    },
                ) {
                    Text(stringResource(R.string.docs_action_replace))
                }
            },
            dismissButton = {
                TextButton(enabled = !state.isMutating, onClick = { pendingReplacement = null }) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }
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
                    text = doc.originalFileName.orEmpty(),
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier.weight(1f),
                )
                AssistChip(onClick = {}, label = { Text(doc.status.orEmpty()) })
            }
            Text("${doc.ownerType.orEmpty()} • ${doc.documentKind.orEmpty()} • ${doc.contentType.orEmpty()} • ${doc.sizeBytes ?: 0} B", style = MaterialTheme.typography.bodySmall)
            Text(
                text = "SHA-256: ${doc.plaintextSha256.orEmpty().take(24)}…",
                style = MaterialTheme.typography.labelSmall.copy(fontFamily = FontFamily.Monospace),
            )
            if (doc.isEncrypted == true) {
                Text(
                    text = stringResource(R.string.docs_encrypted_format, doc.encryptionKeyVersion ?: 0),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.primary,
                )
            }
            doc.removalReason?.takeIf { it.isNotBlank() }?.let { reason ->
                Text(
                    text = stringResource(R.string.docs_removal_reason_format, reason),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
                )
            }
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Button(enabled = !isDownloading, onClick = onDownload) {
                    Icon(Icons.Default.Download, contentDescription = null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.docs_action_download))
                }
                if (isActive) {
                    OutlinedButton(enabled = !isMutating, onClick = onReplaceClick) {
                        Icon(Icons.Default.UploadFile, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.docs_action_replace))
                    }
                    TextButton(enabled = !isMutating, onClick = onRemoveClick) {
                        Text(
                            stringResource(R.string.docs_action_remove),
                            color = MaterialTheme.colorScheme.error,
                        )
                    }
                }
                doc.replacedByAttachmentId?.takeIf { it.isNotBlank() }?.let { replacementId ->
                    OutlinedButton(onClick = { onOpenReplacement(replacementId) }) {
                        Text(stringResource(R.string.docs_view_replacement))
                    }
                }
            }
        }
    }
}
