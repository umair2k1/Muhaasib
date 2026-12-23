package com.muhaasib.app

import android.content.Context
import androidx.compose.foundation.layout.Column
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Text
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.unit.LayoutDirection
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.core.i18n.AppLocale
import com.muhaasib.app.core.i18n.LocalePreferences
import com.muhaasib.app.data.local.OutboxOperationEntity
import com.muhaasib.app.data.local.OutboxStatuses
import com.muhaasib.app.data.local.PaymentVerificationStatuses
import com.muhaasib.app.data.offline.GlobalSyncBadgeState
import com.muhaasib.app.data.offline.GlobalSyncStatus
import com.muhaasib.app.ui.components.formatIsolatedSignedDelta
import com.muhaasib.app.ui.components.localizedLocationTypeLabel
import com.muhaasib.app.ui.login.LoginScreen
import com.muhaasib.app.ui.login.LoginUiState
import com.muhaasib.app.ui.pos.PosScreen
import com.muhaasib.app.ui.pos.PosUiState
import com.muhaasib.app.ui.settings.SettingsAndDevicesScreen
import com.muhaasib.app.ui.settings.SettingsUiState
import com.muhaasib.app.ui.sync.GlobalSyncStatusBar
import com.muhaasib.app.ui.sync.SyncQueueScreen
import com.muhaasib.app.ui.sync.SyncQueueUiState
import com.muhaasib.app.ui.theme.MuhaasibTheme
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.io.File
import java.math.BigDecimal
import javax.xml.parsers.DocumentBuilderFactory

@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class LocalizationAndRtlTests {

    @get:Rule
    val composeRule = createComposeRule()

    @Test
    fun appLocale_fromTagNormalizesAllSupportedTagsAndFallsBackToEnglish() {
        assertEquals(AppLocale.ENGLISH, AppLocale.fromTag(null))
        assertEquals(AppLocale.ENGLISH, AppLocale.fromTag(""))
        assertEquals(AppLocale.ENGLISH, AppLocale.fromTag("unknown-ZZ"))
        assertEquals(AppLocale.ENGLISH, AppLocale.fromTag("en-IN"))
        assertEquals(AppLocale.HINDI, AppLocale.fromTag("hi"))
        assertEquals(AppLocale.HINDI, AppLocale.fromTag("hi_IN"))
        assertEquals(AppLocale.HINGLISH, AppLocale.fromTag("hi-Latn"))
        assertEquals(AppLocale.HINGLISH, AppLocale.fromTag("hi_Latn"))
        assertEquals(AppLocale.HINGLISH, AppLocale.fromTag("hinglish"))
        assertEquals(AppLocale.URDU, AppLocale.fromTag("ur"))
        assertEquals(AppLocale.URDU, AppLocale.fromTag("ur-IN"))
        assertTrue(AppLocale.URDU.isRtl)
        assertFalse(AppLocale.ENGLISH.isRtl)
        assertFalse(AppLocale.HINDI.isRtl)
        assertFalse(AppLocale.HINGLISH.isRtl)
    }

    @Test
    fun localePreferences_persistsPerUserAndSurvivesSignOut() {
        val vault = InMemoryKeyValueVault()
        val prefs = LocalePreferences(vault)

        assertEquals(AppLocale.ENGLISH, prefs.activeLocale.value)

        prefs.setLocale(AppLocale.URDU, userId = "user-a")
        prefs.setLocale(AppLocale.HINDI, userId = "user-b")
        assertEquals(AppLocale.HINDI, prefs.activeLocale.value)

        // Sign out retains last chosen locale on login screen without wiping user preferences.
        assertEquals(AppLocale.HINDI, prefs.activateUser(null))
        assertEquals(AppLocale.URDU, prefs.activateUser("user-a"))
        assertEquals(AppLocale.HINDI, prefs.activateUser("user-b"))

        // Choice on login screen carries over only for a user with no explicit preference.
        prefs.setLocale(AppLocale.HINGLISH, userId = null)
        assertEquals(AppLocale.HINGLISH, prefs.activateUser("user-new"))
        assertEquals(AppLocale.URDU, prefs.activateUser("user-a"))
        assertEquals(AppLocale.HINDI, prefs.activateUser("user-b"))

        // Re-creating preferences over the same vault preserves persisted values.
        val reloaded = LocalePreferences(vault)
        assertEquals(AppLocale.URDU, reloaded.storedLocaleForUser("user-a"))
        assertEquals(AppLocale.HINDI, reloaded.storedLocaleForUser("user-b"))
        assertEquals(AppLocale.HINGLISH, reloaded.storedLocaleForUser(null))
    }

    @Test
    fun allFourLocaleStringBundles_haveExactKeyAndPlaceholderParity() {
        val resDir = resolveAndroidResDir()
        val bundles = linkedMapOf(
            "en" to parseStringsXml(File(resDir, "values/strings.xml")),
            "hi" to parseStringsXml(File(resDir, "values-hi/strings.xml")),
            "hi-Latn" to parseStringsXml(File(resDir, "values-b+hi+Latn/strings.xml")),
            "ur" to parseStringsXml(File(resDir, "values-ur/strings.xml")),
        )

        val en = bundles.getValue("en")
        assertTrue("English strings.xml should not be empty", en.isNotEmpty())
        val placeholderRegex = Regex("""%\d+\$[sd]""")

        bundles.forEach { (tag, map) ->
            val missing = en.keys - map.keys
            val extra = map.keys - en.keys
            assertTrue("Locale '$tag' missing keys: $missing", missing.isEmpty())
            assertTrue("Locale '$tag' extra orphan keys: $extra", extra.isEmpty())

            en.forEach { (key, enValue) ->
                val localized = map.getValue(key)
                assertTrue("Locale '$tag' key '$key' must not be blank", localized.isNotBlank())
                val enPlaceholders = placeholderRegex.findAll(enValue).map { it.value }.sorted().toList()
                val locPlaceholders = placeholderRegex.findAll(localized).map { it.value }.sorted().toList()
                assertEquals(
                    "Placeholder mismatch for locale '$tag' key '$key' (en=$enValue, loc=$localized)",
                    enPlaceholders,
                    locPlaceholders,
                )
            }
        }
    }

    @Test
    fun createLocalizedContext_resolvesDistinctStringsForAllFourLocalesIncludingHiLatn() {
        val baseContext: Context = ApplicationProvider.getApplicationContext()

        val en = AppLocale.ENGLISH.createLocalizedContext(baseContext)
        val hi = AppLocale.HINDI.createLocalizedContext(baseContext)
        val hinglish = AppLocale.HINGLISH.createLocalizedContext(baseContext)
        val ur = AppLocale.URDU.createLocalizedContext(baseContext)

        assertEquals("Customers", en.getString(R.string.nav_customers))
        assertEquals("ग्राहक", hi.getString(R.string.nav_customers))
        assertEquals("Customers", hinglish.getString(R.string.nav_customers))
        assertEquals("گاہک", ur.getString(R.string.nav_customers))

        // Verify hi-Latn resolves Latin Hinglish strings instead of falling back to Devanagari values-hi.
        assertEquals("Select Shop", en.getString(R.string.select_shop_prompt))
        assertEquals("दुकान चुनें", hi.getString(R.string.select_shop_prompt))
        assertEquals("Dukaan Chunein", hinglish.getString(R.string.select_shop_prompt))
        assertEquals("دکان منتخب کریں", ur.getString(R.string.select_shop_prompt))

        assertEquals("Sync Now", en.getString(R.string.sync_now_button))
        assertEquals("अभी सिंक करें", hi.getString(R.string.sync_now_button))
        assertEquals("Abhi Sync Karein", hinglish.getString(R.string.sync_now_button))
        assertEquals("ابھی سنک کریں", ur.getString(R.string.sync_now_button))
    }

    @Test
    fun composeShellAndPos_switchesLiveAcrossLocalesAndAppliesRtlForUrdu() {
        var activeLocale by mutableStateOf(AppLocale.ENGLISH)
        var observedDirection: LayoutDirection? = null

        composeRule.setContent {
            val baseContext = LocalContext.current
            val localizedContext = activeLocale.createLocalizedContext(baseContext)
            val direction = if (activeLocale.isRtl) LayoutDirection.Rtl else LayoutDirection.Ltr
            MuhaasibTheme {
                CompositionLocalProvider(
                    LocalContext provides localizedContext,
                    LocalConfiguration provides localizedContext.resources.configuration,
                    LocalLayoutDirection provides direction,
                ) {
                    observedDirection = LocalLayoutDirection.current
                    Column {
                        GlobalSyncStatusBar(
                            status = GlobalSyncStatus(
                                badgeState = GlobalSyncBadgeState.PENDING_SYNC,
                                isOnline = false,
                                pendingCount = 2,
                                pendingVerificationCount = 1,
                            ),
                            onOpenQueue = {},
                        )
                        NavigationBar {
                            NavigationBarItem(
                                selected = true,
                                onClick = {},
                                icon = {},
                                label = { Text(stringResource(R.string.nav_pos)) },
                            )
                            NavigationBarItem(
                                selected = false,
                                onClick = {},
                                icon = {},
                                label = { Text(stringResource(R.string.nav_customers)) },
                            )
                        }
                        PosScreen(
                            state = PosUiState(isOnline = false),
                            onSearchQueryChanged = {},
                            onSyncCatalogue = {},
                            onLiveSearch = {},
                            onAddCachedItem = {},
                            onAddLiveItem = {},
                            onUpdateQty = { _, _ -> },
                            onSelectCustomer = {},
                            onCreateQuickCustomer = { _, _ -> },
                            onDiscountChanged = {},
                            onPaymentModeSelected = {},
                            onAmountPaidChanged = {},
                            onSubmitCheckout = {},
                            onDismissReceipt = {},
                            onDismissError = {},
                        )
                    }
                }
            }
        }

        // English (LTR)
        composeRule.onNodeWithText("POS").assertIsDisplayed()
        composeRule.onNodeWithText("Queue").assertIsDisplayed()
        assertEquals(LayoutDirection.Ltr, observedDirection)

        // Hindi (LTR)
        composeRule.runOnIdle { activeLocale = AppLocale.HINDI }
        composeRule.waitForIdle()
        composeRule.onNodeWithText("पीओएस").assertIsDisplayed()
        composeRule.onNodeWithText("कतार").assertIsDisplayed()
        assertEquals(LayoutDirection.Ltr, observedDirection)

        // Hinglish (LTR)
        composeRule.runOnIdle { activeLocale = AppLocale.HINGLISH }
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Abhi ka Bill (0 items)").assertIsDisplayed()
        assertEquals(LayoutDirection.Ltr, observedDirection)

        // Urdu (RTL smoke pass)
        composeRule.runOnIdle { activeLocale = AppLocale.URDU }
        composeRule.waitForIdle()
        composeRule.onNodeWithText("پی او ایس").assertIsDisplayed()
        composeRule.onNodeWithText("گاہک").assertIsDisplayed()
        composeRule.onNodeWithText("قطار").assertIsDisplayed()
        assertEquals(LayoutDirection.Rtl, observedDirection)
    }

    @Test
    fun loginAndSettingsLanguageSwitchers_andUrduSyncQueue_renderCleanly() {
        val vault = InMemoryKeyValueVault()
        val prefs = LocalePreferences(vault)
        var activeLocale by mutableStateOf(AppLocale.ENGLISH)

        composeRule.setContent {
            val baseContext = LocalContext.current
            val localizedContext = activeLocale.createLocalizedContext(baseContext)
            val direction = if (activeLocale.isRtl) LayoutDirection.Rtl else LayoutDirection.Ltr
            MuhaasibTheme {
                CompositionLocalProvider(
                    LocalContext provides localizedContext,
                    LocalConfiguration provides localizedContext.resources.configuration,
                    LocalLayoutDirection provides direction,
                ) {
                    if (activeLocale == AppLocale.ENGLISH) {
                        LoginScreen(
                            state = LoginUiState(),
                            onServerUrlChanged = {},
                            onApplyServerUrl = {},
                            onEmailChanged = {},
                            onPasswordChanged = {},
                            onSignIn = {},
                            onRequestEnrollment = {},
                            activeLocale = activeLocale,
                            onSelectLocale = {
                                prefs.setLocale(it, userId = null)
                                activeLocale = it
                            },
                        )
                    } else if (activeLocale == AppLocale.HINDI) {
                        SettingsAndDevicesScreen(
                            state = SettingsUiState(),
                            onSwitchBranch = {},
                            onLoadDevices = {},
                            onApproveDevice = {},
                            onRejectDevice = {},
                            onRevokeDevice = {},
                            onSignOut = {},
                            onDismissError = {},
                            activeLocale = activeLocale,
                            onSelectLocale = {
                                prefs.setLocale(it, userId = "u-1")
                                activeLocale = it
                            },
                        )
                    } else {
                        SyncQueueScreen(
                            state = SyncQueueUiState(
                                globalStatus = GlobalSyncStatus(
                                    badgeState = GlobalSyncBadgeState.NEEDS_ATTENTION,
                                    isOnline = true,
                                    pendingCount = 1,
                                    needsAttentionCount = 1,
                                    pendingVerificationCount = 1,
                                ),
                                operations = listOf(
                                    OutboxOperationEntity(
                                        operationId = "op-12345678",
                                        operationType = "SaleCheckout",
                                        status = OutboxStatuses.NEEDS_ATTENTION,
                                        branchId = "shop-1",
                                        customerId = null,
                                        userId = "u-1",
                                        deviceId = "dev-1",
                                        title = "Walk-in",
                                        summary = "2 items",
                                        amount = BigDecimal("450.00"),
                                        paymentMode = "UPI",
                                        paymentVerificationStatus = PaymentVerificationStatuses.PENDING_VERIFICATION,
                                        payloadJson = "{}",
                                        dependencyOperationId = null,
                                        createdAtEpochMs = 1_735_000_000_000L,
                                        updatedAtEpochMs = 1_735_000_000_000L,
                                        lastAttemptAtEpochMs = null,
                                        nextAttemptAtEpochMs = null,
                                        retryCount = 0,
                                        lastErrorCode = "stock_shortage",
                                        lastErrorMessage = "Insufficient stock",
                                        conflictReasonCode = null,
                                        needsOwnerReview = true,
                                        approvalRequestId = null,
                                        approvalRequestedAtEpochMs = null,
                                        approvalStatus = null,
                                        serverEntityId = null,
                                        serverReference = null,
                                        syncedAtEpochMs = null,
                                        offlineSinceEpochMs = 1_735_000_000_000L,
                                    ),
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
            }
        }

        // Login screen switches to Hindi via FilterChip
        composeRule.onNodeWithText("Sign In").assertIsDisplayed()
        composeRule.onNodeWithText("हिन्दी").performClick()
        composeRule.waitForIdle()
        assertEquals(AppLocale.HINDI, prefs.storedLocaleForUser(null))

        // Settings screen switches to Urdu via FilterChip
        composeRule.onNodeWithText("भाषा").assertIsDisplayed()
        composeRule.onNodeWithText("اردو").performClick()
        composeRule.waitForIdle()
        assertEquals(AppLocale.URDU, prefs.storedLocaleForUser("u-1"))

        // Sync Queue renders cleanly in Urdu RTL
        composeRule.onNodeWithText("سنک قطار").assertIsDisplayed()
        composeRule.onNodeWithText("ابھی سنک کریں").assertIsDisplayed()
        composeRule.onNodeWithText("مالک کے جائزے کی درخواست کریں").assertIsDisplayed()
    }

    @Test
    fun formatIsolatedSignedDelta_wrapsPositiveAndNegativeValuesInBidiIsolates() {
        assertEquals("\u2066-2\u2069", formatIsolatedSignedDelta(-2))
        assertEquals("\u2066+5\u2069", formatIsolatedSignedDelta(5))
        assertEquals("\u20660\u2069", formatIsolatedSignedDelta(0))
    }

    @Test
    fun hindiAndUrduSemanticFixes_arePreserved() {
        val baseContext: Context = ApplicationProvider.getApplicationContext()
        val hi = AppLocale.HINDI.createLocalizedContext(baseContext)
        val ur = AppLocale.URDU.createLocalizedContext(baseContext)

        // Hindi subtotal and reminder sender ordering
        assertEquals("उप-योग: ₹100.00", hi.getString(R.string.pos_cart_subtotal, "₹100.00"))
        assertEquals("WhatsApp • 2026-12-23 को Ali द्वारा", hi.getString(R.string.reminder_history_row, "WhatsApp", "2026-12-23", "Ali"))

        // Urdu explicit past-due wording (while summary remains outstanding) and reminder sender ordering
        assertEquals("میعاد گزرے بل", ur.getString(R.string.customers_tab_overdue))
        assertEquals("کوئی میعاد گزرا بل نہیں ملا۔", ur.getString(R.string.overdue_none_found))
        assertEquals("بقایا: ₹500.00 (2 گاہک)", ur.getString(R.string.overdue_summary, "₹500.00", 2))
        assertEquals("WhatsApp • 2026-12-23 کو Ali کے ذریعے", ur.getString(R.string.reminder_history_row, "WhatsApp", "2026-12-23", "Ali"))
    }

    @Test
    fun localizedLocationTypeLabel_translatesCanonicalCodesAndPassesCustomTypesThrough() {
        var activeLocale by mutableStateOf(AppLocale.HINDI)
        var shopLabel = ""
        var godownLabel = ""
        var serviceLabel = ""
        var customLabel = ""

        composeRule.setContent {
            val baseContext = LocalContext.current
            val localizedContext = activeLocale.createLocalizedContext(baseContext)
            CompositionLocalProvider(
                LocalContext provides localizedContext,
                LocalConfiguration provides localizedContext.resources.configuration,
            ) {
                shopLabel = localizedLocationTypeLabel("Shop")
                godownLabel = localizedLocationTypeLabel("Godown")
                serviceLabel = localizedLocationTypeLabel("ServiceCounter")
                customLabel = localizedLocationTypeLabel("HomeStorage")
            }
        }

        composeRule.waitForIdle()
        assertEquals("दुकान", shopLabel)
        assertEquals("गोदाम", godownLabel)
        assertEquals("सर्विस काउंटर", serviceLabel)
        assertEquals("HomeStorage", customLabel)

        composeRule.runOnIdle { activeLocale = AppLocale.URDU }
        composeRule.waitForIdle()
        assertEquals("دکان", shopLabel)
        assertEquals("گودام", godownLabel)
        assertEquals("سروس کاؤنٹر", serviceLabel)
        assertEquals("HomeStorage", customLabel)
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

    private fun parseStringsXml(file: File): Map<String, String> {
        val doc = DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(file)
        val nodes = doc.getElementsByTagName("string")
        val result = linkedMapOf<String, String>()
        for (i in 0 until nodes.length) {
            val node = nodes.item(i)
            val name = node.attributes?.getNamedItem("name")?.nodeValue ?: continue
            result[name] = node.textContent.orEmpty()
        }
        return result
    }
}
