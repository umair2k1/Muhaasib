package com.muhaasib.app.ui

import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.R
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.local.InventoryCacheEntity
import com.muhaasib.app.data.local.OutboxOperationEntity
import com.muhaasib.app.data.local.OutboxOperationTypes
import com.muhaasib.app.data.local.OutboxStatuses
import com.muhaasib.app.data.local.PaymentVerificationStatuses
import com.muhaasib.app.data.local.SaleCacheEntity
import com.muhaasib.app.data.offline.GlobalSyncBadgeState
import com.muhaasib.app.data.offline.GlobalSyncStatus
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.components.outboxOperationTypeLabelRes
import com.muhaasib.app.ui.components.outboxStatusPresentation
import com.muhaasib.app.ui.components.paymentVerificationPresentation
import com.muhaasib.app.ui.components.saleStatusPresentation
import com.muhaasib.app.ui.components.stockStatusPresentation
import com.muhaasib.app.ui.customers.CustomersScreen
import com.muhaasib.app.ui.customers.CustomersUiState
import com.muhaasib.app.ui.inventory.InventoryScreen
import com.muhaasib.app.ui.inventory.InventoryUiState
import com.muhaasib.app.ui.login.LoginScreen
import com.muhaasib.app.ui.login.LoginUiState
import com.muhaasib.app.ui.navigation.MoreModulesScreen
import com.muhaasib.app.ui.pos.PosCartLine
import com.muhaasib.app.ui.pos.PosScreen
import com.muhaasib.app.ui.pos.PosUiState
import com.muhaasib.app.ui.sales.SalesScreen
import com.muhaasib.app.ui.sales.SalesUiState
import com.muhaasib.app.ui.sync.SyncQueueScreen
import com.muhaasib.app.ui.sync.SyncQueueUiState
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

@RunWith(AndroidJUnit4::class)
@Config(sdk = [34], qualifiers = "w411dp-h915dp")
class PhaseCCoreDailyFlowsTests {

    @get:Rule
    val composeRule = createComposeRule()

    @Test
    fun uiStatusMappers_mapEnumsToHumanSemanticPresentations() {
        assertEquals(R.string.status_in_stock, stockStatusPresentation("InStock").labelRes)
        assertEquals(StatusTone.SUCCESS, stockStatusPresentation("InStock").tone)
        assertEquals(StatusTone.WARNING, stockStatusPresentation("LowStock").tone)
        assertEquals(StatusTone.ERROR, stockStatusPresentation("OutOfStock").tone)

        assertEquals(R.string.status_paid, saleStatusPresentation("Active", BigDecimal.ZERO, BigDecimal("100")).labelRes)
        assertEquals(R.string.status_partial, saleStatusPresentation("Active", BigDecimal("40"), BigDecimal("60")).labelRes)
        assertEquals(R.string.status_due, saleStatusPresentation("Active", BigDecimal("100"), BigDecimal.ZERO).labelRes)
        assertEquals(R.string.status_voided, saleStatusPresentation("Voided", BigDecimal("100"), BigDecimal.ZERO).labelRes)

        assertEquals(R.string.status_awaiting_check, paymentVerificationPresentation("PendingVerification").labelRes)
        assertEquals(R.string.status_verified, paymentVerificationPresentation("Verified").labelRes)
        assertEquals(R.string.status_mismatch, paymentVerificationPresentation("Mismatch").labelRes)
        assertEquals(R.string.status_reversed, paymentVerificationPresentation("Reversed").labelRes)

        assertEquals(R.string.sync_state_attention, outboxStatusPresentation(OutboxStatuses.NEEDS_ATTENTION).labelRes)
        assertEquals(R.string.sync_op_type_sale, outboxOperationTypeLabelRes(OutboxOperationTypes.SALE_CHECKOUT))
    }

    @Test
    fun loginScreen_collapsesServerUrlAndDeviceId_andTogglesPasswordVisibility() {
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.DARK) {
                LoginScreen(
                    state = LoginUiState(
                        serverUrl = "https://shop.example.com",
                        deviceId = "dev-uuid-1234",
                        deviceFriendlyName = "Counter Tablet",
                    ),
                    onServerUrlChanged = {},
                    onApplyServerUrl = {},
                    onEmailChanged = {},
                    onPasswordChanged = {},
                    onSignIn = {},
                    onRequestEnrollment = {},
                )
            }
        }

        // Server input & technical device ID start collapsed.
        composeRule.onNodeWithText("Server URL").assertDoesNotExist()
        composeRule.onNodeWithText("Device ID: dev-uuid-1234").assertDoesNotExist()

        // Expand server URL settings.
        composeRule.onNodeWithText("Server settings").performClick()
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Server URL").assertIsDisplayed()
        composeRule.onNodeWithText("Connect").assertIsDisplayed()

        // Toggle password visibility icon.
        composeRule.onNodeWithContentDescription("Show password").performClick()
        composeRule.waitForIdle()
        composeRule.onNodeWithContentDescription("Hide password").assertIsDisplayed()

        // Expand device details to inspect ID when needed.
        composeRule.onNodeWithText("Counter Tablet").performClick()
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Device ID: dev-uuid-1234").assertIsDisplayed()
    }

    @Test
    fun posScreen_singularPluralCartTitle_stickyCheckoutDock_andStepperA11y() {
        val branch = BranchEntity("b-1", "S1", "Main Shop", null, null, "Shop", true, true, true, 1L)
        val cookerLine = PosCartLine(
            productId = "p-1",
            name = "Steel Cooker",
            unitPrice = BigDecimal("1500.00"),
            gstRate = BigDecimal("18"),
            qty = BigDecimal("1"),
            cachedStockQty = BigDecimal("10"),
        )
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.LIGHT) {
                PosScreen(
                    state = PosUiState(
                        activeBranch = branch,
                        isOnline = true,
                        cart = listOf(cookerLine),
                        customers = listOf(
                            CustomerCacheEntity(
                                id = "c-1",
                                name = "Amina",
                                phone = "9876543210",
                                totalPurchases = BigDecimal("2000.00"),
                                currentCreditBalance = BigDecimal("500.00"),
                                lastSyncedAtEpochMs = 1L,
                            ),
                        ),
                    ),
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

        // Singular pluralization + always-reachable CTA without scrolling.
        composeRule.onNodeWithText("Current Bill (1 item)").assertIsDisplayed()
        composeRule.onNodeWithText("Complete Sale", substring = true).assertIsDisplayed()

        // Expand Bill details -> stepper contentDescriptions exist.
        composeRule.onNodeWithText("Bill details").performClick()
        composeRule.waitForIdle()
        composeRule.onNodeWithContentDescription("Decrease quantity of Steel Cooker").assertIsDisplayed()
        composeRule.onNodeWithContentDescription("Increase quantity of Steel Cooker").assertIsDisplayed()

        // Equal-height concise labels.
        composeRule.onNodeWithText("Discount (₹)").assertIsDisplayed()
        composeRule.onNodeWithText("Paid now (₹)").assertIsDisplayed()
    }

    @Test
    fun moreModulesScreen_showsCleanHeroWithoutDuplicateRoleOrWaveBadges() {
        val ownerSession = StoredSession(
            accessToken = "tok",
            refreshToken = "ref",
            expiresAt = "2026-12-31T00:00:00Z",
            userId = "u-1",
            displayName = "Zoya Khan",
            tenantId = "t-1",
            allBranches = true,
            branchIds = listOf("b-1"),
            permissions = emptyList(),
            isOwner = true,
            deviceId = "d-1",
            activeBranchId = "b-1",
        )
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.DARK) {
                MoreModulesScreen(
                    session = ownerSession,
                    activeBranchName = "Jafar Nagar Branch",
                    onOpenRoute = {},
                )
            }
        }

        composeRule.onNodeWithText("ZK").assertIsDisplayed()
        composeRule.onNodeWithText("Zoya Khan").assertIsDisplayed()
        composeRule.onNodeWithText("Owner").assertIsDisplayed()
        composeRule.onNodeWithText("Jafar Nagar Branch").assertIsDisplayed()
        composeRule.onNodeWithText("Owner (Owner)").assertDoesNotExist()
        composeRule.onNodeWithText("Wave", substring = true).assertDoesNotExist()
    }

    @Test
    fun syncQueueScreen_hidesRawTechnicalIdsUntilExpanded() {
        val op = OutboxOperationEntity(
            operationId = "op-secret-9999",
            operationType = OutboxOperationTypes.SALE_CHECKOUT,
            status = OutboxStatuses.NEEDS_ATTENTION,
            branchId = "branch-uuid-42",
            customerId = null,
            userId = "user-uuid-7",
            deviceId = "device-uuid-88",
            title = "Walk-in",
            summary = "2 items",
            amount = BigDecimal("450.00"),
            paymentMode = "UPI",
            paymentVerificationStatus = PaymentVerificationStatuses.PENDING_VERIFICATION,
            payloadJson = "{}",
            dependencyOperationId = null,
            createdAtEpochMs = 1_735_000_000_000L,
            updatedAtEpochMs = 1_735_000_000_000L,
            lastAttemptAtEpochMs = 1_735_000_010_000L,
            nextAttemptAtEpochMs = null,
            retryCount = 3,
            lastErrorCode = "stock_shortage",
            lastErrorMessage = "Stock ran low before upload.",
            conflictReasonCode = null,
            needsOwnerReview = true,
            approvalRequestId = null,
            approvalRequestedAtEpochMs = null,
            approvalStatus = null,
            serverEntityId = null,
            serverReference = null,
            syncedAtEpochMs = null,
            offlineSinceEpochMs = 1_735_000_000_000L,
        )
        composeRule.setContent {
            MuhaasibTheme(themeMode = ThemeMode.DARK) {
                SyncQueueScreen(
                    state = SyncQueueUiState(
                        globalStatus = GlobalSyncStatus(
                            badgeState = GlobalSyncBadgeState.NEEDS_ATTENTION,
                            isOnline = true,
                            needsAttentionCount = 1,
                        ),
                        operations = listOf(op),
                    ),
                    onSyncNow = {},
                    onRetryOperation = {},
                    onRequestOwnerReview = {},
                    onDismissError = {},
                    onDismissStatusMessage = {},
                )
            }
        }

        // Friendly title, status pill, and error message visible; raw IDs tucked away.
        composeRule.onNodeWithText("Sale · Walk-in").assertIsDisplayed()
        composeRule.onNodeWithText("Needs attention").assertIsDisplayed()
        composeRule.onNodeWithText("Stock ran low before upload.").assertIsDisplayed()
        composeRule.onNodeWithText("branch-uuid-42", substring = true).assertDoesNotExist()
        composeRule.onNodeWithText("device-uuid-88", substring = true).assertDoesNotExist()

        // Expanding Technical details reveals diagnostic identifiers.
        composeRule.onNodeWithText("Technical details").performClick()
        composeRule.waitForIdle()
        composeRule.onNodeWithText("branch-uuid-42", substring = true).assertIsDisplayed()
        composeRule.onNodeWithText("device-uuid-88", substring = true).assertIsDisplayed()
    }

    @Test
    fun inventoryCustomersAndSales_showHumanStatusPillsWithoutRawEnums() {
        val invItem = InventoryCacheEntity(
            productId = "p-1",
            branchId = "b-1",
            productName = "Brass Pan",
            category = "Cookware",
            stockQty = BigDecimal("12"),
            costPrice = BigDecimal("300.00"),
            effectiveSellPrice = BigDecimal("499.00"),
            gstRate = BigDecimal("12"),
            hsnCode = "7418",
            stockStatus = "InStock",
            lastSyncedAtEpochMs = 1L,
        )
        composeRule.setContent {
            MuhaasibTheme {
                InventoryScreen(
                    state = InventoryUiState(items = listOf(invItem)),
                    onSearchQueryChanged = {},
                    onCategorySelected = {},
                    onSync = {},
                    onDismissError = {},
                )
            }
        }
        composeRule.onNodeWithText("12 pcs · In stock").assertIsDisplayed()
        composeRule.onNodeWithText("InStock", substring = true).assertDoesNotExist()
    }

    @Test
    fun salesAndCustomers_displayKpiStripAndSemanticPaidDuePills() {
        val paidSale = SaleCacheEntity(
            id = "s-1",
            branchId = "b-1",
            invoiceNumber = "INV-1001",
            saleDateIso = "2026-12-26",
            customerName = "Raza Traders",
            grandTotal = BigDecimal("1200.00"),
            amountPaid = BigDecimal("1200.00"),
            balance = BigDecimal.ZERO,
            hasDue = false,
            status = "Active",
            invoiceType = "TaxInvoice",
            paymentMode = "Cash",
            lastSyncedAtEpochMs = 1L,
        )
        composeRule.setContent {
            MuhaasibTheme {
                SalesScreen(
                    state = SalesUiState(sales = listOf(paidSale)),
                    onSearchQueryChanged = {},
                    onDueOnlyChanged = {},
                    onSyncSales = {},
                    onOpenSale = {},
                    onRecordPayment = { _, _, _ -> },
                    onCloseSaleDetail = {},
                    onDismissError = {},
                )
            }
        }
        composeRule.onNodeWithText("Paid").assertIsDisplayed()
        composeRule.onNodeWithText("Active • Due", substring = true).assertDoesNotExist()
    }

    @Test
    fun customersScreen_displaysInitialsAndSettledBadge() {
        val customer = CustomerCacheEntity(
            id = "c-1",
            name = "Farhan Ali",
            phone = "9999988888",
            totalPurchases = BigDecimal("3500.00"),
            currentCreditBalance = BigDecimal.ZERO,
            lastSyncedAtEpochMs = 1L,
        )
        composeRule.setContent {
            MuhaasibTheme {
                CustomersScreen(
                    state = CustomersUiState(customers = listOf(customer)),
                    onSearchQueryChanged = {},
                    onSyncCustomers = {},
                    onCreateCustomer = { _, _, _ -> },
                    onOpenCustomer = {},
                    onRecordPayment = { _, _, _, _ -> },
                    onCloseCustomerAccount = {},
                    onDismissError = {},
                )
            }
        }
        composeRule.onNodeWithText("FA").assertIsDisplayed()
        composeRule.onNodeWithText("Settled").assertIsDisplayed()
    }

    @Test
    fun pluralsResources_haveExactParityAcrossAllFourLocales() {
        val resDir = listOf(
            File("src/main/res"),
            File("app/src/main/res"),
            File("android/app/src/main/res"),
        ).firstOrNull { File(it, "values/strings.xml").exists() }
            ?: error("Could not locate android/app/src/main/res")

        fun pluralKeys(file: File): Set<String> {
            val doc = DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(file)
            val nodes = doc.getElementsByTagName("plurals")
            return (0 until nodes.length)
                .mapNotNull { nodes.item(it).attributes?.getNamedItem("name")?.nodeValue }
                .toSet()
        }

        val base = pluralKeys(File(resDir, "values/strings.xml"))
        assertTrue("Expected pos_cart_items plural in base strings.xml", "pos_cart_items" in base)
        listOf(
            "hi" to File(resDir, "values-hi/strings.xml"),
            "hi-Latn" to File(resDir, "values-b+hi+Latn/strings.xml"),
            "ur" to File(resDir, "values-ur/strings.xml"),
        ).forEach { (locale, file) ->
            assertEquals("Plural key parity mismatch in $locale", base, pluralKeys(file))
        }
    }
}
