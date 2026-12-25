package com.muhaasib.app.ui.keymanagement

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
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Key
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Security
import androidx.compose.material.icons.filled.VerifiedUser
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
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
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.TenantEncryptionKeyDto
import com.muhaasib.app.data.repository.KeyManagementLimits
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.OwnerOnlyAccessCard

/**
 * Owner-only encryption key lifecycle view. Displays metadata and fingerprints only — never
 * plaintext or wrapped key material. Recovery passphrases live transiently in dialog state and
 * are cleared immediately upon submit or dismissal.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun KeyManagementScreen(
    state: KeyManagementUiState,
    onRefresh: () -> Unit,
    onRotateKey: (String?, String?, () -> Unit) -> Unit,
    onConfigureRecovery: (String, () -> Unit) -> Unit,
    onVerifyRecovery: (String, Int?, () -> Unit) -> Unit,
    onRevokeKey: (Int, String?, String?, () -> Unit) -> Unit,
    onDismissVerification: () -> Unit,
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

    var showRotateDialog by remember { mutableStateOf(false) }
    var showConfigureDialog by remember { mutableStateOf(false) }
    var verifyTargetVersion by remember { mutableStateOf<Int?>(null) }
    var showVerifyDialog by remember { mutableStateOf(false) }
    var revokeTarget by remember { mutableStateOf<TenantEncryptionKeyDto?>(null) }

    Column(modifier = modifier.fillMaxSize()) {
        if (state.isLoading || state.isSubmitting) {
            LinearProgressIndicator(modifier = Modifier.fillMaxWidth())
        }

        LazyColumn(
            modifier = Modifier
                .fillMaxSize()
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            if (state.actionError != null) {
                item(key = "keys-action-err") {
                    ApiErrorBanner(
                        error = state.actionError,
                        onDismiss = onDismissActionError,
                        screenContext = "Key Management",
                    )
                }
            }
            if (state.listError != null) {
                item(key = "keys-list-err") {
                    ApiErrorBanner(
                        error = state.listError,
                        onDismiss = onDismissListError,
                        actionLabel = stringResource(R.string.action_retry),
                        onAction = onRefresh,
                        screenContext = "Key Management / List",
                    )
                }
            }

            item(key = "keys-security-note") {
                Card(
                    modifier = Modifier.fillMaxWidth(),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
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
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                                modifier = Modifier.weight(1f),
                            ) {
                                Icon(Icons.Default.Security, contentDescription = null, modifier = Modifier.size(20.dp))
                                Text(
                                    text = stringResource(R.string.keys_security_notice_title),
                                    style = MaterialTheme.typography.titleSmall,
                                    fontWeight = FontWeight.Bold,
                                )
                            }
                            IconButton(onClick = onRefresh) {
                                Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                            }
                        }
                        Text(
                            text = stringResource(R.string.keys_security_notice_body),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            Button(enabled = !state.isSubmitting, onClick = { showRotateDialog = true }) {
                                Icon(Icons.Default.Key, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(Modifier.width(4.dp))
                                Text(stringResource(R.string.keys_action_rotate))
                            }
                            OutlinedButton(enabled = !state.isSubmitting, onClick = { showConfigureDialog = true }) {
                                Text(stringResource(R.string.keys_action_configure_recovery))
                            }
                            OutlinedButton(
                                enabled = !state.isSubmitting,
                                onClick = {
                                    verifyTargetVersion = null
                                    showVerifyDialog = true
                                },
                            ) {
                                Icon(Icons.Default.VerifiedUser, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(Modifier.width(4.dp))
                                Text(stringResource(R.string.keys_action_verify_recovery))
                            }
                        }
                    }
                }
            }

            state.lastVerification?.let { ver ->
                item(key = "keys-verification") {
                    Card(
                        modifier = Modifier.fillMaxWidth(),
                        colors = CardDefaults.cardColors(
                            containerColor = if (ver.verified == true) {
                                MaterialTheme.colorScheme.primaryContainer
                            } else {
                                MaterialTheme.colorScheme.errorContainer
                            },
                        ),
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(12.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(
                                    text = stringResource(
                                        if (ver.verified == true) R.string.keys_verified_ok else R.string.keys_verified_failed,
                                        ver.keyVersion ?: 0,
                                    ),
                                    style = MaterialTheme.typography.titleSmall,
                                    fontWeight = FontWeight.Bold,
                                )
                                Text(
                                    text = ver.keyFingerprint.orEmpty(),
                                    style = MaterialTheme.typography.labelSmall.copy(fontFamily = FontFamily.Monospace),
                                )
                            }
                            TextButton(onClick = onDismissVerification) { Text(stringResource(R.string.action_close)) }
                        }
                    }
                }
            }

            if (state.keys.isEmpty() && !state.isLoading && state.listError == null) {
                item(key = "keys-empty") {
                    Text(
                        text = stringResource(R.string.keys_empty),
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }

            items(state.keys, key = { it.id ?: "v-${it.keyVersion}" }) { keyInfo ->
                val isRevoked = keyInfo.status.equals("Revoked", ignoreCase = true)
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
                                text = stringResource(R.string.keys_version_format, keyInfo.keyVersion ?: 0),
                                style = MaterialTheme.typography.titleSmall,
                                fontWeight = FontWeight.Bold,
                            )
                            FlowRow(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                                AssistChip(onClick = {}, label = { Text(keyInfo.status.orEmpty()) })
                                if (keyInfo.hasRecoveryKey == true) {
                                    AssistChip(onClick = {}, label = { Text(stringResource(R.string.keys_recovery_ready)) })
                                }
                            }
                        }
                        Text(
                            text = "${keyInfo.algorithm.orEmpty()} • master=${keyInfo.masterKeyId.orEmpty()}",
                            style = MaterialTheme.typography.bodySmall,
                        )
                        Text(
                            text = stringResource(R.string.keys_fingerprint_format, keyInfo.keyFingerprint.orEmpty()),
                            style = MaterialTheme.typography.labelSmall.copy(fontFamily = FontFamily.Monospace),
                        )
                        keyInfo.createdAt?.let {
                            Text(
                                text = stringResource(R.string.keys_created_format, it.toString()),
                                style = MaterialTheme.typography.labelSmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                            )
                        }
                        keyInfo.revocationReason?.takeIf { it.isNotBlank() }?.let { reason ->
                            Text(
                                text = stringResource(R.string.keys_revoked_reason_format, reason),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.error,
                            )
                        }
                        if (!isRevoked) {
                            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                if (keyInfo.hasRecoveryKey == true) {
                                    OutlinedButton(
                                        onClick = {
                                            verifyTargetVersion = keyInfo.keyVersion
                                            showVerifyDialog = true
                                        },
                                    ) {
                                        Text(stringResource(R.string.keys_action_verify_recovery))
                                    }
                                }
                                TextButton(
                                    enabled = !state.isSubmitting,
                                    onClick = { revokeTarget = keyInfo },
                                ) {
                                    Text(
                                        stringResource(R.string.keys_action_revoke),
                                        color = MaterialTheme.colorScheme.error,
                                    )
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    if (showRotateDialog) {
        RotateKeyDialog(
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showRotateDialog = false },
            onSubmit = { passphrase, reason ->
                onRotateKey(passphrase, reason) { showRotateDialog = false }
            },
        )
    }
    if (showConfigureDialog) {
        PassphraseOnlyDialog(
            title = stringResource(R.string.keys_action_configure_recovery),
            body = stringResource(R.string.keys_passphrase_hint, KeyManagementLimits.MIN_RECOVERY_PASSPHRASE_LENGTH),
            confirmLabel = stringResource(R.string.action_save),
            minLength = KeyManagementLimits.MIN_RECOVERY_PASSPHRASE_LENGTH,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showConfigureDialog = false },
            onSubmit = { passphrase -> onConfigureRecovery(passphrase) { showConfigureDialog = false } },
        )
    }
    if (showVerifyDialog) {
        PassphraseOnlyDialog(
            title = stringResource(R.string.keys_action_verify_recovery),
            body = stringResource(R.string.keys_verify_hint),
            confirmLabel = stringResource(R.string.action_confirm),
            minLength = 1,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showVerifyDialog = false },
            onSubmit = { passphrase ->
                onVerifyRecovery(passphrase, verifyTargetVersion) { showVerifyDialog = false }
            },
        )
    }
    revokeTarget?.let { target ->
        RevokeKeyDialog(
            target = target,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { revokeTarget = null },
            onSubmit = { reason, replacementPass ->
                onRevokeKey(target.keyVersion ?: 0, reason, replacementPass) { revokeTarget = null }
            },
        )
    }
}

@Composable
private fun RotateKeyDialog(
    isSubmitting: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String?, String?) -> Unit,
) {
    var recoveryPassphrase by remember { mutableStateOf("") }
    var reason by remember { mutableStateOf("") }
    var submittedWithPassphrase by remember { mutableStateOf(false) }
    var allowRetryWithoutPassphrase by remember { mutableStateOf(false) }

    val passphraseOk = recoveryPassphrase.isEmpty() ||
        recoveryPassphrase.length >= KeyManagementLimits.MIN_RECOVERY_PASSPHRASE_LENGTH
    val retryChoiceOk = !submittedWithPassphrase ||
        recoveryPassphrase.isNotBlank() ||
        allowRetryWithoutPassphrase

    AlertDialog(
        onDismissRequest = {
            if (!isSubmitting) {
                recoveryPassphrase = ""
                onDismiss()
            }
        },
        title = { Text(stringResource(R.string.keys_action_rotate)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Key Management / Rotate")
                }
                Text(
                    text = stringResource(R.string.keys_rotate_body, KeyManagementLimits.MIN_RECOVERY_PASSPHRASE_LENGTH),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                OutlinedTextField(
                    value = reason,
                    onValueChange = { reason = it },
                    label = { Text(stringResource(R.string.keys_reason_optional_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = recoveryPassphrase,
                    onValueChange = {
                        recoveryPassphrase = it
                        if (it.isNotBlank()) allowRetryWithoutPassphrase = false
                    },
                    label = { Text(stringResource(R.string.keys_recovery_passphrase_optional_label)) },
                    singleLine = true,
                    visualTransformation = PasswordVisualTransformation(),
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password),
                    modifier = Modifier.fillMaxWidth(),
                )
                if (submittedWithPassphrase && recoveryPassphrase.isBlank()) {
                    Text(
                        text = stringResource(R.string.keys_retry_passphrase_warning),
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.error,
                    )
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Checkbox(
                            checked = allowRetryWithoutPassphrase,
                            onCheckedChange = { allowRetryWithoutPassphrase = it },
                        )
                        Text(
                            text = stringResource(R.string.keys_retry_without_passphrase_confirm),
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                }
            }
        },
        confirmButton = {
            Button(
                enabled = !isSubmitting && passphraseOk && retryChoiceOk,
                onClick = {
                    val pass = recoveryPassphrase.takeIf { it.isNotBlank() }
                    if (pass != null) submittedWithPassphrase = true
                    allowRetryWithoutPassphrase = false
                    recoveryPassphrase = ""
                    onSubmit(pass, reason.trim().takeIf { it.isNotEmpty() })
                },
            ) { Text(stringResource(R.string.keys_action_rotate)) }
        },
        dismissButton = {
            TextButton(
                enabled = !isSubmitting,
                onClick = {
                    recoveryPassphrase = ""
                    onDismiss()
                },
            ) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun PassphraseOnlyDialog(
    title: String,
    body: String,
    confirmLabel: String,
    minLength: Int,
    isSubmitting: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String) -> Unit,
) {
    var passphrase by remember { mutableStateOf("") }

    AlertDialog(
        onDismissRequest = {
            if (!isSubmitting) {
                passphrase = ""
                onDismiss()
            }
        },
        title = { Text(title) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Key Management / Passphrase")
                }
                Text(body, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                OutlinedTextField(
                    value = passphrase,
                    onValueChange = { passphrase = it },
                    label = { Text(stringResource(R.string.keys_recovery_passphrase_label)) },
                    singleLine = true,
                    visualTransformation = PasswordVisualTransformation(),
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password),
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                enabled = !isSubmitting &&
                    passphrase.isNotBlank() &&
                    passphrase.length >= minLength &&
                    passphrase.length <= KeyManagementLimits.MAX_RECOVERY_PASSPHRASE_LENGTH,
                onClick = {
                    val value = passphrase
                    passphrase = ""
                    onSubmit(value)
                },
            ) { Text(confirmLabel) }
        },
        dismissButton = {
            TextButton(
                enabled = !isSubmitting,
                onClick = {
                    passphrase = ""
                    onDismiss()
                },
            ) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun RevokeKeyDialog(
    target: TenantEncryptionKeyDto,
    isSubmitting: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String?, String?) -> Unit,
) {
    val isActive = target.status.equals("Active", ignoreCase = true)
    var reason by remember { mutableStateOf("") }
    var replacementPassphrase by remember { mutableStateOf("") }
    var submittedWithPassphrase by remember { mutableStateOf(false) }
    var allowRetryWithoutPassphrase by remember { mutableStateOf(false) }

    val passphraseOk = replacementPassphrase.isEmpty() ||
        replacementPassphrase.length >= KeyManagementLimits.MIN_RECOVERY_PASSPHRASE_LENGTH
    val retryChoiceOk = !isActive ||
        !submittedWithPassphrase ||
        replacementPassphrase.isNotBlank() ||
        allowRetryWithoutPassphrase

    AlertDialog(
        onDismissRequest = {
            if (!isSubmitting) {
                replacementPassphrase = ""
                onDismiss()
            }
        },
        title = { Text(stringResource(R.string.keys_revoke_confirm_title, target.keyVersion ?: 0)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Key Management / Revoke")
                }
                Text(
                    text = stringResource(
                        if (isActive) R.string.keys_revoke_active_warning else R.string.keys_revoke_warning,
                    ),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.error,
                )
                OutlinedTextField(
                    value = reason,
                    onValueChange = { reason = it },
                    label = { Text(stringResource(R.string.keys_reason_optional_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (isActive) {
                    OutlinedTextField(
                        value = replacementPassphrase,
                        onValueChange = {
                            replacementPassphrase = it
                            if (it.isNotBlank()) allowRetryWithoutPassphrase = false
                        },
                        label = { Text(stringResource(R.string.keys_replacement_passphrase_label)) },
                        singleLine = true,
                        visualTransformation = PasswordVisualTransformation(),
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password),
                        modifier = Modifier.fillMaxWidth(),
                    )
                    if (submittedWithPassphrase && replacementPassphrase.isBlank()) {
                        Text(
                            text = stringResource(R.string.keys_retry_passphrase_warning),
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.error,
                        )
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Checkbox(
                                checked = allowRetryWithoutPassphrase,
                                onCheckedChange = { allowRetryWithoutPassphrase = it },
                            )
                            Text(
                                text = stringResource(R.string.keys_retry_without_passphrase_confirm),
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                    }
                }
            }
        },
        confirmButton = {
            Button(
                enabled = !isSubmitting && passphraseOk && retryChoiceOk,
                onClick = {
                    val pass = replacementPassphrase.takeIf { it.isNotBlank() }
                    if (pass != null) submittedWithPassphrase = true
                    allowRetryWithoutPassphrase = false
                    replacementPassphrase = ""
                    onSubmit(reason.trim().takeIf { it.isNotEmpty() }, pass)
                },
            ) { Text(stringResource(R.string.keys_action_revoke)) }
        },
        dismissButton = {
            TextButton(
                enabled = !isSubmitting,
                onClick = {
                    replacementPassphrase = ""
                    onDismiss()
                },
            ) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}
