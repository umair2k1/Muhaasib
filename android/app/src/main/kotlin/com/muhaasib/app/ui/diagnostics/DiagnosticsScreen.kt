package com.muhaasib.app.ui.diagnostics

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.widget.Toast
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
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.BugReport
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.DiagnosticLogEntryDto
import com.muhaasib.app.data.repository.DiagnosticFiltersConfig
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.OwnerOnlyAccessCard

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun DiagnosticsScreen(
    state: DiagnosticsUiState,
    onSourceChange: (String) -> Unit,
    onSeverityChange: (String) -> Unit,
    onModuleChange: (String) -> Unit,
    onCorrelationIdChange: (String) -> Unit,
    onOperationIdChange: (String) -> Unit,
    onDeviceIdChange: (String) -> Unit,
    onSearchQueryChange: (String) -> Unit,
    onFromDateChange: (String) -> Unit,
    onToDateChange: (String) -> Unit,
    onSearch: (Int) -> Unit,
    onClearFilters: () -> Unit,
    onExportBundle: () -> Unit,
    onSelectEntry: (DiagnosticLogEntryDto?) -> Unit,
    onUploadClientReport: (String, String, String, String, String?, String?, String?, String?, () -> Unit) -> Unit,
    onDismissListError: () -> Unit,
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

    var showReportDialog by remember { mutableStateOf(false) }
    var showAdvancedFilters by remember { mutableStateOf(false) }
    val context = LocalContext.current

    Column(modifier = modifier.fillMaxSize()) {
        if (state.isLoading || state.isExporting || state.isUploadingReport) {
            LinearProgressIndicator(modifier = Modifier.fillMaxWidth())
        }

        LazyColumn(
            modifier = Modifier
                .fillMaxSize()
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            if (state.actionError != null) {
                item(key = "diag-action-err") {
                    ApiErrorBanner(
                        error = state.actionError,
                        onDismiss = onDismissActionError,
                        screenContext = "Diagnostics",
                    )
                }
            }
            if (state.listError != null) {
                item(key = "diag-list-err") {
                    ApiErrorBanner(
                        error = state.listError,
                        onDismiss = onDismissListError,
                        actionLabel = stringResource(R.string.action_retry),
                        onAction = { onSearch(state.page) },
                        screenContext = "Diagnostics / Search",
                    )
                }
            }

            item(key = "diag-controls") {
                Card(
                    modifier = Modifier.fillMaxWidth(),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
                ) {
                    Column(
                        modifier = Modifier.padding(12.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        OutlinedTextField(
                            value = state.searchQuery,
                            onValueChange = onSearchQueryChange,
                            label = { Text(stringResource(R.string.diag_search_label)) },
                            singleLine = true,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            DiagnosticFiltersConfig.sources.forEach { src ->
                                FilterChip(
                                    selected = state.source == src,
                                    onClick = { onSourceChange(src) },
                                    label = { Text(src.replaceFirstChar { it.uppercase() }) },
                                )
                            }
                        }
                        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            FilterChip(
                                selected = state.severity.isEmpty(),
                                onClick = { onSeverityChange("") },
                                label = { Text(stringResource(R.string.diag_severity_all)) },
                            )
                            listOf("Warning", "Error", "Critical", "Fatal", "Information").forEach { sev ->
                                FilterChip(
                                    selected = state.severity == sev,
                                    onClick = { onSeverityChange(sev) },
                                    label = { Text(sev) },
                                )
                            }
                        }
                        TextButton(onClick = { showAdvancedFilters = !showAdvancedFilters }) {
                            Text(
                                stringResource(
                                    if (showAdvancedFilters) R.string.diag_hide_filters else R.string.diag_more_filters,
                                ),
                            )
                        }
                        if (showAdvancedFilters) {
                            OutlinedTextField(
                                value = state.correlationIdFilter,
                                onValueChange = onCorrelationIdChange,
                                label = { Text(stringResource(R.string.diag_correlation_label)) },
                                singleLine = true,
                                modifier = Modifier.fillMaxWidth(),
                            )
                            OutlinedTextField(
                                value = state.operationIdFilter,
                                onValueChange = onOperationIdChange,
                                label = { Text(stringResource(R.string.diag_operation_label)) },
                                singleLine = true,
                                modifier = Modifier.fillMaxWidth(),
                            )
                            OutlinedTextField(
                                value = state.deviceIdFilter,
                                onValueChange = onDeviceIdChange,
                                label = { Text(stringResource(R.string.diag_device_label)) },
                                singleLine = true,
                                modifier = Modifier.fillMaxWidth(),
                            )
                            OutlinedTextField(
                                value = state.moduleFilter,
                                onValueChange = onModuleChange,
                                label = { Text(stringResource(R.string.diag_module_label)) },
                                singleLine = true,
                                modifier = Modifier.fillMaxWidth(),
                            )
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                OutlinedTextField(
                                    value = state.fromDate,
                                    onValueChange = onFromDateChange,
                                    label = { Text(stringResource(R.string.diag_from_label)) },
                                    singleLine = true,
                                    modifier = Modifier.weight(1f),
                                )
                                OutlinedTextField(
                                    value = state.toDate,
                                    onValueChange = onToDateChange,
                                    label = { Text(stringResource(R.string.diag_to_label)) },
                                    singleLine = true,
                                    modifier = Modifier.weight(1f),
                                )
                            }
                        }
                        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            Button(enabled = !state.isLoading, onClick = { onSearch(1) }) {
                                Icon(Icons.Default.Search, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(Modifier.width(4.dp))
                                Text(stringResource(R.string.action_search))
                            }
                            OutlinedButton(onClick = onClearFilters) {
                                Text(stringResource(R.string.action_clear))
                            }
                            OutlinedButton(enabled = !state.isExporting, onClick = onExportBundle) {
                                Icon(Icons.Default.Download, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(Modifier.width(4.dp))
                                Text(stringResource(R.string.diag_export_bundle))
                            }
                            OutlinedButton(onClick = { showReportDialog = true }) {
                                Icon(Icons.Default.BugReport, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(Modifier.width(4.dp))
                                Text(stringResource(R.string.diag_send_report))
                            }
                        }
                    }
                }
            }

            item(key = "diag-count") {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = stringResource(R.string.diag_results_format, state.totalCount, state.page),
                        style = MaterialTheme.typography.labelLarge,
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        TextButton(
                            enabled = state.page > 1 && !state.isLoading,
                            onClick = { onSearch(state.page - 1) },
                        ) { Text(stringResource(R.string.action_previous)) }
                        TextButton(
                            enabled = state.hasMore && !state.isLoading,
                            onClick = { onSearch(state.page + 1) },
                        ) { Text(stringResource(R.string.action_next)) }
                    }
                }
            }

            if (state.entries.isEmpty() && !state.isLoading && state.listError == null) {
                item(key = "diag-empty") {
                    Text(
                        text = stringResource(R.string.diag_empty),
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }

            items(state.entries, key = { it.id ?: "${it.source}-${it.occurredAt}-${it.message.hashCode()}" }) { entry ->
                Card(
                    onClick = { onSelectEntry(entry) },
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(12.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            FlowRow(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                                AssistChip(onClick = {}, label = { Text(entry.severity.orEmpty()) })
                                AssistChip(onClick = {}, label = { Text(entry.source.orEmpty()) })
                                if (!entry.module.isNullOrBlank()) {
                                    AssistChip(onClick = {}, label = { Text(entry.module) })
                                }
                            }
                            if (entry.statusCode != null) {
                                Text(
                                    text = entry.statusCode.toString(),
                                    style = MaterialTheme.typography.labelMedium,
                                    fontWeight = FontWeight.Bold,
                                )
                            }
                        }
                        Text(
                            text = entry.message.orEmpty(),
                            style = MaterialTheme.typography.bodyMedium,
                            maxLines = 3,
                        )
                        Text(
                            text = listOfNotNull(
                                entry.occurredAt?.toString(),
                                entry.errorCode?.takeIf { it.isNotBlank() }?.let { "code=$it" },
                                entry.correlationId?.takeIf { it.isNotBlank() }?.let { "cid=$it" },
                            ).joinToString(" • "),
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            }
        }
    }

    state.selectedEntry?.let { entry ->
        val copiedToastText = stringResource(R.string.error_copied)
        AlertDialog(
            onDismissRequest = { onSelectEntry(null) },
            title = { Text(stringResource(R.string.diag_entry_detail_title)) },
            text = {
                val summary = remember(entry) {
                    buildString {
                        appendLine("Source: ${entry.source.orEmpty()}")
                        appendLine("Severity: ${entry.severity.orEmpty()}")
                        appendLine("Occurred: ${entry.occurredAt?.toString().orEmpty()}")
                        entry.module?.let { appendLine("Module: $it") }
                        entry.action?.let { appendLine("Action: $it") }
                        entry.endpoint?.let { appendLine("Endpoint: ${entry.method.orEmpty()} $it") }
                        entry.statusCode?.let { appendLine("Status: $it") }
                        entry.errorCode?.let { appendLine("Error Code: $it") }
                        entry.correlationId?.let { appendLine("Correlation ID: $it") }
                        entry.operationId?.let { appendLine("Operation ID: $it") }
                        entry.deviceId?.let { appendLine("Device ID: $it") }
                        entry.userDisplayName?.let { appendLine("User: $it") }
                        appendLine("Message: ${entry.message.orEmpty()}")
                        entry.exception?.let { appendLine("\nException:\n$it") }
                        entry.stackTrace?.let { appendLine("\nStack:\n$it") }
                    }.trim()
                }
                Text(
                    text = summary,
                    style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace),
                    modifier = Modifier.verticalScroll(rememberScrollState()),
                )
            },
            confirmButton = {
                TextButton(
                    onClick = {
                        val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
                        clipboard?.setPrimaryClip(ClipData.newPlainText("Muhaasib Diagnostic Log", formatEntryCopy(entry)))
                        Toast.makeText(context, copiedToastText, Toast.LENGTH_SHORT).show()
                    },
                ) {
                    Icon(Icons.Default.ContentCopy, contentDescription = null, modifier = Modifier.size(16.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(stringResource(R.string.action_copy))
                }
            },
            dismissButton = {
                TextButton(onClick = { onSelectEntry(null) }) { Text(stringResource(R.string.action_close)) }
            },
        )
    }

    if (showReportDialog) {
        SendClientReportDialog(
            isSubmitting = state.isUploadingReport,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showReportDialog = false },
            onSubmit = { severity, category, module, message, errorCode ->
                onUploadClientReport(
                    severity,
                    category,
                    module,
                    message,
                    null,
                    errorCode,
                    null,
                    null,
                ) { showReportDialog = false }
            },
        )
    }
}

private fun formatEntryCopy(entry: DiagnosticLogEntryDto): String = buildString {
    appendLine("Source: ${entry.source.orEmpty()}")
    appendLine("Severity: ${entry.severity.orEmpty()}")
    appendLine("Occurred: ${entry.occurredAt?.toString().orEmpty()}")
    entry.correlationId?.let { appendLine("CorrelationId: $it") }
    entry.operationId?.let { appendLine("OperationId: $it") }
    entry.deviceId?.let { appendLine("DeviceId: $it") }
    entry.module?.let { appendLine("Module: $it") }
    entry.errorCode?.let { appendLine("ErrorCode: $it") }
    appendLine("Message: ${entry.message.orEmpty()}")
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun SendClientReportDialog(
    isSubmitting: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String, String, String, String, String?) -> Unit,
) {
    var severity by remember { mutableStateOf("Error") }
    var category by remember { mutableStateOf("manual_report") }
    var module by remember { mutableStateOf("android_admin") }
    var message by remember { mutableStateOf("") }
    var errorCode by remember { mutableStateOf("") }

    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.diag_send_report)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Diagnostics / Send Report")
                }
                Text(
                    text = stringResource(R.string.diag_report_privacy_note),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    DiagnosticFiltersConfig.clientReportSeverities.forEach { sev ->
                        FilterChip(
                            selected = severity == sev,
                            onClick = { severity = sev },
                            label = { Text(sev) },
                        )
                    }
                }
                OutlinedTextField(
                    value = category,
                    onValueChange = { category = it },
                    label = { Text(stringResource(R.string.diag_report_category_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = module,
                    onValueChange = { module = it },
                    label = { Text(stringResource(R.string.diag_module_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = errorCode,
                    onValueChange = { errorCode = it },
                    label = { Text(stringResource(R.string.diag_report_error_code_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = message,
                    onValueChange = { message = it },
                    label = { Text(stringResource(R.string.diag_report_message_label)) },
                    minLines = 2,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                enabled = !isSubmitting && category.isNotBlank() && module.isNotBlank() && message.isNotBlank(),
                onClick = {
                    onSubmit(
                        severity,
                        category,
                        module,
                        message,
                        errorCode.trim().takeIf { it.isNotEmpty() },
                    )
                },
            ) {
                Text(stringResource(R.string.diag_send_report))
            }
        },
        dismissButton = {
            TextButton(enabled = !isSubmitting, onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}
