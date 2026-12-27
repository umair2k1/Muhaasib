package com.muhaasib.app.ui.update

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.filled.SystemUpdate
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.core.update.AppUpdateErrorKind
import com.muhaasib.app.core.update.AppUpdatePhase
import com.muhaasib.app.core.update.AppUpdateUiState
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import java.util.Locale

internal fun formatUpdateSizeBytes(bytes: Long): String {
    if (bytes <= 0L) return "0 KB"
    val kb = bytes / 1024.0
    if (kb < 1024.0) return String.format(Locale.US, "%.0f KB", kb.coerceAtLeast(1.0))
    val mb = kb / 1024.0
    return String.format(Locale.US, "%.1f MB", mb)
}

@Composable
internal fun localizedUpdateErrorMessage(kind: AppUpdateErrorKind?): String? = when (kind) {
    AppUpdateErrorKind.DISABLED_FOR_DEBUG_BUILD -> stringResource(R.string.update_error_debug_disabled)
    AppUpdateErrorKind.OFFLINE -> stringResource(R.string.update_error_offline)
    AppUpdateErrorKind.NOT_FOUND -> stringResource(R.string.update_error_not_found)
    AppUpdateErrorKind.NETWORK -> stringResource(R.string.update_error_network)
    AppUpdateErrorKind.INVALID_MANIFEST -> stringResource(R.string.update_error_invalid_manifest)
    AppUpdateErrorKind.INSECURE_REDIRECT -> stringResource(R.string.update_error_insecure_redirect)
    AppUpdateErrorKind.CHECKSUM_MISMATCH -> stringResource(R.string.update_error_checksum_mismatch)
    AppUpdateErrorKind.SIZE_MISMATCH -> stringResource(R.string.update_error_size_mismatch)
    AppUpdateErrorKind.PACKAGE_MISMATCH -> stringResource(R.string.update_error_package_mismatch)
    AppUpdateErrorKind.DOWNLOAD_FAILED -> stringResource(R.string.update_error_download_failed)
    AppUpdateErrorKind.ACTIVE_WRITE_IN_FLIGHT -> stringResource(R.string.update_error_active_write)
    AppUpdateErrorKind.INSTALLER_UNAVAILABLE -> stringResource(R.string.update_error_installer_unavailable)
    null -> null
}

/**
 * Non-intrusive banner displayed when a newer signed Muhaasib APK is available.
 * Never auto-opens a blocking dialog or interrupts an active POS checkout.
 */
@Composable
fun AppUpdateBanner(
    state: AppUpdateUiState,
    onOpenSheet: () -> Unit,
    onDismiss: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val manifest = state.availableManifest ?: return
    val subtitle = when (state.phase) {
        AppUpdatePhase.DOWNLOADING -> stringResource(
            R.string.update_downloading_progress,
            (state.downloadFraction * 100f).toInt(),
            formatUpdateSizeBytes(state.bytesDownloaded),
            formatUpdateSizeBytes(state.totalBytes),
        )
        AppUpdatePhase.READY_TO_INSTALL -> stringResource(R.string.update_ready_short)
        else -> stringResource(
            R.string.update_banner_subtitle,
            manifest.versionName,
            formatUpdateSizeBytes(manifest.sizeBytes),
        )
    }

    Surface(
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.secondaryContainer,
        contentColor = MaterialTheme.colorScheme.onSecondaryContainer,
        modifier = modifier
            .fillMaxWidth()
            .padding(horizontal = 12.dp, vertical = 4.dp),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 14.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Icon(
                imageVector = Icons.Default.SystemUpdate,
                contentDescription = null,
                modifier = Modifier.size(22.dp),
            )
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = stringResource(R.string.update_banner_title),
                    style = MaterialTheme.typography.titleSmall,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Text(
                    text = subtitle,
                    style = MaterialTheme.typography.bodySmall,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            if (state.phase != AppUpdatePhase.DOWNLOADING) {
                TextButton(onClick = onDismiss) {
                    Text(stringResource(R.string.update_action_later))
                }
            }
            Button(
                onClick = onOpenSheet,
                shape = MuhaasibShapeTokens.Pill,
                modifier = Modifier.heightIn(min = 40.dp),
            ) {
                Text(
                    text = when (state.phase) {
                        AppUpdatePhase.READY_TO_INSTALL -> stringResource(R.string.update_action_install)
                        AppUpdatePhase.DOWNLOADING -> stringResource(R.string.update_action_view)
                        else -> stringResource(R.string.update_action_now)
                    },
                )
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun AppUpdateBottomSheet(
    state: AppUpdateUiState,
    onStartDownload: () -> Unit,
    onCancelDownload: () -> Unit,
    onInstallNow: () -> Unit,
    onLater: () -> Unit,
    onDismiss: () -> Unit,
) {
    val manifest = state.availableManifest ?: return
    val isDownloading = state.phase == AppUpdatePhase.DOWNLOADING
    val sheetState = rememberGuardedModalSheetState(isBusy = isDownloading)

    ModalBottomSheet(
        onDismissRequest = { if (!isDownloading) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Icon(
                    imageVector = Icons.Default.SystemUpdate,
                    contentDescription = null,
                    tint = MaterialTheme.colorScheme.primary,
                )
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = stringResource(R.string.update_sheet_title),
                        style = MaterialTheme.typography.titleLarge,
                        fontWeight = FontWeight.Bold,
                    )
                    Text(
                        text = stringResource(
                            R.string.update_version_transition,
                            "${state.currentVersionName} (${state.currentVersionCode})",
                            "${manifest.versionName} (${manifest.versionCode})",
                        ),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }

            if (state.isBelowMinSupportedVersion) {
                StatusPill(
                    text = stringResource(R.string.update_min_supported_badge),
                    tone = StatusTone.WARNING,
                    showDot = true,
                )
            }

            Surface(
                shape = MaterialTheme.shapes.medium,
                color = MaterialTheme.colorScheme.surfaceContainerHigh,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(
                    modifier = Modifier.padding(14.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    Text(
                        text = stringResource(R.string.update_size_label, formatUpdateSizeBytes(manifest.sizeBytes)),
                        style = MaterialTheme.typography.labelLarge,
                        fontWeight = FontWeight.SemiBold,
                    )
                    if (manifest.releaseNotes.isNotBlank()) {
                        Text(
                            text = manifest.releaseNotes,
                            style = MaterialTheme.typography.bodyMedium,
                        )
                    }
                    Text(
                        text = stringResource(R.string.update_in_place_reassurance),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }

            if (isDownloading) {
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    LinearProgressIndicator(
                        progress = { state.downloadFraction },
                        modifier = Modifier.fillMaxWidth(),
                    )
                    Text(
                        text = stringResource(
                            R.string.update_downloading_progress,
                            (state.downloadFraction * 100f).toInt(),
                            formatUpdateSizeBytes(state.bytesDownloaded),
                            formatUpdateSizeBytes(state.totalBytes),
                        ),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }

            if (state.needsInstallPermission) {
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = MaterialTheme.colorScheme.tertiaryContainer,
                    contentColor = MaterialTheme.colorScheme.onTertiaryContainer,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text(
                        text = stringResource(R.string.update_permission_hint),
                        style = MaterialTheme.typography.bodySmall,
                        modifier = Modifier.padding(12.dp),
                    )
                }
            }

            val errorText = localizedUpdateErrorMessage(state.errorKind)
            if (errorText != null) {
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = MaterialTheme.colorScheme.errorContainer,
                    contentColor = MaterialTheme.colorScheme.onErrorContainer,
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Text(
                        text = errorText,
                        style = MaterialTheme.typography.bodySmall,
                        modifier = Modifier.padding(12.dp),
                    )
                }
            }

            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                if (isDownloading) {
                    OutlinedButton(
                        onClick = onCancelDownload,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.action_cancel))
                    }
                } else {
                    TextButton(
                        onClick = onLater,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Text(stringResource(R.string.update_action_later))
                    }
                    when (state.phase) {
                        AppUpdatePhase.READY_TO_INSTALL -> {
                            Button(
                                onClick = onInstallNow,
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Text(stringResource(R.string.update_action_install))
                            }
                        }
                        else -> {
                            Button(
                                onClick = onStartDownload,
                                enabled = state.phase != AppUpdatePhase.CHECKING,
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Icon(Icons.Default.Download, contentDescription = null, modifier = Modifier.size(18.dp))
                                Spacer(Modifier.width(6.dp))
                                Text(
                                    text = if (state.phase == AppUpdatePhase.ERROR) {
                                        stringResource(R.string.action_retry)
                                    } else {
                                        stringResource(R.string.update_action_now)
                                    },
                                )
                            }
                        }
                    }
                }
            }
        }
    }
}
