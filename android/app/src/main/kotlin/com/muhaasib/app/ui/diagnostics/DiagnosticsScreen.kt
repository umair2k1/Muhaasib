package com.muhaasib.app.ui.diagnostics

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.widget.Toast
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
import androidx.compose.material.icons.filled.BugReport
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.filled.ExpandLess
import androidx.compose.material.icons.filled.ExpandMore
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.DiagnosticLogEntryDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.DiagnosticFiltersConfig
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.MuhaasibLinearLoadingIndicator
import com.muhaasib.app.ui.components.OwnerOnlyAccessCard
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberActiveLocale
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals

@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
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

    var showReportSheet by remember { mutableStateOf(false) }
    var showAdvancedFilters by remember { mutableStateOf(false) }
    val context = LocalContext.current
    val activeLocale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)

    Column(modifier = modifier.fillMaxSize()) {
        if (state.isLoading || state.isExporting || state.isUploadingReport) {
            MuhaasibLinearLoadingIndicator()
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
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
                Surface(
                    shape = MuhaasibShapeTokens.HeroCard,
                    color = MaterialTheme.colorScheme.surfaceContainerLow,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(16.dp),
                        verticalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        OutlinedTextField(
                            value = state.searchQuery,
                            onValueChange = onSearchQueryChange,
                            label = { Text(stringResource(R.string.diag_search_label)) },
                            leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
                            singleLine = true,
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        FlowRow(
                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                            verticalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            DiagnosticFiltersConfig.sources.forEach { src ->
                                FilterChip(
                                    selected = state.source == src,
                                    onClick = { onSourceChange(src) },
                                    shape = MuhaasibShapeTokens.Pill,
                                    label = { Text(src.replaceFirstChar { it.uppercase() }) },
                                )
                            }
                        }
                        FlowRow(
                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                            verticalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            FilterChip(
                                selected = state.severity.isEmpty(),
                                onClick = { onSeverityChange("") },
                                shape = MuhaasibShapeTokens.Pill,
                                label = { Text(stringResource(R.string.diag_severity_all)) },
                            )
                            listOf("Warning", "Error", "Critical", "Fatal", "Information").forEach { sev ->
                                FilterChip(
                                    selected = state.severity == sev,
                                    onClick = { onSeverityChange(sev) },
                                    shape = MuhaasibShapeTokens.Pill,
                                    label = { Text(sev) },
                                )
                            }
                        }
                        TextButton(
                            onClick = { showAdvancedFilters = !showAdvancedFilters },
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) {
                            Icon(
                                imageVector = if (showAdvancedFilters) Icons.Default.ExpandLess else Icons.Default.ExpandMore,
                                contentDescription = null,
                                modifier = Modifier.size(18.dp),
                            )
                            Spacer(Modifier.width(4.dp))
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
                                shape = MaterialTheme.shapes.medium,
                                modifier = Modifier.fillMaxWidth(),
                            )
                            OutlinedTextField(
                                value = state.operationIdFilter,
                                onValueChange = onOperationIdChange,
                                label = { Text(stringResource(R.string.diag_operation_label)) },
                                singleLine = true,
                                shape = MaterialTheme.shapes.medium,
                                modifier = Modifier.fillMaxWidth(),
                            )
                            OutlinedTextField(
                                value = state.deviceIdFilter,
                                onValueChange = onDeviceIdChange,
                                label = { Text(stringResource(R.string.diag_device_label)) },
                                singleLine = true,
                                shape = MaterialTheme.shapes.medium,
                                modifier = Modifier.fillMaxWidth(),
                            )
                            OutlinedTextField(
                                value = state.moduleFilter,
                                onValueChange = onModuleChange,
                                label = { Text(stringResource(R.string.diag_module_label)) },
                                singleLine = true,
                                shape = MaterialTheme.shapes.medium,
                                modifier = Modifier.fillMaxWidth(),
                            )
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                OutlinedTextField(
                                    value = state.fromDate,
                                    onValueChange = onFromDateChange,
                                    label = { Text(stringResource(R.string.diag_from_label)) },
                                    singleLine = true,
                                    shape = MaterialTheme.shapes.medium,
                                    modifier = Modifier.weight(1f),
                                )
                                OutlinedTextField(
                                    value = state.toDate,
                                    onValueChange = onToDateChange,
                                    label = { Text(stringResource(R.string.diag_to_label)) },
                                    singleLine = true,
                                    shape = MaterialTheme.shapes.medium,
                                    modifier = Modifier.weight(1f),
                                )
                            }
                        }
                        FlowRow(
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Button(
                                enabled = !state.isLoading,
                                onClick = { onSearch(1) },
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Icon(Icons.Default.Search, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(Modifier.width(6.dp))
                                Text(stringResource(R.string.action_search))
                            }
                            OutlinedButton(
                                onClick = onClearFilters,
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Text(stringResource(R.string.action_clear))
                            }
                            OutlinedButton(
                                enabled = !state.isExporting,
                                onClick = onExportBundle,
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Icon(Icons.Default.Download, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(Modifier.width(6.dp))
                                Text(stringResource(R.string.diag_export_bundle))
                            }
                            OutlinedButton(
                                onClick = { showReportSheet = true },
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Icon(Icons.Default.BugReport, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(Modifier.width(6.dp))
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
                        style = MaterialTheme.typography.labelLarge.withTabularNumerals(),
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                        TextButton(
                            enabled = state.page > 1 && !state.isLoading,
                            onClick = { onSearch(state.page - 1) },
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) { Text(stringResource(R.string.action_previous)) }
                        TextButton(
                            enabled = state.hasMore && !state.isLoading,
                            onClick = { onSearch(state.page + 1) },
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) { Text(stringResource(R.string.action_next)) }
                    }
                }
            }

            if (state.entries.isEmpty() && !state.isLoading && state.listError == null) {
                item(key = "diag-empty") {
                    EmptyState(
                        illustrationRes = R.drawable.ic_empty_search,
                        title = stringResource(R.string.diag_empty),
                        message = stringResource(R.string.diag_empty_subtitle),
                    )
                }
            }

            items(state.entries, key = { it.id ?: "${it.source}-${it.occurredAt}-${it.message.hashCode()}" }) { entry ->
                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.surfaceContainerLow,
                    modifier = Modifier
                        .fillMaxWidth()
                        .clip(MaterialTheme.shapes.large)
                        .clickable { onSelectEntry(entry) },
                ) {
                    Column(
                        modifier = Modifier.padding(14.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            FlowRow(
                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                                verticalArrangement = Arrangement.spacedBy(4.dp),
                                modifier = Modifier.weight(1f),
                            ) {
                                StatusPill(
                                    text = entry.severity.orEmpty().ifBlank { "Info" },
                                    tone = diagnosticSeverityTone(entry.severity),
                                    showDot = true,
                                )
                                StatusPill(
                                    text = entry.source.orEmpty(),
                                    tone = StatusTone.NEUTRAL,
                                )
                                entry.module?.takeIf { it.isNotBlank() }?.let { mod ->
                                    StatusPill(text = mod, tone = StatusTone.INFO)
                                }
                            }
                            entry.statusCode?.let { code ->
                                Spacer(Modifier.width(8.dp))
                                Text(
                                    text = code.toString(),
                                    style = MaterialTheme.typography.labelMedium.withTabularNumerals(),
                                    fontWeight = FontWeight.Bold,
                                    color = if (code >= 400) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.onSurfaceVariant,
                                )
                            }
                        }
                        Text(
                            text = entry.message.orEmpty(),
                            style = MaterialTheme.typography.bodyMedium,
                            maxLines = 3,
                            overflow = TextOverflow.Ellipsis,
                        )
                        val timestampLabel = entry.occurredAt?.toString()?.let { iso ->
                            MuhaasibDateFormatters.friendlyDateTime(
                                isoTimestamp = iso,
                                locale = activeLocale,
                                todayLabel = todayLabel,
                                yesterdayLabel = yesterdayLabel,
                            )
                        }
                        Text(
                            text = listOfNotNull(
                                timestampLabel,
                                entry.errorCode?.takeIf { it.isNotBlank() }?.let { "code=$it" },
                                entry.correlationId?.takeIf { it.isNotBlank() }?.let { "cid=${it.take(12)}" },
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
        val sheetState = rememberGuardedModalSheetState(isBusy = false)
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

        ModalBottomSheet(
            onDismissRequest = { onSelectEntry(null) },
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
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = stringResource(R.string.diag_entry_detail_title),
                        style = MaterialTheme.typography.titleLarge,
                        fontWeight = FontWeight.Bold,
                        modifier = Modifier.weight(1f),
                    )
                    StatusPill(
                        text = entry.severity.orEmpty().ifBlank { "Info" },
                        tone = diagnosticSeverityTone(entry.severity),
                        showDot = true,
                    )
                }
                Surface(
                    shape = MaterialTheme.shapes.large,
                    color = MaterialTheme.colorScheme.surfaceContainerHighest,
                    modifier = Modifier
                        .fillMaxWidth()
                        .weight(1f, fill = false),
                ) {
                    Text(
                        text = summary,
                        style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace),
                        modifier = Modifier
                            .verticalScroll(rememberScrollState())
                            .padding(14.dp),
                    )
                }
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
                ) {
                    TextButton(onClick = { onSelectEntry(null) }) {
                        Text(stringResource(R.string.action_close))
                    }
                    Button(
                        onClick = {
                            val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
                            clipboard?.setPrimaryClip(ClipData.newPlainText("Muhaasib Diagnostic Log", formatEntryCopy(entry)))
                            Toast.makeText(context, copiedToastText, Toast.LENGTH_SHORT).show()
                        },
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Icon(Icons.Default.ContentCopy, contentDescription = null, modifier = Modifier.size(16.dp))
                        Spacer(Modifier.width(6.dp))
                        Text(stringResource(R.string.action_copy))
                    }
                }
            }
        }
    }

    if (showReportSheet) {
        SendClientReportSheet(
            isSubmitting = state.isUploadingReport,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showReportSheet = false },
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
                ) { showReportSheet = false }
            },
        )
    }
}

private fun diagnosticSeverityTone(severity: String?): StatusTone = when (severity?.lowercase()) {
    "critical", "fatal", "error" -> StatusTone.ERROR
    "warning", "warn" -> StatusTone.WARNING
    "information", "info" -> StatusTone.INFO
    else -> StatusTone.NEUTRAL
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

@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
@Composable
private fun SendClientReportSheet(
    isSubmitting: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String, String, String, String, String?) -> Unit,
) {
    var severity by remember { mutableStateOf("Error") }
    var category by remember { mutableStateOf("manual_report") }
    var module by remember { mutableStateOf("android_admin") }
    var message by remember { mutableStateOf("") }
    var errorCode by remember { mutableStateOf("") }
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
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(R.string.diag_send_report),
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
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Diagnostics / Send Report")
                }
                Text(
                    text = stringResource(R.string.diag_report_privacy_note),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    DiagnosticFiltersConfig.clientReportSeverities.forEach { sev ->
                        FilterChip(
                            selected = severity == sev,
                            onClick = { severity = sev },
                            shape = MuhaasibShapeTokens.Pill,
                            label = { Text(sev) },
                        )
                    }
                }
                OutlinedTextField(
                    value = category,
                    onValueChange = { category = it },
                    label = { Text(stringResource(R.string.diag_report_category_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = module,
                    onValueChange = { module = it },
                    label = { Text(stringResource(R.string.diag_module_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = errorCode,
                    onValueChange = { errorCode = it },
                    label = { Text(stringResource(R.string.diag_report_error_code_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = message,
                    onValueChange = { message = it },
                    label = { Text(stringResource(R.string.diag_report_message_label)) },
                    minLines = 2,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(enabled = !isSubmitting, onClick = onDismiss) {
                    Text(stringResource(R.string.action_cancel))
                }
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
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.diag_send_report))
                }
            }
        }
    }
}
