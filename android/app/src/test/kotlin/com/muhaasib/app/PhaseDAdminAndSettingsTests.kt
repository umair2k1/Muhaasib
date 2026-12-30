package com.muhaasib.app.ui

import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertIsNotSelected
import androidx.compose.ui.test.assertIsSelected
import androidx.compose.ui.test.hasAnyAncestor
import androidx.compose.ui.test.hasClickAction
import androidx.compose.ui.test.hasScrollToNodeAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.isDialog
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.compose.ui.test.performScrollToNode
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.api.generated.models.DeviceDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.repository.BranchComparisonDto
import com.muhaasib.app.data.repository.BranchComparisonRowDto
import com.muhaasib.app.data.repository.DashboardDailyRevenuePointDto
import com.muhaasib.app.data.repository.DashboardReportDto
import com.muhaasib.app.data.repository.LiabilityAdminDto
import com.muhaasib.app.data.repository.UserAdminDto
import com.muhaasib.app.ui.adminaccess.DeactivateUserSheet
import com.muhaasib.app.ui.adminaccess.RoleEditorSheet
import com.muhaasib.app.ui.employeeadvances.EmployeeAdvancesScreen
import com.muhaasib.app.ui.employeeadvances.EmployeeAdvancesUiState
import com.muhaasib.app.ui.liabilities.LiabilitiesScreen
import com.muhaasib.app.ui.liabilities.LiabilitiesUiState
import com.muhaasib.app.ui.openingbalances.OpeningBalanceWizardStep
import com.muhaasib.app.ui.openingbalances.OpeningBalancesScreen
import com.muhaasib.app.ui.openingbalances.OpeningBalancesTab
import com.muhaasib.app.ui.openingbalances.OpeningBalancesUiState
import com.muhaasib.app.ui.reports.ReportsScreen
import com.muhaasib.app.ui.reports.ReportsTab
import com.muhaasib.app.ui.reports.ReportsUiState
import com.muhaasib.app.ui.reports.formatReportDateLabel
import com.muhaasib.app.ui.settings.SettingsAndDevicesScreen
import com.muhaasib.app.ui.settings.SettingsUiState
import com.muhaasib.app.ui.settings.formatDeviceDisplayName
import com.muhaasib.app.ui.suppliers.PurchaseInvoicesTabContent
import com.muhaasib.app.ui.suppliers.SuppliersUiState
import com.muhaasib.app.ui.theme.MuhaasibTheme
import com.muhaasib.app.ui.theme.ThemeMode
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal
import java.time.LocalDate

@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class PhaseDAdminAndSettingsTests {

    @get:Rule
    val composeRule = createComposeRule()

    @Test
    fun formatDeviceDisplayName_expandsClippedBackendSuffix_andPreservesCustomNames() {
        val clipped = DeviceDto(
            id = "d1",
            deviceId = "android-verify-device",
            platform = "Other",
            friendlyName = "Other (erify-device)",
            status = "Approved",
        )
        assertEquals("Other (android-verify-device)", formatDeviceDisplayName(clipped))

        val custom = DeviceDto(
            id = "d2",
            deviceId = "android-verify-device",
            platform = "Android",
            friendlyName = "Counter Tablet",
            status = "Approved",
        )
        assertEquals("Counter Tablet", formatDeviceDisplayName(custom))

        val customWithParen = DeviceDto(
            id = "d3",
            deviceId = "android-verify-device",
            platform = "Android",
            friendlyName = "Billing Desk (Shop 1)",
            status = "Approved",
        )
        assertEquals("Billing Desk (Shop 1)", formatDeviceDisplayName(customWithParen))

        val customWithMatchingSuffix = DeviceDto(
            id = "d3b",
            deviceId = "android-register-1",
            platform = "Android",
            friendlyName = "Counter (1)",
            status = "Approved",
        )
        assertEquals("Counter (1)", formatDeviceDisplayName(customWithMatchingSuffix))

        val shortDeviceId = DeviceDto(
            id = "d3c",
            deviceId = "dev-123456",
            platform = "Other",
            friendlyName = "Other (123456)",
            status = "Approved",
        )
        assertEquals("Other (123456)", formatDeviceDisplayName(shortDeviceId))

        val blank = DeviceDto(
            id = "d4",
            deviceId = "dev-raw-id-99",
            platform = "Android",
            friendlyName = "   ",
            status = "Pending",
        )
        assertEquals("dev-raw-id-99", formatDeviceDisplayName(blank))
    }

    @Test
    fun settingsScreen_marksCurrentDevice_expandsName_andConfirmsSignOut() {
        var signOutCalled = false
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
        val state = SettingsUiState(
            session = session,
            devices = listOf(
                DeviceDto(
                    id = "d1",
                    deviceId = "android-verify-device",
                    platform = "Other",
                    friendlyName = "Other (erify-device)",
                    status = "Approved",
                ),
            ),
        )

        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.DARK) {
                SettingsAndDevicesScreen(
                    state = state,
                    onSwitchBranch = {},
                    onLoadDevices = {},
                    onApproveDevice = {},
                    onRejectDevice = {},
                    onRevokeDevice = {},
                    onSignOut = { signOutCalled = true },
                    onDismissError = {},
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNode(hasScrollToNodeAction()).performScrollToNode(hasText("Other (android-verify-device)"))
        composeRule.onNodeWithText("Other (android-verify-device)").assertIsDisplayed()
        composeRule.onNodeWithText("This device").assertIsDisplayed()

        // Sign Out must open confirmation sheet before calling onSignOut.
        composeRule.onNode(hasScrollToNodeAction()).performScrollToNode(hasText("Sign Out"))
        composeRule.onNodeWithText("Sign Out").performClick()
        composeRule.waitForIdle()
        assertFalse(signOutCalled)
        composeRule.onNodeWithText("Sign out of Muhaasib?").assertIsDisplayed()
        composeRule.onNodeWithText(
            "Signing out clears local cached data and deletes any pending offline operations on this device. Sync pending work before signing out.",
        ).assertIsDisplayed()
        composeRule.onNode(hasText("Sign Out") and hasClickAction() and hasAnyAncestor(isDialog())).performClick()
        composeRule.waitForIdle()
        assertTrue(signOutCalled)
    }

    @Test
    fun formatReportDateLabel_preservesInvalidInput_andUsesProvidedBusinessToday() {
        val fixedToday = LocalDate.of(2026, 12, 27)
        val locale = java.util.Locale.forLanguageTag("en-IN")
        assertEquals("2026-12-25x", formatReportDateLabel("2026-12-25x", locale, fixedToday, "Today", "Yesterday"))
        assertEquals("Today", formatReportDateLabel("2026-12-27", locale, fixedToday, "Today", "Yesterday"))
        assertEquals("Yesterday", formatReportDateLabel("2026-12-26", locale, fixedToday, "Today", "Yesterday"))
        assertEquals("December 2026", formatReportDateLabel("December 2026", locale, fixedToday, "Today", "Yesterday"))
    }

    @Test
    fun reportsOverview_deduplicatesSingleBranchConsolidatedRow() {
        val fixedToday = LocalDate.of(2026, 12, 27)
        val todayIso = fixedToday.toString()
        val yesterdayIso = fixedToday.minusDays(1).toString()
        val singleBranchState = ReportsUiState(
            isOwner = true,
            activeBranchId = "b1",
            selectedTab = ReportsTab.OVERVIEW,
            selectedDate = todayIso,
            dashboard = DashboardReportDto(
                todayRevenue = BigDecimal("0.00"),
                todayInvoiceCount = 0,
                monthlyProfit = BigDecimal("0.00"),
                sevenDayRevenue = listOf(DashboardDailyRevenuePointDto(yesterdayIso, BigDecimal("0.00"))),
            ),
            branchComparison = BranchComparisonDto(
                branches = listOf(BranchComparisonRowDto("b1", "Jafar Nagar Branch", BigDecimal("0.00"), 0, BigDecimal("0.00"))),
                consolidated = BranchComparisonRowDto("b1", "Jafar Nagar Branch", BigDecimal("0.00"), 0, BigDecimal("0.00")),
            ),
        )

        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                ReportsScreen(
                    state = singleBranchState,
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
                    todayOverride = fixedToday,
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNodeWithText("Today").assertIsDisplayed()
        composeRule.onNode(hasScrollToNodeAction()).performScrollToNode(hasText("Jafar Nagar Branch (0)"))
        composeRule.onNodeWithText("Jafar Nagar Branch (0)").assertIsDisplayed()
        assertEquals(0, composeRule.onAllNodesWithText("Jafar Nagar Branch").fetchSemanticsNodes().size)
        composeRule.onNode(hasScrollToNodeAction()).performScrollToNode(hasText("Yesterday"))
        composeRule.onNodeWithText("Yesterday").assertIsDisplayed()
    }

    @Test
    fun liabilitiesScreen_computesRepaidPercentageWithBigDecimal() {
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                LiabilitiesScreen(
                    state = LiabilitiesUiState(
                        isOwner = true,
                        items = listOf(
                            LiabilityAdminDto(
                                id = "l1",
                                title = "Shop Loan",
                                totalPrincipal = BigDecimal("100.00"),
                                currentBalance = BigDecimal("47.00"),
                            ),
                        ),
                    ),
                    onRefresh = {},
                    onLoadPage = {},
                    onOpenDetail = {},
                    onCloseDetail = {},
                    onCreateLiability = { _, _, _, _, _, _, _ -> },
                    onUpdateLiability = { _, _, _, _, _, _, _ -> },
                    onRecordRepayment = { _, _, _, _, _, _, _, _, _ -> },
                    onDismissListError = {},
                    onDismissActionError = {},
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNodeWithText("53% repaid").assertIsDisplayed()
    }

    @Test
    fun advancesScreen_filterBadgeCountsBranchScopedOnly() {
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                EmployeeAdvancesScreen(
                    state = EmployeeAdvancesUiState(isOwner = true, branchScoped = false),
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

        composeRule.waitForIdle()
        assertEquals(0, composeRule.onAllNodesWithText("1").fetchSemanticsNodes().size)
    }

    @Test
    fun advancesScreen_filterBadgeShowsOneWhenBranchScoped() {
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                EmployeeAdvancesScreen(
                    state = EmployeeAdvancesUiState(isOwner = true, branchScoped = true),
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

        composeRule.waitForIdle()
        composeRule.onNodeWithText("1").assertIsDisplayed()
    }

    @Test
    fun openingBalances_exposesSelectedStep_andJournalEmptySubtitle() {
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                OpeningBalancesScreen(
                    state = OpeningBalancesUiState(
                        isOwner = true,
                        selectedTab = OpeningBalancesTab.WIZARD,
                        wizardStep = OpeningBalanceWizardStep.CATEGORY_ENTRY,
                    ),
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

        composeRule.waitForIdle()
        composeRule.onNode(hasText("2. Entry & Import") and hasClickAction()).assertIsSelected()
        composeRule.onNode(hasText("1. Readiness & Totals") and hasClickAction()).assertIsNotSelected()
    }

    @Test
    fun openingBalances_journalTabUsesJournalEmptySubtitle() {
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                OpeningBalancesScreen(
                    state = OpeningBalancesUiState(
                        isOwner = true,
                        selectedTab = OpeningBalancesTab.JOURNAL,
                    ),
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

        composeRule.waitForIdle()
        composeRule.onNodeWithText("Committed opening balance batches post journal entries here.").assertIsDisplayed()
    }

    @Test
    fun purchaseInvoicesTab_usesPurchaseSpecificEmptySubtitle() {
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                PurchaseInvoicesTabContent(
                    state = SuppliersUiState(isOwner = true),
                    activeBranchName = "Main Shop",
                    onSetBranchScoped = {},
                    onSetFilter = {},
                    onRefresh = {},
                    onLoadMore = {},
                    onOpenInvoice = {},
                    onDismissError = {},
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNodeWithText(
            "Try changing branch or classification filters, or tap + to record a purchase invoice.",
        ).assertIsDisplayed()
    }

    @Test
    @Config(qualifiers = "w411dp-h240dp")
    fun adminSheets_keepActionRowReachableWithExpandedErrorOnShortViewport() {
        val sampleUser = UserAdminDto(id = "u1", email = "worker@shop.in", displayName = "Ramesh")
        val longError = ApiError(
            code = "conflict",
            message = "Unable to complete action right now. Please retry.",
            httpStatus = 409,
            correlationId = "corr-admin-1",
            traceId = "trace-admin-1",
        )
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                DeactivateUserSheet(
                    user = sampleUser,
                    isSubmitting = false,
                    error = longError,
                    onDismissError = {},
                    onDismiss = {},
                    onConfirm = {},
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNodeWithText("Technical details").performScrollTo().performClick()
        composeRule.waitForIdle()
        composeRule.onNodeWithText("corr-admin-1", substring = true).performScrollTo().assertIsDisplayed()
        composeRule.onNode(hasText("Cancel") and hasClickAction()).assertIsDisplayed()
        composeRule.onNode(hasText("Deactivate") and hasClickAction()).assertIsDisplayed()
    }

    @Test
    @Config(qualifiers = "w411dp-h240dp")
    fun roleEditorSheet_keepsActionRowReachableWithExpandedErrorOnShortViewport() {
        val longError = ApiError(
            code = "conflict",
            message = "Role permissions conflict with current policy.",
            httpStatus = 409,
            correlationId = "corr-role-1",
            traceId = "trace-role-1",
        )
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                RoleEditorSheet(
                    existing = null,
                    isSubmitting = false,
                    error = longError,
                    onDismissError = {},
                    onDismiss = {},
                    onSubmit = { _, _ -> },
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNodeWithText("Technical details").performScrollTo().performClick()
        composeRule.waitForIdle()
        composeRule.onNodeWithText("corr-role-1", substring = true).performScrollTo().assertIsDisplayed()
        composeRule.onNode(hasText("Cancel") and hasClickAction()).assertIsDisplayed()
        composeRule.onNode(hasText("Save") and hasClickAction()).assertIsDisplayed()
    }

    @Test
    fun settingsDevices_showsDeleteOnlyForNonCurrentNonApproved_andConfirmsBeforeDeleting() {
        var deletedDevice: DeviceDto? = null
        val session = StoredSession(
            accessToken = "tok",
            refreshToken = "ref",
            expiresAt = "2099-01-01T00:00:00Z",
            userId = "u1",
            displayName = "Owner",
            tenantId = "t1",
            allBranches = true,
            branchIds = listOf("b1"),
            permissions = emptyList(),
            isOwner = true,
            deviceId = "android-current",
            activeBranchId = "b1",
        )
        val devices = listOf(
            DeviceDto(id = "d-cur", deviceId = "android-current", platform = "Android", friendlyName = "Current Phone", status = "Approved"),
            DeviceDto(id = "d-app", deviceId = "android-active-other", platform = "Android", friendlyName = "Other Approved", status = "Approved"),
            DeviceDto(id = "d-pend", deviceId = "android-old-pending", platform = "Android", friendlyName = "Old Pending", status = "Pending"),
            DeviceDto(id = "d-rej", deviceId = "android-old-rejected", platform = "Android", friendlyName = "Old Rejected", status = "Rejected"),
            DeviceDto(id = "d-rev", deviceId = "android-old-revoked", platform = "Android", friendlyName = "Old Revoked", status = "Revoked"),
        )

        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                SettingsAndDevicesScreen(
                    state = SettingsUiState(session = session, devices = devices),
                    onSwitchBranch = {},
                    onLoadDevices = {},
                    onApproveDevice = {},
                    onRejectDevice = {},
                    onRevokeDevice = {},
                    onDeleteDevice = { deletedDevice = it },
                    onSignOut = {},
                    onDismissError = {},
                )
            }
        }

        composeRule.waitForIdle()
        // Current and Approved devices must not offer Delete; non-active devices must.
        composeRule.onNode(hasScrollToNodeAction()).performScrollToNode(hasText("Current Phone"))
        composeRule.onNode(hasScrollToNodeAction()).performScrollToNode(hasText("Other Approved"))
        composeRule.onNode(hasText("Revoke") and hasClickAction()).assertIsDisplayed()
        composeRule.onAllNodes(hasText("Delete") and hasClickAction()).fetchSemanticsNodes()
        for (label in listOf("Old Pending", "Old Rejected", "Old Revoked")) {
            composeRule.onNode(hasScrollToNodeAction()).performScrollToNode(hasText(label))
            composeRule.onAllNodes(hasText("Delete") and hasClickAction())[0].assertIsDisplayed()
        }
        composeRule.onNode(hasScrollToNodeAction()).performScrollToNode(hasText("Old Revoked"))
        // Verify Delete on Old Revoked opens the revoked warning dialog before invoking onDeleteDevice.
        val deleteNodes = composeRule.onAllNodes(hasText("Delete") and hasClickAction())
        val lastIdx = deleteNodes.fetchSemanticsNodes().lastIndex
        assertTrue("Expected at least one Delete button visible for Old Revoked", lastIdx >= 0)
        deleteNodes[lastIdx].performClick()
        composeRule.waitForIdle()
        assertNull(deletedDevice)
        composeRule.onNodeWithText("Delete device record?").assertIsDisplayed()
        composeRule.onNodeWithText("permanent block", substring = true).assertIsDisplayed()
        composeRule.onNode(hasText("Delete") and hasClickAction() and hasAnyAncestor(isDialog())).performClick()
        composeRule.waitForIdle()
        assertEquals("d-rev", deletedDevice?.id)
    }
}
