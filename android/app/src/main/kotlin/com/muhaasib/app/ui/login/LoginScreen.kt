package com.muhaasib.app.ui.login

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.core.i18n.AppLocale
import com.muhaasib.app.ui.components.ApiErrorBanner

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun LoginScreen(
    state: LoginUiState,
    onServerUrlChanged: (String) -> Unit,
    onApplyServerUrl: () -> Unit,
    onEmailChanged: (String) -> Unit,
    onPasswordChanged: (String) -> Unit,
    onSignIn: () -> Unit,
    onRequestEnrollment: () -> Unit,
    activeLocale: AppLocale = AppLocale.ENGLISH,
    onSelectLocale: (AppLocale) -> Unit = {},
    cleanupError: com.muhaasib.app.core.network.ApiError? = null,
    onRetryCleanup: () -> Unit = {},
    modifier: Modifier = Modifier,
) {
    Column(
        modifier = modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
            .padding(20.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Spacer(Modifier.height(12.dp))
        Text(
            text = state.businessName ?: stringResource(R.string.login_title),
            style = MaterialTheme.typography.headlineMedium,
            fontWeight = FontWeight.Bold,
        )
        Text(
            text = stringResource(R.string.login_subtitle),
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )

        FlowRow(
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            AppLocale.entries.forEach { locale ->
                FilterChip(
                    selected = activeLocale == locale,
                    enabled = !state.isSubmitting,
                    onClick = { onSelectLocale(locale) },
                    label = { Text(locale.nativeName) },
                )
            }
        }

        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            OutlinedTextField(
                value = state.serverUrl,
                onValueChange = onServerUrlChanged,
                enabled = !state.isSubmitting,
                label = { Text(stringResource(R.string.server_url_label)) },
                singleLine = true,
                modifier = Modifier.weight(1f),
            )
            OutlinedButton(
                onClick = onApplyServerUrl,
                enabled = !state.isSubmitting,
                modifier = Modifier.padding(top = 8.dp),
            ) {
                Text(stringResource(R.string.server_url_apply))
            }
        }

        OutlinedTextField(
            value = state.email,
            onValueChange = onEmailChanged,
            label = { Text(stringResource(R.string.email_label)) },
            singleLine = true,
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email),
            modifier = Modifier.fillMaxWidth(),
        )

        OutlinedTextField(
            value = state.password,
            onValueChange = onPasswordChanged,
            label = { Text(stringResource(R.string.password_label)) },
            singleLine = true,
            visualTransformation = PasswordVisualTransformation(),
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password),
            modifier = Modifier.fillMaxWidth(),
        )

        Button(
            onClick = onSignIn,
            enabled = !state.isSubmitting,
            modifier = Modifier.fillMaxWidth(),
        ) {
            if (state.isSubmitting) {
                CircularProgressIndicator(modifier = Modifier.height(20.dp), strokeWidth = 2.dp)
            } else {
                Text(stringResource(R.string.sign_in_button))
            }
        }

        if (state.error != null) {
            ApiErrorBanner(error = state.error)
        }

        if (cleanupError != null) {
            ApiErrorBanner(error = cleanupError)
            OutlinedButton(
                onClick = onRetryCleanup,
                enabled = !state.isSubmitting,
            ) {
                Text(stringResource(R.string.retry_cleanup_button))
            }
        }

        val status = state.deviceStatusBanner
        if (!status.isNullOrBlank()) {
            Card(
                modifier = Modifier.fillMaxWidth(),
                colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer),
            ) {
                Column(
                    modifier = Modifier.padding(14.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Text(
                        text = when (status) {
                            "Pending" -> stringResource(R.string.device_pending_title)
                            "Rejected" -> stringResource(R.string.device_rejected_title)
                            "Revoked" -> stringResource(R.string.device_revoked_title)
                            else -> stringResource(R.string.enrollment_status_banner, status)
                        },
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )
                    Text(
                        text = stringResource(R.string.device_id_label, state.deviceId),
                        style = MaterialTheme.typography.bodySmall,
                    )
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        OutlinedButton(onClick = onRequestEnrollment, enabled = !state.isSubmitting) {
                            Text(stringResource(R.string.request_enrollment_button))
                        }
                        Button(onClick = onSignIn, enabled = !state.isSubmitting) {
                            Text(stringResource(R.string.retry_sign_in_button))
                        }
                    }
                }
            }
        }

        Card(
            modifier = Modifier.fillMaxWidth(),
            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
        ) {
            Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text(
                    text = stringResource(R.string.device_name_label, state.deviceFriendlyName),
                    style = MaterialTheme.typography.bodySmall,
                )
                Text(
                    text = stringResource(R.string.device_id_label, state.deviceId),
                    style = MaterialTheme.typography.bodySmall,
                )
            }
        }
    }
}
