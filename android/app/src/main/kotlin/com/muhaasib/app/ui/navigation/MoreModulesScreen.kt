package com.muhaasib.app.ui.navigation

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Storefront
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.GroupedListItem
import com.muhaasib.app.ui.components.GroupedListSection
import com.muhaasib.app.ui.components.InitialsAvatar
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens

@Composable
fun MoreModulesScreen(
    session: StoredSession,
    onOpenRoute: (String) -> Unit,
    moduleBadges: Map<ModuleId, Int> = emptyMap(),
    activeBranchName: String? = null,
    error: ApiError? = null,
    onDismissError: (() -> Unit)? = null,
    modifier: Modifier = Modifier,
) {
    val groups = remember(session.isOwner, session.permissions) {
        ModuleCatalog.visibleGroups(session)
    }
    val roleLabel = stringResource(if (session.isOwner) R.string.role_owner else R.string.role_worker)

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(horizontal = 16.dp, vertical = 12.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp),
    ) {
        if (error != null) {
            item(key = "error-banner") {
                ApiErrorBanner(
                    error = error,
                    onDismiss = onDismissError,
                    screenContext = "More / Modules",
                )
            }
        }

        item(key = "hero-profile") {
            Surface(
                shape = MuhaasibShapeTokens.HeroCard,
                color = MaterialTheme.colorScheme.primaryContainer,
                contentColor = MaterialTheme.colorScheme.onPrimaryContainer,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(18.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    InitialsAvatar(
                        name = session.displayName.ifBlank { roleLabel },
                        size = 52.dp,
                    )
                    Spacer(Modifier.width(14.dp))
                    Column(
                        modifier = Modifier.weight(1f),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Text(
                                text = session.displayName.ifBlank { stringResource(R.string.more_modules_title) },
                                style = MaterialTheme.typography.titleLarge,
                                fontWeight = FontWeight.Bold,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                                modifier = Modifier.weight(1f, fill = false),
                            )
                            StatusPill(
                                text = roleLabel,
                                tone = if (session.isOwner) StatusTone.SUCCESS else StatusTone.INFO,
                            )
                        }
                        if (!activeBranchName.isNullOrBlank()) {
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(4.dp),
                            ) {
                                Icon(
                                    imageVector = Icons.Default.Storefront,
                                    contentDescription = null,
                                    modifier = Modifier.size(14.dp),
                                    tint = MaterialTheme.colorScheme.onPrimaryContainer.copy(alpha = 0.8f),
                                )
                                Text(
                                    text = activeBranchName,
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.onPrimaryContainer.copy(alpha = 0.85f),
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            }
                        } else {
                            Text(
                                text = stringResource(R.string.more_modules_title),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onPrimaryContainer.copy(alpha = 0.8f),
                            )
                        }
                    }
                }
            }
        }

        groups.forEach { (group, modules) ->
            item(key = "group-${group.name}") {
                GroupedListSection(header = stringResource(group.titleRes)) {
                    modules.forEachIndexed { index, item ->
                        val enabled = item.isAvailable
                        GroupedListItem(
                            title = stringResource(item.titleRes),
                            subtitle = stringResource(item.subtitleRes),
                            icon = item.icon,
                            iconContainerColor = if (enabled) {
                                MaterialTheme.colorScheme.secondaryContainer
                            } else {
                                MaterialTheme.colorScheme.surfaceContainerHigh
                            },
                            iconTint = if (enabled) {
                                MaterialTheme.colorScheme.onSecondaryContainer
                            } else {
                                MaterialTheme.colorScheme.onSurfaceVariant
                            },
                            index = index,
                            count = modules.size,
                            badgeCount = if (enabled) moduleBadges[item.id] ?: 0 else 0,
                            enabled = enabled,
                            onClick = {
                                val target = item.route
                                if (target != null) {
                                    onOpenRoute(target)
                                }
                            },
                        )
                    }
                }
            }
        }
    }
}
