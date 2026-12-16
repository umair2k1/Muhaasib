package com.muhaasib.app.ui.settings

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.DeviceDto
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.StatusChip

@Composable
fun SettingsAndDevicesScreen(
    state: SettingsUiState,
    onSwitchBranch: (String) -> Unit,
    onLoadDevices: () -> Unit,
    onApproveDevice: (DeviceDto) -> Unit,
    onRejectDevice: (DeviceDto) -> Unit,
    onRevokeDevice: (DeviceDto) -> Unit,
    onSignOut: () -> Unit,
    onDismissError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val session = state.session

    LazyColumn(
        modifier = modifier
            .fillMaxSize()
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        if (state.error != null) {
            item {
                ApiErrorBanner(error = state.error, onDismiss = onDismissError)
            }
        }

        item {
            Card(modifier = Modifier.fillMaxWidth()) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Text(stringResource(R.string.settings_account_section), fontWeight = FontWeight.Bold)
                    if (session != null) {
                        val roleLabel = if (session.isOwner) stringResource(R.string.role_owner) else stringResource(R.string.role_worker)
                        Text("${session.displayName} ($roleLabel)")
                        Text(stringResource(R.string.device_id_label, session.deviceId), style = MaterialTheme.typography.bodySmall)
                    }
                }
            }
        }

        item {
            Card(modifier = Modifier.fillMaxWidth()) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text(stringResource(R.string.settings_switch_location), fontWeight = FontWeight.Bold)
                    state.branches.forEach { branch ->
                        FilterChip(
                            selected = branch.id == session?.activeBranchId,
                            onClick = { onSwitchBranch(branch.id) },
                            label = { Text("${branch.name} (${branch.code} • ${branch.locationType})") },
                        )
                    }
                }
            }
        }

        val enc = state.encryptionStatus
        if (enc != null) {
            item {
                Card(
                    modifier = Modifier.fillMaxWidth(),
                    colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
                ) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(stringResource(R.string.settings_security_section), fontWeight = FontWeight.Bold)
                        Text(
                            text = stringResource(R.string.settings_key_protection, enc.protectionLevel.name),
                            style = MaterialTheme.typography.bodySmall,
                        )
                        val yes = stringResource(R.string.yes_label)
                        val no = stringResource(R.string.no_label)
                        Text(
                            text = stringResource(
                                R.string.settings_dek_status,
                                if (enc.databaseDekWrapped) yes else no,
                                if (enc.localBackupDekWrapped) yes else no,
                            ),
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                }
            }
        }

        item {
            Card(modifier = Modifier.fillMaxWidth()) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text(stringResource(R.string.settings_devices_section), fontWeight = FontWeight.Bold)
                        OutlinedButton(onClick = onLoadDevices, enabled = !state.isLoadingDevices) {
                            Text(stringResource(R.string.settings_devices_load))
                        }
                    }
                    Text(
                        text = stringResource(R.string.settings_devices_retention_caveat),
                        style = MaterialTheme.typography.bodySmall,
                    )
                    if (session?.isOwner != true) {
                        Text(
                            text = stringResource(R.string.devices_owner_only_hint),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            }
        }

        if (state.devices.isEmpty() && session?.isOwner == true) {
            item {
                Text(stringResource(R.string.devices_none_found), style = MaterialTheme.typography.bodySmall)
            }
        } else {
            items(state.devices, key = { it.id ?: it.deviceId.orEmpty() }) { device ->
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(device.friendlyName ?: device.deviceId.orEmpty(), fontWeight = FontWeight.SemiBold)
                                Text("${device.platform.orEmpty()} • ${device.deviceId.orEmpty()}", style = MaterialTheme.typography.bodySmall)
                            }
                            StatusChip(text = device.status.orEmpty())
                        }
                        if (session?.isOwner == true) {
                            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                if (device.status == "Pending") {
                                    Button(
                                        onClick = { onApproveDevice(device) },
                                        enabled = !state.isLoadingDevices,
                                    ) {
                                        Text(stringResource(R.string.device_approve))
                                    }
                                    OutlinedButton(
                                        onClick = { onRejectDevice(device) },
                                        enabled = !state.isLoadingDevices,
                                    ) {
                                        Text(stringResource(R.string.device_reject))
                                    }
                                }
                                if (device.status == "Approved" && device.deviceId != session.deviceId) {
                                    OutlinedButton(
                                        onClick = { onRevokeDevice(device) },
                                        enabled = !state.isLoadingDevices,
                                        colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.error),
                                    ) {
                                        Text(stringResource(R.string.device_revoke))
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        item {
            Button(
                onClick = onSignOut,
                colors = ButtonDefaults.buttonColors(containerColor = MaterialTheme.colorScheme.error),
                modifier = Modifier.fillMaxWidth(),
            ) {
                Text(stringResource(R.string.sign_out_button))
            }
        }
    }
}
