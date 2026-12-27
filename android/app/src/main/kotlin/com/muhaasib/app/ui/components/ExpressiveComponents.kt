package com.muhaasib.app.ui.components

import androidx.annotation.DrawableRes
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.KeyboardArrowRight
import androidx.compose.material.icons.filled.CloudDone
import androidx.compose.material.icons.filled.CloudOff
import androidx.compose.material.icons.filled.CloudQueue
import androidx.compose.material.icons.filled.ErrorOutline
import androidx.compose.material3.Badge
import androidx.compose.material3.BottomSheetDefaults
import androidx.compose.material3.Button
import androidx.compose.material3.CircularWavyProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExperimentalMaterial3ExpressiveApi
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearWavyProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.SheetState
import androidx.compose.material3.SheetValue
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.role
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.muhaasib.app.data.offline.GlobalSyncBadgeState
import com.muhaasib.app.data.offline.GlobalSyncStatus
import com.muhaasib.app.ui.theme.MuhaasibMotion
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.MuhaasibThemeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal

enum class StatusTone {
    PRIMARY,
    SUCCESS,
    WARNING,
    ERROR,
    INFO,
    NEUTRAL,
}

@Composable
private fun toneColors(tone: StatusTone): Pair<Color, Color> {
    val semantic = MuhaasibThemeTokens.semanticColors
    val cs = MaterialTheme.colorScheme
    return when (tone) {
        StatusTone.PRIMARY -> cs.primaryContainer to cs.onPrimaryContainer
        StatusTone.SUCCESS -> semantic.successContainer to semantic.onSuccessContainer
        StatusTone.WARNING -> semantic.warningContainer to semantic.onWarningContainer
        StatusTone.ERROR -> cs.errorContainer to cs.onErrorContainer
        StatusTone.INFO -> semantic.infoContainer to semantic.onInfoContainer
        StatusTone.NEUTRAL -> cs.surfaceContainerHigh to cs.onSurfaceVariant
    }
}

/**
 * Semantic rounded pill replacing generic gray AssistChips for Paid/Due/Approved/Pending states.
 */
@Composable
fun StatusPill(
    text: String,
    tone: StatusTone = StatusTone.NEUTRAL,
    icon: ImageVector? = null,
    showDot: Boolean = false,
    modifier: Modifier = Modifier,
) {
    val (container, content) = toneColors(tone)
    Surface(
        shape = MuhaasibShapeTokens.Pill,
        color = container,
        contentColor = content,
        modifier = modifier,
    ) {
        Row(
            modifier = Modifier.padding(horizontal = 10.dp, vertical = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(5.dp),
        ) {
            when {
                icon != null -> Icon(
                    imageVector = icon,
                    contentDescription = null,
                    modifier = Modifier.size(14.dp),
                    tint = content,
                )
                showDot -> Box(
                    modifier = Modifier
                        .size(6.dp)
                        .clip(CircleShape)
                        .background(content),
                )
            }
            Text(
                text = text,
                style = MaterialTheme.typography.labelSmall,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
                softWrap = false,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

/**
 * Always-tabular INR currency label preventing horizontal jitter as totals update.
 */
@Composable
fun CurrencyText(
    amount: BigDecimal?,
    modifier: Modifier = Modifier,
    style: TextStyle = MaterialTheme.typography.titleMedium,
    color: Color = Color.Unspecified,
    fontWeight: FontWeight? = FontWeight.Bold,
    maxLines: Int = 1,
) {
    Text(
        text = Formatters.currency(amount),
        modifier = modifier,
        style = style.withTabularNumerals(),
        color = color,
        fontWeight = fontWeight,
        maxLines = maxLines,
        softWrap = maxLines > 1,
        overflow = TextOverflow.Ellipsis,
    )
}

/**
 * Recorder-inspired hero metric card with generous corner radius and tabular numeric readout.
 */
@Composable
fun KpiCard(
    label: String,
    value: String,
    modifier: Modifier = Modifier,
    supportingText: String? = null,
    icon: ImageVector? = null,
    tone: StatusTone = StatusTone.NEUTRAL,
    onClick: (() -> Unit)? = null,
) {
    val (container, content) = when (tone) {
        StatusTone.NEUTRAL -> MaterialTheme.colorScheme.surfaceContainerLow to MaterialTheme.colorScheme.onSurface
        else -> toneColors(tone)
    }
    val clickModifier = if (onClick != null) {
        Modifier.clickable(role = Role.Button, onClick = onClick)
    } else {
        Modifier
    }
    Surface(
        shape = MuhaasibShapeTokens.HeroCard,
        color = container,
        contentColor = content,
        modifier = modifier.then(clickModifier),
    ) {
        Column(
            modifier = Modifier.padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                if (icon != null) {
                    Icon(
                        imageVector = icon,
                        contentDescription = null,
                        modifier = Modifier.size(18.dp),
                        tint = content.copy(alpha = 0.85f),
                    )
                }
                Text(
                    text = label,
                    style = MaterialTheme.typography.labelMedium,
                    color = content.copy(alpha = 0.85f),
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            Text(
                text = value,
                style = MaterialTheme.typography.headlineSmall.withTabularNumerals(),
                fontWeight = FontWeight.Bold,
                color = content,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            if (!supportingText.isNullOrBlank()) {
                Text(
                    text = supportingText,
                    style = MaterialTheme.typography.bodySmall,
                    color = content.copy(alpha = 0.8f),
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
    }
}

/**
 * M3 Expressive grouped container stacking items with rounded outer ends and tight 2dp gaps.
 */
@Composable
fun GroupedListSection(
    modifier: Modifier = Modifier,
    header: String? = null,
    content: @Composable ColumnScope.() -> Unit,
) {
    Column(
        modifier = modifier.fillMaxWidth(),
        verticalArrangement = Arrangement.spacedBy(2.dp),
    ) {
        if (!header.isNullOrBlank()) {
            Text(
                text = header,
                style = MaterialTheme.typography.labelLarge,
                color = MaterialTheme.colorScheme.primary,
                modifier = Modifier.padding(start = 8.dp, bottom = 6.dp, top = 4.dp),
            )
        }
        content()
    }
}

/**
 * Single row inside a [GroupedListSection] using [MuhaasibShapeTokens.groupedItemShape].
 */
@Composable
fun GroupedListItem(
    title: String,
    index: Int,
    count: Int,
    modifier: Modifier = Modifier,
    subtitle: String? = null,
    icon: ImageVector? = null,
    iconContainerColor: Color = MaterialTheme.colorScheme.primaryContainer,
    iconTint: Color = MaterialTheme.colorScheme.onPrimaryContainer,
    badgeCount: Int = 0,
    trailingContent: (@Composable () -> Unit)? = null,
    showChevron: Boolean = true,
    enabled: Boolean = true,
    onClick: (() -> Unit)? = null,
) {
    val shape = MuhaasibShapeTokens.groupedItemShape(index, count)
    val containerColor = if (enabled) {
        MaterialTheme.colorScheme.surfaceContainerLow
    } else {
        MaterialTheme.colorScheme.surfaceContainerLowest.copy(alpha = 0.7f)
    }

    Surface(
        shape = shape,
        color = containerColor,
        modifier = modifier
            .fillMaxWidth()
            .clip(shape)
            .let { base ->
                if (onClick != null && enabled) {
                    base.clickable(role = Role.Button, onClick = onClick)
                } else {
                    base
                }
            },
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .heightIn(min = 60.dp)
                .padding(horizontal = 16.dp, vertical = 12.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            if (icon != null) {
                Surface(
                    shape = MaterialTheme.shapes.medium,
                    color = iconContainerColor,
                    modifier = Modifier.size(40.dp),
                ) {
                    Box(contentAlignment = Alignment.Center) {
                        Icon(
                            imageVector = icon,
                            contentDescription = null,
                            tint = iconTint,
                            modifier = Modifier.size(22.dp),
                        )
                    }
                }
                Spacer(Modifier.width(14.dp))
            }
            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = title,
                    style = MaterialTheme.typography.bodyLarge,
                    fontWeight = FontWeight.Medium,
                    color = if (enabled) {
                        MaterialTheme.colorScheme.onSurface
                    } else {
                        MaterialTheme.colorScheme.onSurfaceVariant
                    },
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
                if (!subtitle.isNullOrBlank()) {
                    Text(
                        text = subtitle,
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
            }
            Spacer(Modifier.width(8.dp))
            if (badgeCount > 0) {
                Badge {
                    Text(if (badgeCount > 99) "99+" else badgeCount.toString())
                }
                Spacer(Modifier.width(6.dp))
            }
            if (trailingContent != null) {
                trailingContent()
            } else if (showChevron && onClick != null && enabled) {
                Icon(
                    imageVector = Icons.AutoMirrored.Filled.KeyboardArrowRight,
                    contentDescription = null,
                    tint = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
    }
}

/**
 * Expressive empty state with minimal vector illustration, friendly headline, and one CTA.
 */
@Composable
fun EmptyState(
    @DrawableRes illustrationRes: Int,
    title: String,
    message: String,
    modifier: Modifier = Modifier,
    actionLabel: String? = null,
    onAction: (() -> Unit)? = null,
) {
    Column(
        modifier = modifier
            .fillMaxWidth()
            .padding(horizontal = 28.dp, vertical = 36.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Image(
            painter = painterResource(id = illustrationRes),
            contentDescription = null,
            colorFilter = ColorFilter.tint(MaterialTheme.colorScheme.primary),
            modifier = Modifier.size(88.dp),
        )
        Text(
            text = title,
            style = MaterialTheme.typography.titleMedium,
            fontWeight = FontWeight.SemiBold,
            color = MaterialTheme.colorScheme.onSurface,
            textAlign = TextAlign.Center,
        )
        Text(
            text = message,
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            textAlign = TextAlign.Center,
        )
        if (!actionLabel.isNullOrBlank() && onAction != null) {
            Spacer(Modifier.height(6.dp))
            Button(
                onClick = onAction,
                shape = MuhaasibShapeTokens.Pill,
                modifier = Modifier.heightIn(min = 48.dp),
            ) {
                Text(actionLabel)
            }
        }
    }
}

/**
 * M3 1.5.0 wavy circular loading indicator.
 */
@OptIn(ExperimentalMaterial3ExpressiveApi::class)
@Composable
fun MuhaasibLoadingIndicator(
    modifier: Modifier = Modifier,
    size: Dp = 40.dp,
) {
    CircularWavyProgressIndicator(
        modifier = modifier.size(size),
        color = MaterialTheme.colorScheme.primary,
        trackColor = MaterialTheme.colorScheme.surfaceContainerHighest,
    )
}

/**
 * M3 1.5.0 wavy linear loading indicator.
 */
@OptIn(ExperimentalMaterial3ExpressiveApi::class)
@Composable
fun MuhaasibLinearLoadingIndicator(
    modifier: Modifier = Modifier,
) {
    LinearWavyProgressIndicator(
        modifier = modifier.fillMaxWidth(),
        color = MaterialTheme.colorScheme.primary,
        trackColor = MaterialTheme.colorScheme.surfaceContainerHighest,
    )
}

/**
 * Subtle pulsing skeleton placeholder rows replacing bare centered spinners in lists.
 */
@Composable
fun SkeletonListPlaceholder(
    rowCount: Int = 5,
    modifier: Modifier = Modifier,
) {
    val transition = rememberInfiniteTransition(label = "skeleton_pulse")
    val pulse by transition.animateFloat(
        initialValue = 0.45f,
        targetValue = 0.9f,
        animationSpec = infiniteRepeatable(
            animation = tween(durationMillis = 900, easing = LinearEasing),
            repeatMode = RepeatMode.Reverse,
        ),
        label = "skeleton_alpha",
    )

    Column(
        modifier = modifier
            .fillMaxWidth()
            .padding(horizontal = 16.dp, vertical = 8.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        repeat(rowCount) {
            Surface(
                shape = MaterialTheme.shapes.medium,
                color = MaterialTheme.colorScheme.surfaceContainerHigh,
                modifier = Modifier
                    .fillMaxWidth()
                    .height(72.dp)
                    .alpha(pulse),
            ) {
                Row(
                    modifier = Modifier.padding(14.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Box(
                        modifier = Modifier
                            .size(40.dp)
                            .clip(CircleShape)
                            .background(MaterialTheme.colorScheme.surfaceContainerHighest),
                    )
                    Spacer(Modifier.width(12.dp))
                    Column(
                        modifier = Modifier.weight(1f),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Box(
                            modifier = Modifier
                                .fillMaxWidth(0.58f)
                                .height(12.dp)
                                .clip(MuhaasibShapeTokens.Pill)
                                .background(MaterialTheme.colorScheme.surfaceContainerHighest),
                        )
                        Box(
                            modifier = Modifier
                                .fillMaxWidth(0.36f)
                                .height(10.dp)
                                .clip(MuhaasibShapeTokens.Pill)
                                .background(MaterialTheme.colorScheme.surfaceContainerHighest),
                        )
                    }
                }
            }
        }
    }
}

/**
 * Compact top-bar sync indicator pill replacing always-visible full-width sync banners.
 */
@OptIn(ExperimentalMaterial3ExpressiveApi::class)
@Composable
fun CompactSyncIndicator(
    status: GlobalSyncStatus,
    contentDescriptionLabel: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val semantic = MuhaasibThemeTokens.semanticColors
    val cs = MaterialTheme.colorScheme
    val countBadge = when (status.badgeState) {
        GlobalSyncBadgeState.SYNCING -> status.syncingCount
        GlobalSyncBadgeState.PENDING_SYNC -> status.pendingCount
        GlobalSyncBadgeState.NEEDS_ATTENTION -> status.needsAttentionCount + status.failedCount
        else -> 0
    }
    val (container, content) = when (status.badgeState) {
        GlobalSyncBadgeState.NEEDS_ATTENTION -> cs.errorContainer to cs.onErrorContainer
        GlobalSyncBadgeState.OFFLINE -> semantic.warningContainer to semantic.onWarningContainer
        GlobalSyncBadgeState.SYNCING, GlobalSyncBadgeState.PENDING_SYNC -> cs.primaryContainer to cs.onPrimaryContainer
        GlobalSyncBadgeState.ONLINE, GlobalSyncBadgeState.ALL_SYNCED -> semantic.successContainer to semantic.onSuccessContainer
    }

    Box(
        modifier = modifier
            .heightIn(min = 48.dp)
            .clip(MuhaasibShapeTokens.Pill)
            .clickable(role = Role.Button, onClick = onClick)
            .clearAndSetSemantics {
                role = Role.Button
                contentDescription = contentDescriptionLabel
            }
            .padding(horizontal = 4.dp),
        contentAlignment = Alignment.Center,
    ) {
        Surface(
            shape = MuhaasibShapeTokens.Pill,
            color = container,
            contentColor = content,
        ) {
            AnimatedContent(
                targetState = status.badgeState to countBadge,
                transitionSpec = {
                    fadeIn(MuhaasibMotion.calmEffects()) togetherWith fadeOut(MuhaasibMotion.calmEffects())
                },
                label = "compact_sync_pill",
            ) { (badgeState, count) ->
                Row(
                    modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(5.dp),
                ) {
                    when (badgeState) {
                        GlobalSyncBadgeState.SYNCING -> CircularWavyProgressIndicator(
                            modifier = Modifier.size(16.dp),
                            color = content,
                            trackColor = content.copy(alpha = 0.25f),
                        )
                        GlobalSyncBadgeState.OFFLINE -> Icon(
                            imageVector = Icons.Default.CloudOff,
                            contentDescription = null,
                            modifier = Modifier.size(16.dp),
                        )
                        GlobalSyncBadgeState.NEEDS_ATTENTION -> Icon(
                            imageVector = Icons.Default.ErrorOutline,
                            contentDescription = null,
                            modifier = Modifier.size(16.dp),
                        )
                        GlobalSyncBadgeState.PENDING_SYNC -> Icon(
                            imageVector = Icons.Default.CloudQueue,
                            contentDescription = null,
                            modifier = Modifier.size(16.dp),
                        )
                        GlobalSyncBadgeState.ONLINE, GlobalSyncBadgeState.ALL_SYNCED -> Icon(
                            imageVector = Icons.Default.CloudDone,
                            contentDescription = null,
                            modifier = Modifier.size(16.dp),
                        )
                    }
                    if (count > 0) {
                        Text(
                            text = if (count > 99) "99+" else count.toString(),
                            style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                            fontWeight = FontWeight.Bold,
                            maxLines = 1,
                            softWrap = false,
                        )
                    }
                }
            }
        }
    }
}

/**
 * Modal bottom sheet state that vetoes [SheetValue.Hidden] transitions while [isBusy] is true,
 * preventing scrim taps, drags, or back presses from hiding retained drafts, errors, or retry controls.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun rememberGuardedModalSheetState(
    isBusy: Boolean,
    skipPartiallyExpanded: Boolean = true,
): SheetState {
    val currentIsBusy by rememberUpdatedState(isBusy)
    return rememberModalBottomSheetState(
        skipPartiallyExpanded = skipPartiallyExpanded,
        confirmValueChange = { targetValue ->
            !(targetValue == SheetValue.Hidden && currentIsBusy)
        },
    )
}

object MuhaasibSheetDefaults {
    @OptIn(ExperimentalMaterial3Api::class)
    @Composable
    fun windowInsets(): WindowInsets =
        BottomSheetDefaults.windowInsets.union(WindowInsets.ime.only(WindowInsetsSides.Bottom))
}

/**
 * Reusable M3 ModalBottomSheet container for filters, quick pickers, and record details.
 * Pass [scrollable] = true when [content] contains chips or form fields (leave false for LazyColumn content).
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun FilterSheet(
    title: String,
    onDismiss: () -> Unit,
    modifier: Modifier = Modifier,
    resetLabel: String? = null,
    onReset: (() -> Unit)? = null,
    applyLabel: String? = null,
    onApply: (() -> Unit)? = null,
    scrollable: Boolean = false,
    content: @Composable ColumnScope.() -> Unit,
) {
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
        modifier = modifier,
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
                    text = title,
                    style = MaterialTheme.typography.titleLarge,
                    fontWeight = FontWeight.SemiBold,
                )
                if (!resetLabel.isNullOrBlank() && onReset != null) {
                    TextButton(onClick = onReset) {
                        Text(resetLabel)
                    }
                }
            }
            if (scrollable) {
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .weight(1f, fill = false)
                        .verticalScroll(rememberScrollState()),
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                    content = content,
                )
            } else {
                content()
            }
            if (!applyLabel.isNullOrBlank() && onApply != null) {
                Spacer(Modifier.height(4.dp))
                Button(
                    onClick = {
                        onApply()
                        onDismiss()
                    },
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 48.dp),
                ) {
                    Text(applyLabel)
                }
            }
        }
    }
}

/**
 * Deterministic tinted initials avatar for customers, suppliers, and staff rows.
 */
@Composable
fun InitialsAvatar(
    name: String,
    modifier: Modifier = Modifier,
    size: Dp = 40.dp,
) {
    val initials = name.trim()
        .split(Regex("\\s+"))
        .filter { it.isNotEmpty() }
        .take(2)
        .mapNotNull { it.firstOrNull()?.uppercaseChar() }
        .joinToString("")
        .ifEmpty { "?" }

    val semantic = MuhaasibThemeTokens.semanticColors
    val cs = MaterialTheme.colorScheme
    val palette = listOf(
        cs.primaryContainer to cs.onPrimaryContainer,
        cs.secondaryContainer to cs.onSecondaryContainer,
        semantic.successContainer to semantic.onSuccessContainer,
        semantic.infoContainer to semantic.onInfoContainer,
        semantic.warningContainer to semantic.onWarningContainer,
    )
    val (bg, fg) = palette[Math.floorMod(name.hashCode(), palette.size)]

    Surface(
        shape = CircleShape,
        color = bg,
        contentColor = fg,
        modifier = modifier.size(size),
    ) {
        Box(contentAlignment = Alignment.Center) {
            Text(
                text = initials,
                style = MaterialTheme.typography.titleSmall,
                fontWeight = FontWeight.Bold,
                maxLines = 1,
            )
        }
    }
}
