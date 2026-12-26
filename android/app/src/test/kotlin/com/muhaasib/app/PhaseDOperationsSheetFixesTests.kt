package com.muhaasib.app.ui

import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.SheetState
import androidx.compose.material3.SheetValue
import androidx.compose.material3.Text
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.hasClickAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.compose.ui.test.performTextInput
import androidx.compose.ui.test.performTouchInput
import androidx.compose.ui.test.swipeDown
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.api.generated.models.ExpenseCategoryDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.data.repository.ExpenseDto
import com.muhaasib.app.data.repository.MonthlyExpenseTotalDto
import com.muhaasib.app.ui.approvals.ApprovalsFilterSheet
import com.muhaasib.app.ui.cash.ConfirmTransferSheet
import com.muhaasib.app.ui.cash.OpenDailyCashSessionSheet
import com.muhaasib.app.ui.cash.TransferConfirmationDraft
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.expenses.ExpensesScreen
import com.muhaasib.app.ui.expenses.ExpensesUiState
import com.muhaasib.app.ui.expenses.ExpensesFilterSheet
import com.muhaasib.app.ui.suppliers.SuppliersAndPurchasesScreen
import com.muhaasib.app.ui.suppliers.SuppliersTab
import com.muhaasib.app.ui.suppliers.SuppliersUiState
import com.muhaasib.app.ui.theme.MuhaasibTheme
import com.muhaasib.app.ui.theme.ThemeMode
import com.muhaasib.app.ui.transfers.CloseDiscrepancyDraft
import com.muhaasib.app.ui.transfers.CloseDiscrepancySheet
import com.muhaasib.app.ui.wasooli.VerifyDepositDraft
import com.muhaasib.app.ui.wasooli.VerifyDepositSheet
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.launch
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal

@OptIn(ExperimentalMaterial3Api::class)
@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h360dp")
class PhaseDOperationsSheetFixesTests {

    @get:Rule
    val composeRule = createComposeRule()

    @Test
    fun rememberGuardedModalSheetState_vetoesHiddenWhileBusy_andAllowsWhenIdle() {
        val busyState = mutableStateOf(true)
        var dismissCount = 0
        var capturedState: SheetState? = null
        var scope: CoroutineScope? = null

        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                scope = rememberCoroutineScope()
                val sheetState = rememberGuardedModalSheetState(isBusy = busyState.value)
                capturedState = sheetState
                ModalBottomSheet(
                    onDismissRequest = { if (!busyState.value) dismissCount++ },
                    sheetState = sheetState,
                ) {
                    Text("Busy Sheet Content")
                }
            }
        }

        composeRule.waitForIdle()
        val sheetState = capturedState!!
        assertEquals(SheetValue.Expanded, sheetState.currentValue)

        // Attempt to dismiss via drag and scrim tap while busy — Hidden transition must be vetoed.
        composeRule.onNodeWithText("Busy Sheet Content").performTouchInput { swipeDown() }
        composeRule.waitForIdle()
        assertEquals(SheetValue.Expanded, sheetState.currentValue)
        composeRule.onNodeWithText("Busy Sheet Content").assertIsDisplayed()
        assertEquals(0, dismissCount)

        composeRule.onNodeWithContentDescription("Close sheet").performClick()
        composeRule.waitForIdle()
        assertEquals(SheetValue.Expanded, sheetState.currentValue)
        composeRule.onNodeWithText("Busy Sheet Content").assertIsDisplayed()
        assertEquals(0, dismissCount)

        // Flip to idle — rememberUpdatedState must allow Hidden immediately.
        composeRule.runOnIdle { busyState.value = false }
        composeRule.waitForIdle()
        scope!!.launch { sheetState.hide() }
        composeRule.waitForIdle()
        assertEquals(SheetValue.Hidden, sheetState.currentValue)
    }

    @Test
    fun approvalsFilterSheet_keepsCloseFooterVisibleOnShortScreen() {
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                ApprovalsFilterSheet(
                    activeBranchCode = "SHOP1",
                    branchScoped = false,
                    selectedOperationType = null,
                    onSetBranchScoped = {},
                    onSelectOperationType = {},
                    onDismiss = {},
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNodeWithText("Close").assertIsDisplayed()
    }

    @Test
    fun expensesFilterSheet_scrollsManyCategoriesAndKeepsCloseFooterVisible() {
        val manyCategories = (1..24).map { idx ->
            ExpenseCategoryDto(id = "cat-$idx", name = "Category $idx", isActive = true)
        }
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                ExpensesFilterSheet(
                    branchScoped = true,
                    activeBranchName = "Main Shop",
                    selectedCategory = null,
                    categories = manyCategories,
                    showCategories = true,
                    onSetBranchScoped = {},
                    onSelectCategory = {},
                    onDismiss = {},
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNodeWithText("Close").assertIsDisplayed()
        composeRule.onNodeWithText("Category 24").performScrollTo().assertIsDisplayed()
    }

    @Test
    fun multilineCashAndTransferSheets_keepActionButtonsReachable() {
        val longNotes = (1..80).joinToString("\n") { "Note line $it" }
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                ConfirmTransferSheet(
                    draft = TransferConfirmationDraft(
                        fromAccount = FinancialAccountDto(id = "a1", name = "Main Cash", code = "CASH-1"),
                        toAccount = FinancialAccountDto(id = "a2", name = "Bank", code = "BANK-1"),
                        amount = BigDecimal("500.00"),
                        transferDate = "2026-12-26",
                        reference = "REF-1",
                        notes = longNotes,
                    ),
                    locale = java.util.Locale.ENGLISH,
                    todayLabel = "Today",
                    yesterdayLabel = "Yesterday",
                    isSubmitting = false,
                    actionError = null,
                    onDismissError = {},
                    onDismiss = {},
                    onConfirm = {},
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNodeWithText("Post Transfer").assertIsDisplayed()
        composeRule.onNodeWithText("Back").assertIsDisplayed()
    }

    @Test
    fun closeDiscrepancySheet_keepsActionsReachableWithLongReason() {
        val longReason = (1..60).joinToString("\n") { "Damaged box $it" }
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                CloseDiscrepancySheet(
                    draft = CloseDiscrepancyDraft(
                        transferId = "tr-1",
                        branchId = "br-1",
                        remainingInTransitQty = BigDecimal("3"),
                        reason = longReason,
                    ),
                    isSubmitting = false,
                    actionError = null,
                    onReasonChanged = {},
                    onSubmit = {},
                    onDiscardRetry = {},
                    onDismiss = {},
                    onDismissActionError = {},
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNode(hasText("Close Discrepancy") and hasClickAction()).assertIsDisplayed()
        composeRule.onNodeWithText("Cancel").assertIsDisplayed()
    }

    @Test
    fun expensesSummaryCard_hidesBreakdownWhenFiltered_andLabelsPartialLoadedScope() {
        val state = mutableStateOf(
            ExpensesUiState(
                fromDate = "2026-12-01",
                toDate = "2026-12-26",
                selectedCategoryFilter = "Maintenance",
                monthlyTotal = MonthlyExpenseTotalDto(year = 2026, month = 12, totalAmount = BigDecimal("5000.00")),
                expenses = listOf(
                    ExpenseDto(
                        id = "e1",
                        category = "Maintenance",
                        description = "AC Repair",
                        amount = BigDecimal("500.00"),
                        expenseDate = "2026-12-10",
                        paymentMode = "Cash",
                    ),
                ),
                totalCount = 1,
            ),
        )

        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                ExpensesScreen(
                    state = state.value,
                    activeBranchName = "Main Shop",
                    onSelectTab = {},
                    onSelectStatusFilter = {},
                    onSetBranchScoped = {},
                    onSetCategoryFilter = {},
                    onApplyDateRange = { _, _ -> },
                    onRefresh = {},
                    onLoadMore = {},
                    onOpenCreateDialog = {},
                    onOpenCreateFromApproval = {},
                    onDismissCreateDialog = {},
                    onDraftDescriptionChanged = {},
                    onDraftAmountChanged = {},
                    onDraftCategoryChanged = { _, _ -> },
                    onDraftDateChanged = {},
                    onDraftPaymentModeChanged = {},
                    onDraftPaymentAccountChanged = {},
                    onDraftNotesChanged = {},
                    onDraftApprovalReasonChanged = {},
                    onDraftAttachmentSelected = {},
                    onDraftAttachmentError = {},
                    onSubmitCreateExpense = {},
                    onSubmitApprovalRequest = {},
                    onOpenExpenseDetail = {},
                    onCloseExpenseDetail = {},
                    onUploadDetailAttachment = {},
                    onRetryDetailAttachmentUpload = {},
                    onDismissDetailAttachmentError = {},
                    onOpenCreateCategoryDialog = {},
                    onOpenEditCategoryDialog = {},
                    onDismissCategoryDialog = {},
                    onCategoryNameChanged = {},
                    onSubmitCategoryDialog = {},
                    onToggleCategoryActive = {},
                    onDismissError = {},
                    onDismissActionError = {},
                )
            }
        }

        composeRule.waitForIdle()
        // Category-filtered list must NOT show "Maintenance 100%" next to full-month ₹5,000.00 total.
        assertEquals(0, composeRule.onAllNodesWithText("Maintenance 100%").fetchSemanticsNodes().size)

        // Unfiltered partial list shows explicit loaded-list scope caption.
        composeRule.runOnIdle {
            state.value = state.value.copy(selectedCategoryFilter = null)
        }
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Loaded list").assertIsDisplayed()
        composeRule.onNodeWithText("Maintenance 100%").assertIsDisplayed()

        // Changing totalCount (hasMore) while expenses and monthlyTotal remain equal must update the scope label.
        composeRule.runOnIdle {
            state.value = state.value.copy(
                monthlyTotal = MonthlyExpenseTotalDto(year = 2026, month = 12, totalAmount = BigDecimal("500.00")),
                totalCount = 1,
            )
        }
        composeRule.waitForIdle()
        assertEquals(0, composeRule.onAllNodesWithText("Loaded list").fetchSemanticsNodes().size)

        composeRule.runOnIdle {
            state.value = state.value.copy(totalCount = 2)
        }
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Loaded list").assertIsDisplayed()

        composeRule.runOnIdle {
            state.value = state.value.copy(totalCount = 1)
        }
        composeRule.waitForIdle()
        assertEquals(0, composeRule.onAllNodesWithText("Loaded list").fetchSemanticsNodes().size)
    }

    @Test
    @Config(qualifiers = "w411dp-h240dp")
    fun closeDiscrepancySheet_keepsRecoveryAndRetryControlsReachableAtImeHeight() {
        val longReason = (1..60).joinToString("\n") { "Damaged box $it" }
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                CloseDiscrepancySheet(
                    draft = CloseDiscrepancyDraft(
                        transferId = "tr-1",
                        branchId = "br-1",
                        remainingInTransitQty = BigDecimal("3"),
                        reason = longReason,
                        isLockedForRetry = true,
                    ),
                    isSubmitting = false,
                    actionError = null,
                    onReasonChanged = {},
                    onSubmit = {},
                    onDiscardRetry = {},
                    onDismiss = {},
                    onDismissActionError = {},
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNodeWithText("Discard Retry").assertIsDisplayed()
        composeRule.onNodeWithText("Cancel").assertIsDisplayed()
        composeRule.onNodeWithText("Retry Pending Request").assertIsDisplayed()
    }

    @Test
    @Config(qualifiers = "w411dp-h240dp")
    fun verifyDepositSheet_keepsRecoveryAndRetryControlsReachableAtImeHeight() {
        val longNotes = (1..60).joinToString("\n") { "Deposit note $it" }
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                VerifyDepositSheet(
                    draft = VerifyDepositDraft(
                        depositId = "dep-1",
                        workerDisplayName = "Amina",
                        branchId = "br-1",
                        declaredAmount = BigDecimal("1000.00"),
                        rowVersion = 1,
                        verifiedAmountText = "900.00",
                        notes = longNotes,
                        isLockedForRetry = true,
                    ),
                    isSubmitting = false,
                    onUpdate = {},
                    onDismiss = {},
                    onDiscardRetry = {},
                    onSubmit = {},
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNodeWithText("Discard").assertIsDisplayed()
        composeRule.onNodeWithText("Cancel").assertIsDisplayed()
        composeRule.onNodeWithText("Retry").assertIsDisplayed()
    }

    @Test
    @Config(qualifiers = "w411dp-h240dp")
    fun openDailyCashSessionSheet_keepsSubmitAndCancelReachableWithFocusedMultilineInput() {
        val longNotes = (1..40).joinToString("\n") { "Opening note $it" }
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                OpenDailyCashSessionSheet(
                    branchLabel = "Main Shop",
                    isSubmitting = false,
                    actionError = null,
                    onDismissError = {},
                    onDismiss = {},
                    onSubmit = { _, _, _ -> },
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNodeWithText("Notes").performClick().performTextInput(longNotes)
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Cancel").assertIsDisplayed()
        composeRule.onNode(hasText("Open Day") and hasClickAction()).assertIsDisplayed()
    }

    @Test
    @Config(qualifiers = "w411dp-h915dp")
    fun suppliersEmptyState_showsSupplierSpecificGuidance() {
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                SuppliersAndPurchasesScreen(
                    state = SuppliersUiState(activeTab = SuppliersTab.SUPPLIERS),
                    activeBranchName = "Main Shop",
                    onSelectTab = {},
                    onRefreshAll = {},
                    onSyncProducts = {},
                    onSupplierSearchChanged = {},
                    onSearchSuppliers = {},
                    onLoadMoreSuppliers = {},
                    onOpenCreateSupplier = {},
                    onOpenEditSupplier = {},
                    onUpdateSupplierForm = {},
                    onDismissSupplierForm = {},
                    onSubmitSupplierForm = {},
                    onOpenSupplierDetail = {},
                    onCloseSupplierDetail = {},
                    onSetLedgerTypeFilter = {},
                    onLoadMoreSupplierTxns = {},
                    onOpenRecordTransaction = {},
                    onUpdateTransactionDraft = {},
                    onDismissTransactionDialog = {},
                    onDiscardTransactionRetry = {},
                    onSubmitTransaction = {},
                    onRequestTransactionApproval = {},
                    onSetPurchaseBranchScoped = {},
                    onSetPurchaseClassificationFilter = {},
                    onLoadMorePurchases = {},
                    onOpenNewPurchase = {},
                    onUpdatePurchaseDraft = {},
                    onSetPurchaseDraftAttachment = { _, _, _, _ -> },
                    onReportAttachmentError = {},
                    onDismissPurchaseDialog = {},
                    onDiscardPurchaseRetry = {},
                    onSubmitPurchase = {},
                    onRequestPurchaseApproval = {},
                    onOpenPurchaseDetail = {},
                    onClosePurchaseDetail = {},
                    onUploadDetailAttachment = { _, _, _, _ -> },
                    onRetryDetailAttachment = {},
                    onOpenReclassifyDialog = {},
                    onUpdateReclassifyDraft = {},
                    onDismissReclassifyDialog = {},
                    onSubmitReclassify = {},
                    onSelectReturnsSupplier = {},
                    onRefreshReturns = {},
                    onOpenCreateReturn = {},
                    onUpdateReturnDraft = {},
                    onAddReturnLine = {},
                    onRemoveReturnLine = {},
                    onUpdateReturnLine = { _, _ -> },
                    onDismissReturnDialog = {},
                    onSubmitReturn = {},
                    onPrintReturnNotePdf = {},
                    onArchiveReturnNotePdf = {},
                    onDismissSuppliersError = {},
                    onDismissSupplierDetailError = {},
                    onDismissPurchasesError = {},
                    onDismissPurchaseDetailError = {},
                    onDismissReturnsError = {},
                    onDismissActionError = {},
                )
            }
        }

        composeRule.waitForIdle()
        composeRule.onNodeWithText("Try a different search or tap + to add a supplier.").assertIsDisplayed()
        assertEquals(
            0,
            composeRule.onAllNodesWithText(
                "All supplier returns (PayableDeduction, PendingCredit, and CashRefund) load from server history.",
            ).fetchSemanticsNodes().size,
        )
    }
}
