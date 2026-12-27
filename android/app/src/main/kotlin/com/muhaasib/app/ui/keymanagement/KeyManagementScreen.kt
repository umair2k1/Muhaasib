package com.muhaasib.app.ui.keymanagement

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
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
import androidx.compose.material.icons.filled.Key
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Security
import androidx.compose.material.icons.filled.VerifiedUser
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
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
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.TenantEncryptionKeyDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.KeyManagementLimits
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
import com.muhaasib.app.ui.theme.MuhaasibThemeTokens

/**
 * Owner-only encryption key lifecycle view. Displays metadata and fingerprints only — never
 * plaintext or wrapped key material. Recovery passphrases live transiently in sheet state and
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

    val activeLocale = rememberActiveLocale()
    val todayLabel = stringResource(R.string.date_today)
    val yesterdayLabel = stringResource(R.string.date_yesterday)
    var showRotateSheet by remember { mutableStateOf(false) }
    var showConfigureSheet by remember { mutableStateOf(false) }
    var verifyTargetVersion by remember { mutableStateOf<Int?>(null) }
    var showVerifySheet by remember { mutableStateOf(false) }
    var revokeTarget by remember { mutableStateOf<TenantEncryptionKeyDto?>(null) }

    Column(modifier = modifier.fillMaxSize()) {
        if (state.isLoading || state.isSubmitting) {
            MuhaasibLinearLoadingIndicator()
        }

        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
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
                Surface(
                    shape = MuhaasibShapeTokens.HeroCard,
                    color = MaterialTheme.colorScheme.primaryContainer,
                    contentColor = MaterialTheme.colorScheme.onPrimaryContainer,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Column(
                        modifier = Modifier.padding(16.dp),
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
                                Icon(Icons.Default.Security, contentDescription = null, modifier = Modifier.size(22.dp))
                                Text(
                                    text = stringResource(R.string.keys_security_notice_title),
                                    style = MaterialTheme.typography.titleMedium,
                                    fontWeight = FontWeight.Bold,
                                )
                            }
                            IconButton(onClick = onRefresh, modifier = Modifier.size(48.dp)) {
                                Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                            }
                        }
                        Text(
                            text = stringResource(R.string.keys_security_notice_body),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onPrimaryContainer.copy(alpha = 0.85f),
                        )
                        FlowRow(
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Button(
                                enabled = !state.isSubmitting,
                                onClick = { showRotateSheet = true },
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Icon(Icons.Default.Key, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(Modifier.width(6.dp))
                                Text(stringResource(R.string.keys_action_rotate))
                            }
                            OutlinedButton(
                                enabled = !state.isSubmitting,
                                onClick = { showConfigureSheet = true },
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Text(stringResource(R.string.keys_action_configure_recovery))
                            }
                            OutlinedButton(
                                enabled = !state.isSubmitting,
                                onClick = {
                                    verifyTargetVersion = null
                                    showVerifySheet = true
                                },
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Icon(Icons.Default.VerifiedUser, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(Modifier.width(6.dp))
                                Text(stringResource(R.string.keys_action_verify_recovery))
                            }
                        }
                    }
                }
            }

            state.lastVerification?.let { ver ->
                val verified = ver.verified == true
                item(key = "keys-verification") {
                    val sem = MuhaasibThemeTokens.semanticColors
                    Surface(
                        shape = MaterialTheme.shapes.large,
                        color = if (verified) sem.successContainer else MaterialTheme.colorScheme.errorContainer,
                        contentColor = if (verified) sem.onSuccessContainer else MaterialTheme.colorScheme.onErrorContainer,
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(14.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                                Text(
                                    text = stringResource(
                                        if (verified) R.string.keys_verified_ok else R.string.keys_verified_failed,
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
                    EmptyState(
                        illustrationRes = R.drawable.ic_empty_sync_done,
                        title = stringResource(R.string.keys_empty),
                        message = stringResource(R.string.keys_empty_subtitle),
                    )
                }
            }

            itemsIndexed(state.keys, key = { _, it -> it.id ?: "v-${it.keyVersion}" }) { idx, keyInfo ->
                val isRevoked = keyInfo.status.equals("Revoked", ignoreCase = true)
                val isActive = keyInfo.status.equals("Active", ignoreCase = true)
                val isLast = idx == state.keys.lastIndex
                val dotColor = when {
                    isRevoked -> MaterialTheme.colorScheme.error
                    isActive -> MaterialTheme.colorScheme.primary
                    else -> MaterialTheme.colorScheme.outline
                }

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    Column(horizontalAlignment = Alignment.CenterHorizontally) {
                        Spacer(Modifier.height(18.dp))
                        Box(
                            modifier = Modifier
                                .size(12.dp)
                                .clip(CircleShape)
                                .background(dotColor),
                        )
                        if (!isLast) {
                            Box(
                                modifier = Modifier
                                    .width(2.dp)
                                    .height(92.dp)
                                    .background(MaterialTheme.colorScheme.outlineVariant),
                            )
                        }
                    }
                    Surface(
                        shape = MaterialTheme.shapes.large,
                        color = MaterialTheme.colorScheme.surfaceContainerLow,
                        modifier = Modifier.weight(1f),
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
                                Text(
                                    text = stringResource(R.string.keys_version_format, keyInfo.keyVersion ?: 0),
                                    style = MaterialTheme.typography.titleMedium,
                                    fontWeight = FontWeight.Bold,
                                )
                                FlowRow(
                                    horizontalArrangement = Arrangement.spacedBy(4.dp),
                                    verticalArrangement = Arrangement.spacedBy(4.dp),
                                ) {
                                    StatusPill(
                                        text = keyInfo.status.orEmpty(),
                                        tone = when {
                                            isActive -> StatusTone.SUCCESS
                                            isRevoked -> StatusTone.ERROR
                                            else -> StatusTone.NEUTRAL
                                        },
                                        showDot = true,
                                    )
                                    if (keyInfo.hasRecoveryKey == true) {
                                        StatusPill(
                                            text = stringResource(R.string.keys_recovery_ready),
                                            tone = StatusTone.INFO,
                                        )
                                    }
                                }
                            }
                            Text(
                                text = "${keyInfo.algorithm.orEmpty()} • master=${keyInfo.masterKeyId.orEmpty()}",
                                style = MaterialTheme.typography.bodySmall,
                            )
                            Surface(
                                shape = MaterialTheme.shapes.small,
                                color = MaterialTheme.colorScheme.surfaceContainer,
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                Text(
                                    text = stringResource(R.string.keys_fingerprint_format, keyInfo.keyFingerprint.orEmpty()),
                                    style = MaterialTheme.typography.labelSmall.copy(fontFamily = FontFamily.Monospace),
                                    modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
                                )
                            }
                            keyInfo.createdAt?.let { created ->
                                Text(
                                    text = stringResource(
                                        R.string.keys_created_format,
                                        MuhaasibDateFormatters.friendlyDateTime(
                                            isoTimestamp = created.toString(),
                                            locale = activeLocale,
                                            todayLabel = todayLabel,
                                            yesterdayLabel = yesterdayLabel,
                                        ).orEmpty(),
                                    ),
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
                                FlowRow(
                                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                                    verticalArrangement = Arrangement.spacedBy(4.dp),
                                ) {
                                    if (keyInfo.hasRecoveryKey == true) {
                                        OutlinedButton(
                                            onClick = {
                                                verifyTargetVersion = keyInfo.keyVersion
                                                showVerifySheet = true
                                            },
                                            shape = MuhaasibShapeTokens.Pill,
                                            modifier = Modifier.heightIn(min = 48.dp),
                                        ) {
                                            Text(stringResource(R.string.keys_action_verify_recovery))
                                        }
                                    }
                                    TextButton(
                                        enabled = !state.isSubmitting,
                                        onClick = { revokeTarget = keyInfo },
                                        modifier = Modifier.heightIn(min = 48.dp),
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
    }

    if (showRotateSheet) {
        RotateKeySheet(
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showRotateSheet = false },
            onSubmit = { passphrase, reason ->
                onRotateKey(passphrase, reason) { showRotateSheet = false }
            },
        )
    }
    if (showConfigureSheet) {
        PassphraseOnlySheet(
            title = stringResource(R.string.keys_action_configure_recovery),
            body = stringResource(R.string.keys_passphrase_hint, KeyManagementLimits.MIN_RECOVERY_PASSPHRASE_LENGTH),
            confirmLabel = stringResource(R.string.action_save),
            minLength = KeyManagementLimits.MIN_RECOVERY_PASSPHRASE_LENGTH,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showConfigureSheet = false },
            onSubmit = { passphrase -> onConfigureRecovery(passphrase) { showConfigureSheet = false } },
        )
    }
    if (showVerifySheet) {
        PassphraseOnlySheet(
            title = stringResource(R.string.keys_action_verify_recovery),
            body = stringResource(R.string.keys_verify_hint),
            confirmLabel = stringResource(R.string.action_confirm),
            minLength = 1,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showVerifySheet = false },
            onSubmit = { passphrase ->
                onVerifyRecovery(passphrase, verifyTargetVersion) { showVerifySheet = false }
            },
        )
    }
    revokeTarget?.let { target ->
        RevokeKeySheet(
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

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun RotateKeySheet(
    isSubmitting: Boolean,
    error: ApiError?,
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
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = {
            if (!isSubmitting) {
                recoveryPassphrase = ""
                onDismiss()
            }
        },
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
                text = stringResource(R.string.keys_action_rotate),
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
                    shape = MaterialTheme.shapes.medium,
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
                    shape = MaterialTheme.shapes.medium,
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
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(
                    enabled = !isSubmitting,
                    onClick = {
                        recoveryPassphrase = ""
                        onDismiss()
                    },
                ) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    enabled = !isSubmitting && passphraseOk && retryChoiceOk,
                    onClick = {
                        val pass = recoveryPassphrase.takeIf { it.isNotBlank() }
                        if (pass != null) submittedWithPassphrase = true
                        allowRetryWithoutPassphrase = false
                        recoveryPassphrase = ""
                        onSubmit(pass, reason.trim().takeIf { it.isNotEmpty() })
                    },
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) { Text(stringResource(R.string.keys_action_rotate)) }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun PassphraseOnlySheet(
    title: String,
    body: String,
    confirmLabel: String,
    minLength: Int,
    isSubmitting: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String) -> Unit,
) {
    var passphrase by remember { mutableStateOf("") }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = {
            if (!isSubmitting) {
                passphrase = ""
                onDismiss()
            }
        },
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
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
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
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(
                    enabled = !isSubmitting,
                    onClick = {
                        passphrase = ""
                        onDismiss()
                    },
                ) { Text(stringResource(R.string.action_cancel)) }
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
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) { Text(confirmLabel) }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun RevokeKeySheet(
    target: TenantEncryptionKeyDto,
    isSubmitting: Boolean,
    error: ApiError?,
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
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = {
            if (!isSubmitting) {
                replacementPassphrase = ""
                onDismiss()
            }
        },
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
                text = stringResource(R.string.keys_revoke_confirm_title, target.keyVersion ?: 0),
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
                    shape = MaterialTheme.shapes.medium,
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
                        shape = MaterialTheme.shapes.medium,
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
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(
                    enabled = !isSubmitting,
                    onClick = {
                        replacementPassphrase = ""
                        onDismiss()
                    },
                ) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    enabled = !isSubmitting && passphraseOk && retryChoiceOk,
                    onClick = {
                        val pass = replacementPassphrase.takeIf { it.isNotBlank() }
                        if (pass != null) submittedWithPassphrase = true
                        allowRetryWithoutPassphrase = false
                        replacementPassphrase = ""
                        onSubmit(reason.trim().takeIf { it.isNotEmpty() }, pass)
                    },
                    colors = ButtonDefaults.buttonColors(containerColor = MaterialTheme.colorScheme.error),
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) { Text(stringResource(R.string.keys_action_revoke)) }
            }
        }
    }
}
