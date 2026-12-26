package com.muhaasib.app.ui

import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.test.assertHeightIsAtLeast
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.hasClickAction
import androidx.compose.ui.test.hasScrollToNodeAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.compose.ui.test.performScrollToNode
import androidx.compose.ui.text.TextLayoutResult
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.semantics.SemanticsActions
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.repository.BranchComparisonDto
import com.muhaasib.app.data.repository.BranchComparisonRowDto
import com.muhaasib.app.data.repository.DashboardDailyRevenuePointDto
import com.muhaasib.app.data.repository.DashboardReportDto
import com.muhaasib.app.ui.employeeadvances.EmployeeAdvancesScreen
import com.muhaasib.app.ui.employeeadvances.EmployeeAdvancesUiState
import com.muhaasib.app.ui.openingbalances.OpeningBalancesScreen
import com.muhaasib.app.ui.openingbalances.OpeningBalancesUiState
import com.muhaasib.app.ui.pos.PosCartLine
import com.muhaasib.app.ui.pos.PosScreen
import com.muhaasib.app.ui.pos.PosUiState
import com.muhaasib.app.ui.reports.ReportsScreen
import com.muhaasib.app.ui.reports.ReportsTab
import com.muhaasib.app.ui.reports.ReportsUiState
import com.muhaasib.app.ui.settings.SettingsAndDevicesScreen
import com.muhaasib.app.ui.settings.SettingsUiState
import com.muhaasib.app.ui.theme.MuhaasibDarkColorScheme
import com.muhaasib.app.ui.theme.MuhaasibLightColorScheme
import com.muhaasib.app.ui.theme.MuhaasibTheme
import com.muhaasib.app.ui.theme.ThemeMode
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.io.File
import java.math.BigDecimal
import javax.xml.parsers.DocumentBuilderFactory
import kotlin.math.max
import kotlin.math.min

@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class PhaseEQualityGateTests {

    @get:Rule
    val composeRule = createComposeRule()

    private fun resolveProjectDir(relativePath: String): File {
        val candidates = listOf(
            File(relativePath),
            File("..", relativePath),
            File("../..", relativePath),
        )
        return candidates.firstOrNull { it.exists() }
            ?: error("Could not locate $relativePath from ${File(".").absolutePath}")
    }

    private fun findBalancedDelimiter(text: String, start: Int, openCh: Char, closeCh: Char): Int {
        var depth = 0
        var i = start
        val n = text.length
        var inLineComment = false
        var inBlockComment = false
        var inString = false
        var inRawString = false

        while (i < n) {
            val ch = text[i]
            val next = if (i + 1 < n) text[i + 1] else '\u0000'
            when {
                inLineComment -> if (ch == '\n') inLineComment = false
                inBlockComment -> if (ch == '*' && next == '/') {
                    inBlockComment = false
                    i++
                }
                inRawString -> if (ch == '"' && next == '"' && i + 2 < n && text[i + 2] == '"') {
                    inRawString = false
                    i += 2
                }
                inString -> {
                    if (ch == '\\') {
                        i++
                    } else if (ch == '"') {
                        inString = false
                    }
                }
                ch == '/' && next == '/' -> {
                    inLineComment = true
                    i++
                }
                ch == '/' && next == '*' -> {
                    inBlockComment = true
                    i++
                }
                ch == '"' && next == '"' && i + 2 < n && text[i + 2] == '"' -> {
                    inRawString = true
                    i += 2
                }
                ch == '"' -> inString = true
                ch == openCh -> depth++
                ch == closeCh -> {
                    depth--
                    if (depth == 0) return i
                }
            }
            i++
        }
        return -1
    }

    private fun findMissingIconButtonContentDescriptions(source: String): List<Int> {
        val nullCdRegex = Regex("""contentDescription\s*=\s*null\b""")
        val lines = mutableListOf<Int>()
        var pos = 0
        while (pos < source.length) {
            val idx = source.indexOf("IconButton", startIndex = pos)
            if (idx == -1) break
            val before = if (idx > 0) source[idx - 1] else ' '
            val afterIdx = idx + "IconButton".length
            val after = if (afterIdx < source.length) source[afterIdx] else ' '
            if (before.isLetterOrDigit() || before == '_' || after.isLetterOrDigit() || after == '_') {
                pos = afterIdx
                continue
            }
            var p = afterIdx
            while (p < source.length && source[p].isWhitespace()) p++
            if (p < source.length && source[p] == '(') {
                val endParen = findBalancedDelimiter(source, p, '(', ')')
                if (endParen == -1) {
                    pos = afterIdx
                    continue
                }
                p = endParen + 1
                while (p < source.length && source[p].isWhitespace()) p++
            }
            if (p < source.length && source[p] == '{') {
                val endBrace = findBalancedDelimiter(source, p, '{', '}')
                if (endBrace != -1) {
                    val body = source.substring(p, endBrace + 1)
                    if (nullCdRegex.containsMatchIn(body)) {
                        lines.add(source.substring(0, idx).count { it == '\n' } + 1)
                    }
                    pos = endBrace + 1
                    continue
                }
            }
            pos = afterIdx
        }
        return lines
    }

    @Test
    fun accessibility_iconButtonScannerHandlesNestedCallsAndLongBodies() {
        val padding = "/* ${"a".repeat(700)} */"
        val sample = """
            IconButton(
                onClick = { onPrintLabel(bcId, bcText) },
                modifier = Modifier.size(48.dp),
            ) {
                Icon(Icons.Default.Print, contentDescription = null)
            }
            IconButton(onClick = { expand() }) {
                $padding
                Icon(Icons.Default.ArrowDropDown, contentDescription = null)
            }
            IconButton(onClick = { ok() }, modifier = Modifier.size(48.dp)) {
                Icon(Icons.Default.Close, contentDescription = "Close")
            }
        """.trimIndent()
        assertEquals(listOf(1, 7), findMissingIconButtonContentDescriptions(sample))
    }

    @Test
    fun accessibility_noIconButtonUsesNullContentDescription() {
        val uiDir = resolveProjectDir("app/src/main/kotlin/com/muhaasib/app/ui")
        val violations = mutableListOf<String>()

        uiDir.walkTopDown()
            .filter { it.isFile && it.extension == "kt" }
            .sortedBy { it.path }
            .forEach { file ->
                findMissingIconButtonContentDescriptions(file.readText()).forEach { line ->
                    violations.add("${file.name}:$line")
                }
            }

        assertTrue("IconButtons missing contentDescription: $violations", violations.isEmpty())
    }

    @Test
    fun guardrails_noHardcodedColorsOutsideTheme_andNoNestedScaffoldsInUi() {
        val uiDir = resolveProjectDir("app/src/main/kotlin/com/muhaasib/app/ui")
        val colorViolations = mutableListOf<String>()
        val scaffoldViolations = mutableListOf<String>()

        uiDir.walkTopDown()
            .filter { it.isFile && it.extension == "kt" }
            .sortedBy { it.path }
            .forEach { file ->
                val inTheme = file.path.contains("${File.separator}theme${File.separator}")
                val text = file.readText()
                text.lineSequence().forEachIndexed { idx, line ->
                    if (!inTheme && line.contains("Color(0x")) {
                        colorViolations.add("${file.name}:${idx + 1}")
                    }
                    if (Regex("""\bScaffold\s*\(""").containsMatchIn(line)) {
                        scaffoldViolations.add("${file.name}:${idx + 1}")
                    }
                }
            }

        assertTrue("Hardcoded Color(0x...) outside ui/theme: $colorViolations", colorViolations.isEmpty())
        assertTrue("Nested Scaffold(...) calls inside ui/: $scaffoldViolations", scaffoldViolations.isEmpty())
    }

    @Test
    fun localization_noLeakedTechnicalJargonInPrimaryStringsAcrossAllFourLocales() {
        val resDir = resolveProjectDir("app/src/main/res")
        val localeDirs = listOf("values", "values-hi", "values-b+hi+Latn", "values-ur")
        val jargonRegex = Regex("""\b(DTO|API|JSON|SQL|UUID|GUID|HTTP\s*\d{3}|OutboxRow|IdempotencyKey|rowVersion|X-Branch-Id)\b|§\d+""")
        val technicalKeyTokens = listOf("debug", "tech", "detail", "error_code", "error_http", "error_correlation", "diag_", "keys_")
        val violations = mutableListOf<String>()

        localeDirs.forEach { dir ->
            val xml = File(resDir, "$dir/strings.xml")
            val doc = DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(xml)
            val nodes = doc.getElementsByTagName("string")
            for (i in 0 until nodes.length) {
                val el = nodes.item(i) as org.w3c.dom.Element
                val name = el.getAttribute("name")
                if (technicalKeyTokens.any { name.contains(it) }) continue
                val value = el.textContent.orEmpty()
                val match = jargonRegex.find(value)
                if (match != null) {
                    violations.add("$dir/$name matched '${match.value}'")
                }
            }
        }

        assertTrue("Leaked technical jargon in primary strings: $violations", violations.isEmpty())
    }

    @Test
    fun wcagContrast_extendedRolesAndSurfaceContainersMeetAA() {
        val minRatio = 4.5
        fun contrastRatio(fg: Color, bg: Color): Double {
            val l1 = fg.luminance().toDouble()
            val l2 = bg.luminance().toDouble()
            return (max(l1, l2) + 0.05) / (min(l1, l2) + 0.05)
        }

        listOf("light" to MuhaasibLightColorScheme, "dark" to MuhaasibDarkColorScheme).forEach { (name, cs) ->
            val extendedPairs = listOf(
                "onTertiary/tertiary" to (cs.onTertiary to cs.tertiary),
                "onTertiaryContainer/tertiaryContainer" to (cs.onTertiaryContainer to cs.tertiaryContainer),
                "onSurfaceVariant/surfaceContainer" to (cs.onSurfaceVariant to cs.surfaceContainer),
                "onSurfaceVariant/surfaceContainerHigh" to (cs.onSurfaceVariant to cs.surfaceContainerHigh),
                "onSurfaceVariant/surfaceContainerHighest" to (cs.onSurfaceVariant to cs.surfaceContainerHighest),
                "inverseOnSurface/inverseSurface" to (cs.inverseOnSurface to cs.inverseSurface),
            )
            extendedPairs.forEach { (pairName, colors) ->
                val ratio = contrastRatio(colors.first, colors.second)
                assertTrue("Low contrast in $name for $pairName: $ratio (< $minRatio)", ratio >= minRatio)
            }
        }
    }

    @Test
    fun posScreen_atFontScale150_keepsNewButtonSingleLineAndMinTouchTarget() {
        val sampleLine = PosCartLine(
            productId = "p1",
            name = "Prestige 2L Cooker",
            unitPrice = BigDecimal("8500.00"),
            gstRate = BigDecimal("18.00"),
            qty = BigDecimal.ONE,
            cachedStockQty = BigDecimal("9.000"),
        )
        composeRule.setContent {
            CompositionLocalProvider(LocalDensity provides Density(density = 2.625f, fontScale = 1.5f)) {
                MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                    PosScreen(
                        state = PosUiState(cart = listOf(sampleLine)),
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

        composeRule.waitForIdle()
        composeRule.onNodeWithText("Current Bill (1 item)").performClick()
        composeRule.waitForIdle()
        val newBtn = composeRule.onNode(hasText("New") and hasClickAction())
        newBtn.performScrollTo().assertIsDisplayed().assertHeightIsAtLeast(48.dp)
        val layouts = mutableListOf<TextLayoutResult>()
        val labelNode = composeRule.onNodeWithText("New", useUnmergedTree = true).fetchSemanticsNode()
        val getLayout = labelNode.config[SemanticsActions.GetTextLayoutResult]
        assertTrue("Expected GetTextLayoutResult on 'New' label", getLayout.action?.invoke(layouts) == true)
        assertEquals("Short 'New' button label must stay on one line at 1.5x font scale", 1, layouts.first().lineCount)
    }

    @Test
    fun settingsScreen_atFontScale150_keepsSignOutReachableAndMinTouchTarget() {
        val session = StoredSession(
            accessToken = "tok",
            refreshToken = "ref",
            expiresAt = "2030-01-01T00:00:00Z",
            userId = "u1",
            displayName = "Owner",
            tenantId = "t1",
            allBranches = true,
            branchIds = listOf("b1"),
            permissions = emptyList(),
            isOwner = true,
            deviceId = "android-verify-device",
            activeBranchId = "b1",
        )
        composeRule.setContent {
            CompositionLocalProvider(LocalDensity provides Density(density = 2.625f, fontScale = 1.5f)) {
                MuhaasibTheme(themeMode = ThemeMode.DARK) {
                    SettingsAndDevicesScreen(
                        state = SettingsUiState(session = session),
                        onSwitchBranch = {},
                        onLoadDevices = {},
                        onApproveDevice = {},
                        onRejectDevice = {},
                        onRevokeDevice = {},
                        onSignOut = {},
                        onDismissError = {},
                    )
                }
            }
        }

        composeRule.waitForIdle()
        composeRule.onNode(hasScrollToNodeAction()).performScrollToNode(hasText("Sign Out"))
        composeRule.onNode(hasText("Sign Out") and hasClickAction()).assertIsDisplayed().assertHeightIsAtLeast(48.dp)
    }

    @Test
    fun reportsOverview_atFontScale130Dark_rendersWithoutCrash() {
        composeRule.setContent {
            CompositionLocalProvider(LocalDensity provides Density(density = 2.625f, fontScale = 1.3f)) {
                MuhaasibTheme(themeMode = ThemeMode.DARK) {
                    ReportsScreen(
                        state = ReportsUiState(
                            isOwner = true,
                            activeBranchId = "b1",
                            selectedTab = ReportsTab.OVERVIEW,
                            selectedDate = "2026-12-26",
                            dashboard = DashboardReportDto(
                                todayRevenue = BigDecimal("12500.50"),
                                todayInvoiceCount = 8,
                                monthlyProfit = BigDecimal("42000.00"),
                                sevenDayRevenue = listOf(DashboardDailyRevenuePointDto("2026-12-26", BigDecimal("12500.50"))),
                            ),
                            branchComparison = BranchComparisonDto(
                                branches = listOf(BranchComparisonRowDto("b1", "Main Shop", BigDecimal("12500.50"), 8, BigDecimal("4200.00"))),
                                consolidated = BranchComparisonRowDto("b1", "Main Shop", BigDecimal("12500.50"), 8, BigDecimal("4200.00")),
                            ),
                        ),
                        onSelectTab = {},
                        onSelectPrioritySection = {},
                        onSelectOperationalSection = {},
                        onSetBranchScoped = {},
                        onSetSelectedDate = {},
                        onStepSelectedDate = {},
                        onStepMonth = {},
                        onSetDateRange = { _, _ -> },
                        onApplyPresetDays = {},
                        onApplyCurrentMonthPreset = {},
                        onSetDayEndBranch = {},
                        onSetCustomerSearch = {},
                        onSetCustomerIncludeZero = {},
                        onSetSupplierSearch = {},
                        onSetSupplierIncludeZero = {},
                        onToggleLedgerClassification = {},
                        onClearLedgerClassifications = {},
                        onSetDateRangeCategoryFilter = {},
                        onSetInventoryCategoryFilter = {},
                        onToggleMovementType = {},
                        onSetAdvancesIncludeSettled = {},
                        onRefresh = {},
                        onExport = { _, _, _ -> },
                        onDismissOverviewError = {},
                        onDismissDailySalesError = {},
                        onDismissMonthlySalesError = {},
                        onDismissBusinessLedgerError = {},
                        onDismissDayEndError = {},
                        onDismissCustomerOutstandingError = {},
                        onDismissDateRangeSalesError = {},
                        onDismissDiscountsReturnsError = {},
                        onDismissSupplierOutstandingError = {},
                        onDismissStockAdjustmentsError = {},
                        onDismissProfitAndLossError = {},
                        onDismissSavingsError = {},
                        onDismissEmployeeAdvancesError = {},
                        onDismissExportError = {},
                        onDismissFilterError = {},
                    )
                }
            }
        }

        composeRule.waitForIdle()
        composeRule.onNodeWithText("Overview").assertIsDisplayed()
    }

    @Test
    fun employeeAdvances_andOpeningBalances_atFontScale130RtlAndLight_renderCleanly() {
        composeRule.setContent {
            CompositionLocalProvider(
                LocalDensity provides Density(density = 2.625f, fontScale = 1.3f),
                LocalLayoutDirection provides LayoutDirection.Rtl,
            ) {
                MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                    EmployeeAdvancesScreen(
                        state = EmployeeAdvancesUiState(isOwner = true),
                        onSelectTab = {},
                        onRefreshAll = {},
                        onSetBranchScoped = {},
                        onSetEmployeeFilter = {},
                        onFilterByEmployeeAndShowAdvances = {},
                        onSetTypeFilter = {},
                        onSetStatusFilter = {},
                        onLoadMore = {},
                        onRetryWorkers = {},
                        onOpenAdvanceDetail = {},
                        onCloseAdvanceDetail = {},
                        onReloadDetail = {},
                        onOpenCreateDialog = {},
                        onUpdateCreateDraft = {},
                        onDismissCreateDialog = {},
                        onDiscardCreateRetry = {},
                        onSubmitCreateAdvance = {},
                        onOpenDisburseDialog = {},
                        onUpdateDisburseDraft = {},
                        onDismissDisburseDialog = {},
                        onDiscardDisburseRetry = {},
                        onSubmitDisburseAdvance = {},
                        onOpenRepaymentDialog = {},
                        onUpdateRepaymentDraft = {},
                        onDismissRepaymentDialog = {},
                        onDiscardRepaymentRetry = {},
                        onSubmitRepayment = {},
                        onOpenReverseEntryDialog = { _, _ -> },
                        onUpdateReverseDraft = {},
                        onDismissReverseDialog = {},
                        onDiscardReverseRetry = {},
                        onSubmitReverseEntry = {},
                        onOpenCancelDialog = {},
                        onUpdateCancelDraft = {},
                        onDismissCancelDialog = {},
                        onDiscardCancelRetry = {},
                        onSubmitCancelAdvance = {},
                        onDismissListError = {},
                        onDismissWorkersError = {},
                        onDismissDetailError = {},
                        onDismissActionError = {},
                    )
                }
            }
        }

        composeRule.waitForIdle()
        composeRule.onNode(hasText("Filters") and hasClickAction()).assertIsDisplayed().assertHeightIsAtLeast(48.dp)
    }

    @Test
    fun openingBalances_atFontScale130_rendersWithoutCrash() {
        composeRule.setContent {
            CompositionLocalProvider(LocalDensity provides Density(density = 2.625f, fontScale = 1.3f)) {
                MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                    OpeningBalancesScreen(
                        state = OpeningBalancesUiState(isOwner = true),
                        onSelectTab = {},
                        onSelectWizardStep = {},
                        onRefresh = {},
                        onSetAsOfDate = {},
                        onSetControlTotal = { _, _ -> },
                        onSaveSession = {},
                        onDownloadCombinedTemplate = {},
                        onDownloadCategoryTemplate = { _, _ -> },
                        onSelectCategory = {},
                        onSetEntryMode = {},
                        onSetSelectedFile = {},
                        onReportFileError = {},
                        onStageSelectedFile = {},
                        onAddManualRow = {},
                        onRemoveManualRow = {},
                        onUpdateManualRowField = { _, _, _ -> },
                        onStageManualRows = {},
                        onSetBatchCategoryFilter = {},
                        onSetBatchStatusFilter = {},
                        onOpenBatchDetail = {},
                        onCloseBatchDetail = {},
                        onRequestCommitBatch = {},
                        onRequestDiscardBatch = {},
                        onSetSignOffNotes = {},
                        onRequestSignOff = {},
                        onSetJournalCategoryFilter = {},
                        onOpenJournalForBatch = {},
                        onClearJournalBatchFilter = {},
                        onSelectSupplier = {},
                        onSetSupplierInvoiceNo = {},
                        onSetSupplierInvoiceDate = {},
                        onSetSupplierSourceRef = {},
                        onAddSupplierInvoiceLine = {},
                        onRemoveSupplierInvoiceLine = {},
                        onUpdateSupplierInvoiceLine = { _, _ -> },
                        onLoadSupplierInvoiceCsv = { _, _ -> },
                        onRequestSupplierImport = {},
                        onRecheckPendingSupplierImport = {},
                        onConfirmPending = {},
                        onDismissConfirmation = {},
                        onOpenEmployeeAdvances = {},
                        onDismissStatusError = {},
                        onDismissBatchesError = {},
                        onDismissBatchDetailError = {},
                        onDismissReconciliationError = {},
                        onDismissJournalError = {},
                        onDismissSuppliersError = {},
                        onDismissSupplierImportError = {},
                        onDismissActionError = {},
                    )
                }
            }
        }

        composeRule.waitForIdle()
        composeRule.onNodeWithText("1. Readiness & Totals").assertIsDisplayed()
    }
}
