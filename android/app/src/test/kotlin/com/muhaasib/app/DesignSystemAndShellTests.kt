package com.muhaasib.app.ui.theme

import android.content.ClipboardManager
import android.content.Context
import androidx.compose.foundation.layout.Column
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.MaterialTheme
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.InMemoryKeyValueVault
import com.muhaasib.app.R
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.theme.ThemePreferences
import com.muhaasib.app.data.offline.GlobalSyncBadgeState
import com.muhaasib.app.data.offline.GlobalSyncStatus
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.CompactSyncIndicator
import com.muhaasib.app.ui.components.CurrencyText
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.GroupedListItem
import com.muhaasib.app.ui.components.GroupedListSection
import com.muhaasib.app.ui.components.InitialsAvatar
import com.muhaasib.app.ui.components.KpiCard
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.RootFabController
import com.muhaasib.app.ui.components.RootFabSpec
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.isSchemaMismatchError
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.io.File
import java.math.BigDecimal
import java.time.LocalDate
import java.time.ZoneOffset
import java.util.Locale
import javax.xml.parsers.DocumentBuilderFactory
import kotlin.math.max
import kotlin.math.min

@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class DesignSystemAndShellTests {

    @get:Rule
    val composeRule = createComposeRule()

    @Test
    fun themePreferences_persistsModeAndDynamicColorAcrossReload() {
        val vault = InMemoryKeyValueVault()
        val prefs = ThemePreferences(vault)

        assertEquals(ThemeMode.SYSTEM, prefs.state.value.themeMode)
        assertFalse(prefs.state.value.dynamicColor)

        assertTrue(prefs.setThemeMode(ThemeMode.DARK))
        assertTrue(prefs.setDynamicColor(true))
        assertEquals(ThemeMode.DARK, prefs.state.value.themeMode)
        assertTrue(prefs.state.value.dynamicColor)

        val reloaded = ThemePreferences(vault)
        assertEquals(ThemeMode.DARK, reloaded.state.value.themeMode)
        assertTrue(reloaded.state.value.dynamicColor)
        assertEquals(ThemeMode.SYSTEM, ThemeMode.fromStorageKey("invalid"))
        assertEquals(ThemeMode.LIGHT, ThemeMode.fromStorageKey("LIGHT"))

        // Failed vault writes must return false and leave the in-memory state unchanged.
        vault.failWrites = true
        assertFalse(reloaded.setThemeMode(ThemeMode.LIGHT))
        assertFalse(reloaded.setDynamicColor(false))
        assertEquals(ThemeMode.DARK, reloaded.state.value.themeMode)
        assertTrue(reloaded.state.value.dynamicColor)
    }

    @Test
    fun wcagContrast_lightAndDarkSchemesMeetMinimumAA() {
        val minRatio = 4.5
        fun contrastRatio(fg: Color, bg: Color): Double {
            val l1 = fg.luminance().toDouble()
            val l2 = bg.luminance().toDouble()
            return (max(l1, l2) + 0.05) / (min(l1, l2) + 0.05)
        }

        listOf(
            "light" to (MuhaasibLightColorScheme to MuhaasibLightSemanticColors),
            "dark" to (MuhaasibDarkColorScheme to MuhaasibDarkSemanticColors),
        ).forEach { (label, pair) ->
            val (cs, sem) = pair
            val pairs = listOf(
                "onPrimary/primary" to (cs.onPrimary to cs.primary),
                "onPrimaryContainer/primaryContainer" to (cs.onPrimaryContainer to cs.primaryContainer),
                "onSecondary/secondary" to (cs.onSecondary to cs.secondary),
                "onSecondaryContainer/secondaryContainer" to (cs.onSecondaryContainer to cs.secondaryContainer),
                "onBackground/background" to (cs.onBackground to cs.background),
                "onSurface/surface" to (cs.onSurface to cs.surface),
                "onSurfaceVariant/surfaceContainerLow" to (cs.onSurfaceVariant to cs.surfaceContainerLow),
                "onError/error" to (cs.onError to cs.error),
                "onErrorContainer/errorContainer" to (cs.onErrorContainer to cs.errorContainer),
                "onSuccess/success" to (sem.onSuccess to sem.success),
                "onSuccessContainer/successContainer" to (sem.onSuccessContainer to sem.successContainer),
                "onWarning/warning" to (sem.onWarning to sem.warning),
                "onWarningContainer/warningContainer" to (sem.onWarningContainer to sem.warningContainer),
                "onInfo/info" to (sem.onInfo to sem.info),
                "onInfoContainer/infoContainer" to (sem.onInfoContainer to sem.infoContainer),
            )
            pairs.forEach { (name, colors) ->
                val ratio = contrastRatio(colors.first, colors.second)
                assertTrue(
                    "Contrast ratio too low in $label theme for $name: $ratio (< $minRatio)",
                    ratio >= minRatio,
                )
            }
        }
    }

    @Test
    fun dateFormatters_produceHumanFriendlyLabelsAndRanges() {
        val today = LocalDate.of(2026, 12, 26)
        val en = Locale.forLanguageTag("en-IN")

        assertEquals("Today", MuhaasibDateFormatters.friendlyDate("2026-12-26", locale = en, today = today))
        assertEquals("Yesterday", MuhaasibDateFormatters.friendlyDate("2026-12-25", locale = en, today = today))
        assertEquals("14 Dec", MuhaasibDateFormatters.friendlyDate("2026-12-14", locale = en, today = today))
        assertEquals("14 Dec 2025", MuhaasibDateFormatters.friendlyDate("2025-12-14", locale = en, today = today))
        assertEquals("Dec 2026", MuhaasibDateFormatters.friendlyDateRange("2026-12-01", "2026-12-31", locale = en))
        assertEquals("1 Dec – 26 Dec 2026", MuhaasibDateFormatters.friendlyDateRange("2026-12-01", "2026-12-26", locale = en))
        assertEquals(
            "Today, 2:14 PM".lowercase(en).replace("\u202f", " "),
            MuhaasibDateFormatters.friendlyDateTime(
                isoTimestamp = "2026-12-26T14:14:00Z",
                locale = Locale.US,
                zoneId = ZoneOffset.UTC,
                today = today,
            ).lowercase(en).replace("\u202f", " "),
        )
    }

    @Test
    fun schemaMismatchDetection_andCollapsibleErrorBanner_hideRawTraceAndCopyMarkdown() {
        val schemaError = ApiError(
            code = "client_error",
            message = "Unexpected JSON token at offset 412: Expected int at path $.items[0].stockQty: 9.000",
            correlationId = "corr-99",
            exceptionSummary = "JsonDecodingException: Illegal input at offset 412",
            requestMethod = "GET",
            requestPath = "/api/inventory",
        )
        assertTrue(isSchemaMismatchError(schemaError))
        assertFalse(
            isSchemaMismatchError(
                ApiError(code = "validation_error", message = "Customer name is required."),
            ),
        )

        val context: Context = ApplicationProvider.getApplicationContext()
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.DARK) {
                ApiErrorBanner(error = schemaError, screenContext = "Inventory")
            }
        }

        // Friendly copy visible; raw parser offset hidden until expanded.
        composeRule.onNodeWithText(context.getString(R.string.error_friendly_schema_mismatch)).assertIsDisplayed()
        composeRule.onNodeWithText(schemaError.message).assertDoesNotExist()

        // Expand technical details -> raw message and correlation ID appear.
        composeRule.onNodeWithText(context.getString(R.string.error_technical_details_show)).performClick()
        composeRule.waitForIdle()
        composeRule.onNodeWithText(schemaError.message).assertIsDisplayed()
        composeRule.onNodeWithText("Correlation ID: corr-99").assertIsDisplayed()

        // Copy details preserves #64 diagnostic markdown export.
        composeRule.onNodeWithText(context.getString(R.string.error_copy_details)).performClick()
        composeRule.waitForIdle()
        val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
        val copied = clipboard.primaryClip?.getItemAt(0)?.text?.toString().orEmpty()
        assertTrue(copied.contains("Muhaasib Android Error Report"))
        assertTrue(copied.contains("corr-99"))
        assertTrue(copied.contains("GET /api/inventory"))
    }

    @Test
    fun expressivePrimitives_renderInDarkModeAndRtlFriendlyLayout() {
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.DARK) {
                Column {
                    KpiCard(label = "Today Sales", value = "₹12,500.00", supportingText = "6 bills", tone = StatusTone.PRIMARY)
                    StatusPill(text = "Paid", tone = StatusTone.SUCCESS, showDot = true)
                    CurrencyText(amount = BigDecimal("8500.00"), style = MaterialTheme.typography.titleLarge)
                    InitialsAvatar(name = "Amina Kitchenware")
                    CompactSyncIndicator(
                        status = GlobalSyncStatus(
                            badgeState = GlobalSyncBadgeState.PENDING_SYNC,
                            isOnline = true,
                            pendingCount = 3,
                        ),
                        contentDescriptionLabel = "Sync status: Pending sync (3)",
                        onClick = {},
                    )
                    GroupedListSection(header = "Preferences") {
                        GroupedListItem(
                            title = "Appearance",
                            subtitle = "Dark theme",
                            index = 0,
                            count = 1,
                            icon = Icons.Default.Settings,
                            onClick = {},
                        )
                    }
                    EmptyState(
                        illustrationRes = R.drawable.ic_empty_inbox,
                        title = "All caught up",
                        message = "No pending approvals.",
                        actionLabel = "Refresh",
                        onAction = {},
                    )
                }
            }
        }

        composeRule.onNodeWithText("Today Sales").assertIsDisplayed()
        composeRule.onNodeWithText("Paid").assertIsDisplayed()
        composeRule.onNodeWithText("AK").assertIsDisplayed()
        composeRule.onNodeWithContentDescription("Sync status: Pending sync (3)").assertIsDisplayed()
        composeRule.onNodeWithText("Appearance").assertIsDisplayed()
        composeRule.onNodeWithText("All caught up").assertIsDisplayed()
    }

    @Test
    fun syncQueueScreen_displaysPersistentStatusPillAndOfflineWarning() {
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                com.muhaasib.app.ui.sync.SyncQueueScreen(
                    state = com.muhaasib.app.ui.sync.SyncQueueUiState(
                        globalStatus = GlobalSyncStatus(
                            badgeState = GlobalSyncBadgeState.OFFLINE,
                            isOnline = false,
                            pendingCount = 2,
                            warningMessage = "Offline limit reached.",
                        ),
                    ),
                    onSyncNow = {},
                    onRetryOperation = {},
                    onRequestOwnerReview = {},
                    onDismissError = {},
                    onDismissStatusMessage = {},
                )
            }
        }
        composeRule.onNodeWithText("Offline").assertIsDisplayed()
        composeRule.onNodeWithText("Offline limit reached.").assertIsDisplayed()
    }

    @Test
    fun rootFabController_staleOwnerAndStaleRouteGuardsPreventCrossScreenLeak() {
        val controller = RootFabController()
        val ownerA = Any()
        val ownerB = Any()
        val specA = RootFabSpec(icon = Icons.Default.Add, contentDescription = "A", onClick = {})
        val specB = RootFabSpec(icon = Icons.Default.Settings, contentDescription = "B", onClick = {})

        controller.syncRoute("customers")
        controller.set(ownerA, "customers", specA)
        assertEquals(specA, controller.fabSpec)

        controller.syncRoute("settings")
        assertNull(controller.fabSpec)

        // Late registration from outgoing route must be ignored.
        controller.set(ownerA, "customers", specA)
        assertNull(controller.fabSpec)

        controller.set(ownerB, "settings", specB)
        controller.clear(ownerA)
        assertEquals(specB, controller.fabSpec)

        controller.clear(ownerB)
        assertNull(controller.fabSpec)
    }

    @Test
    fun primaryStrings_containNoBannedInternalJargonTokensAcrossAllLocales() {
        val resDir = resolveAndroidResDir()
        val bannedTokens = listOf(
            "X-Branch-Id",
            "SQLCipher",
            "Keystore",
            "DEK Wrapped",
            "multi-device awareness",
            "pooled unit cost",
            "(Liability)",
            "(Separate)",
            "idempotency key",
            "PENDING_VERIFICATION",
            "Document Attachment UUID",
        )
        val localeFiles = listOf(
            "en" to File(resDir, "values/strings.xml"),
            "hi" to File(resDir, "values-hi/strings.xml"),
            "hi-Latn" to File(resDir, "values-b+hi+Latn/strings.xml"),
            "ur" to File(resDir, "values-ur/strings.xml"),
        )
        localeFiles.forEach { (tag, file) ->
            val doc = DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(file)
            val nodes = doc.getElementsByTagName("string")
            for (i in 0 until nodes.length) {
                val node = nodes.item(i)
                val key = node.attributes?.getNamedItem("name")?.nodeValue ?: continue
                val value = node.textContent.orEmpty()
                bannedTokens.forEach { token ->
                    assertFalse(
                        "Locale '$tag' key '$key' leaked internal jargon '$token': $value",
                        value.contains(token, ignoreCase = true),
                    )
                }
            }
        }
    }

    private fun resolveAndroidResDir(): File {
        val candidates = listOf(
            File("src/main/res"),
            File("app/src/main/res"),
            File("android/app/src/main/res"),
        )
        return candidates.firstOrNull { File(it, "values/strings.xml").exists() }
            ?: error("Could not locate android/app/src/main/res from ${File(".").absolutePath}")
    }
}
