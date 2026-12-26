package com.muhaasib.app.ui

import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.hasAnyAncestor
import androidx.compose.ui.test.hasClickAction
import androidx.compose.ui.test.hasScrollToNodeAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.isDialog
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollToNode
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.api.generated.models.DeviceDto
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.repository.BranchComparisonDto
import com.muhaasib.app.data.repository.BranchComparisonRowDto
import com.muhaasib.app.data.repository.DashboardDailyRevenuePointDto
import com.muhaasib.app.data.repository.DashboardReportDto
import com.muhaasib.app.ui.reports.ReportsScreen
import com.muhaasib.app.ui.reports.ReportsTab
import com.muhaasib.app.ui.reports.ReportsUiState
import com.muhaasib.app.ui.settings.SettingsAndDevicesScreen
import com.muhaasib.app.ui.settings.SettingsUiState
import com.muhaasib.app.ui.settings.formatDeviceDisplayName
import com.muhaasib.app.ui.theme.MuhaasibTheme
import com.muhaasib.app.ui.theme.ThemeMode
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal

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
        composeRule.onNode(hasText("Sign Out") and hasClickAction() and hasAnyAncestor(isDialog())).performClick()
        composeRule.waitForIdle()
        assertTrue(signOutCalled)
    }

    @Test
    fun reportsOverview_deduplicatesSingleBranchConsolidatedRow() {
        val singleBranchState = ReportsUiState(
            isOwner = true,
            activeBranchId = "b1",
            selectedTab = ReportsTab.OVERVIEW,
            selectedDate = "2026-12-26",
            dashboard = DashboardReportDto(
                todayRevenue = BigDecimal("0.00"),
                todayInvoiceCount = 0,
                monthlyProfit = BigDecimal("0.00"),
                sevenDayRevenue = listOf(DashboardDailyRevenuePointDto("2026-12-26", BigDecimal("0.00"))),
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
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNode(hasScrollToNodeAction()).performScrollToNode(hasText("Jafar Nagar Branch (0)"))
        composeRule.onNodeWithText("Jafar Nagar Branch (0)").assertIsDisplayed()
        assertEquals(0, composeRule.onAllNodesWithText("Jafar Nagar Branch").fetchSemanticsNodes().size)
    }
}
