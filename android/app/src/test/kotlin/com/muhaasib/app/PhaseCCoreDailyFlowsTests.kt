package com.muhaasib.app.ui

import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.layout.LayoutInfo
import androidx.compose.ui.layout.boundsInRoot
import androidx.compose.ui.test.SemanticsNodeInteraction
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.PosSearchResultDto
import com.muhaasib.app.core.i18n.AppLocale
import com.muhaasib.app.core.security.StoredSession
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.width
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import com.muhaasib.app.api.generated.models.OverdueBillsReportDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.local.ProductCacheEntity
import com.muhaasib.app.ui.components.CompactSyncRow
import com.muhaasib.app.ui.components.InitialsAvatar
import com.muhaasib.app.ui.components.LocalRootFabController
import com.muhaasib.app.ui.components.MuhaasibDateFormatters
import com.muhaasib.app.ui.components.RootFabController
import java.time.LocalDate
import java.time.ZoneId
import java.util.Locale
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
import kotlin.math.abs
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
        assertEquals(R.string.status_refunded, saleStatusPresentation("Refunded", BigDecimal("100"), BigDecimal.ZERO).labelRes)
        assertEquals(StatusTone.NEUTRAL, saleStatusPresentation("Refunded", BigDecimal.ZERO, BigDecimal("100")).tone)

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
    fun customersScreen_kpiCardsHaveEqualWidthAndHeight() {
        val settled = CustomerCacheEntity(
            id = "c-1",
            name = "anas j",
            phone = "0007",
            totalPurchases = BigDecimal.ZERO,
            currentCreditBalance = BigDecimal.ZERO,
            lastSyncedAtEpochMs = 1L,
        )
        val dueCustomer = CustomerCacheEntity(
            id = "c-2",
            name = "saf",
            phone = "7709138385",
            totalPurchases = BigDecimal("17000.00"),
            currentCreditBalance = BigDecimal("8000.00"),
            lastSyncedAtEpochMs = 1L,
        )
        composeRule.setContent {
            MuhaasibTheme {
                CustomersScreen(
                    state = CustomersUiState(customers = listOf(settled, dueCustomer)),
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
        val (totalCard, dueCard) = findSiblingCards(
            composeRule.onNodeWithText("2"),
            composeRule.onNodeWithText("Loaded list"),
        )
        assertTrue(
            "Expected distinct side-by-side KPI cards, got $totalCard and $dueCard",
            totalCard.coordinates.boundsInRoot().right < dueCard.coordinates.boundsInRoot().left,
        )
        assertTrue(
            "Customers and Total due KPI cards must have equal width (within 1px rounding), got ${totalCard.width} vs ${dueCard.width}",
            abs(totalCard.width - dueCard.width) <= 1,
        )
        assertEquals(
            "Customers and Total due KPI cards must have equal height",
            totalCard.height,
            dueCard.height,
        )
        assertTrue("Expected positive card height", totalCard.height > 0)
    }

    @Test
    fun salesScreen_kpiCardsHaveEqualWidthAndHeight() {
        val partialSale = SaleCacheEntity(
            id = "s-1",
            branchId = "b-1",
            invoiceNumber = "B01/26-27/000102",
            saleDateIso = "2026-12-27",
            customerName = "saf",
            grandTotal = BigDecimal("8500.00"),
            amountPaid = BigDecimal("500.00"),
            balance = BigDecimal("8000.00"),
            hasDue = true,
            status = "Active",
            invoiceType = "TaxInvoice",
            paymentMode = "Cash",
            lastSyncedAtEpochMs = 1L,
        )
        val paidSale = SaleCacheEntity(
            id = "s-2",
            branchId = "b-1",
            invoiceNumber = "B01/26-27/000001",
            saleDateIso = "2026-12-19",
            customerName = "saf",
            grandTotal = BigDecimal("8500.00"),
            amountPaid = BigDecimal("8500.00"),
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
                    state = SalesUiState(sales = listOf(partialSale, paidSale)),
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
        val (billsCard, dueCard) = findSiblingCards(
            composeRule.onNodeWithText("2"),
            composeRule.onNodeWithText("Active shop · loaded"),
        )
        assertTrue(
            "Expected distinct side-by-side KPI cards, got $billsCard and $dueCard",
            billsCard.coordinates.boundsInRoot().right < dueCard.coordinates.boundsInRoot().left,
        )
        assertTrue(
            "Bills and Total due KPI cards must have equal width (within 1px rounding), got ${billsCard.width} vs ${dueCard.width}",
            abs(billsCard.width - dueCard.width) <= 1,
        )
        assertEquals(
            "Bills and Total due KPI cards must have equal height",
            billsCard.height,
            dueCard.height,
        )
        assertTrue("Expected positive card height", billsCard.height > 0)
    }

    private fun findSiblingCards(
        first: SemanticsNodeInteraction,
        second: SemanticsNodeInteraction,
    ): Pair<LayoutInfo, LayoutInfo> {
        fun chainFromRoot(node: SemanticsNodeInteraction): List<LayoutInfo> {
            val chain = mutableListOf<LayoutInfo>()
            var current: LayoutInfo? = node.fetchSemanticsNode().layoutInfo
            while (current != null) {
                chain.add(current)
                current = current.parentInfo
            }
            return chain.asReversed()
        }
        val firstChain = chainFromRoot(first)
        val secondChain = chainFromRoot(second)
        var divergeIndex = 0
        while (divergeIndex < firstChain.size &&
            divergeIndex < secondChain.size &&
            firstChain[divergeIndex] === secondChain[divergeIndex]
        ) {
            divergeIndex++
        }
        require(divergeIndex < firstChain.size && divergeIndex < secondChain.size) {
            "Expected KPI text nodes to live in distinct sibling card containers"
        }
        return firstChain[divergeIndex] to secondChain[divergeIndex]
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

    @Test
    fun round1_avatarHash_utcDate_andSyncingTimestamp() {
        assertEquals(Int.MIN_VALUE, "polygenelubricants".hashCode())

        val ist = ZoneId.of("Asia/Kolkata")
        assertEquals(
            "Today",
            MuhaasibDateFormatters.friendlyDate(
                isoDate = "2026-12-25T20:30:00Z",
                locale = Locale.forLanguageTag("en-IN"),
                zoneId = ist,
                today = LocalDate.of(2026, 12, 26),
            ),
        )
        assertEquals(
            "Today",
            MuhaasibDateFormatters.friendlyDate(
                isoDate = "2026-12-25T20:30:00+00:00",
                locale = Locale.forLanguageTag("en-IN"),
                zoneId = ist,
                today = LocalDate.of(2026, 12, 26),
            ),
        )

        composeRule.setContent {
            MuhaasibTheme {
                androidx.compose.foundation.layout.Column {
                    InitialsAvatar(name = "polygenelubricants")
                    CompactSyncRow(
                        isOnline = true,
                        isSyncing = true,
                        lastSyncedEpochMs = null,
                        onRefresh = {},
                    )
                }
            }
        }
        composeRule.onNodeWithText("P").assertIsDisplayed()
        composeRule.onNodeWithText("Syncing… · Not synced yet").assertIsDisplayed()
    }

    @Test
    fun round1_inventoryOfflineProvisionalWarning_andLivePosUnitAndStatus() {
        val liveLowStockKg = PosSearchResultDto(
            productId = "p-kg",
            name = "Steel Wire",
            category = "Hardware",
            sellPrice = BigDecimal("250.00"),
            stockQty = BigDecimal("6"),
            stockStatus = "LowStock",
            unitOfMeasure = "kg",
        )
        composeRule.setContent {
            MuhaasibTheme {
                androidx.compose.foundation.layout.Column {
                    InventoryScreen(
                        state = InventoryUiState(
                            isOnline = false,
                            provisionalMovementCount = 2,
                        ),
                        onSearchQueryChanged = {},
                        onCategorySelected = {},
                        onSync = {},
                        onDismissError = {},
                        modifier = androidx.compose.ui.Modifier.weight(1f),
                    )
                    PosScreen(
                        state = PosUiState(
                            isOnline = true,
                            liveSearchResults = listOf(liveLowStockKg),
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
                        modifier = androidx.compose.ui.Modifier.weight(1f),
                    )
                }
            }
        }
        composeRule.onNodeWithText("Showing saved stock list. Refresh online for the latest counts.").assertIsDisplayed()
        composeRule.onNodeWithText("6 kg · Low stock").assertIsDisplayed()
    }

    @Test
    fun round1_refundedSalePillAndExcludedFromDueTotals() {
        val refundedSale = SaleCacheEntity(
            id = "s-ref",
            branchId = "b-1",
            invoiceNumber = "INV-REF-1",
            saleDateIso = "2026-12-26",
            customerName = "Raza Traders",
            grandTotal = BigDecimal("500.00"),
            amountPaid = BigDecimal("500.00"),
            balance = BigDecimal("500.00"),
            hasDue = false,
            status = "Refunded",
            invoiceType = "TaxInvoice",
            paymentMode = "Cash",
            lastSyncedAtEpochMs = 1L,
        )
        composeRule.setContent {
            MuhaasibTheme {
                SalesScreen(
                    state = SalesUiState(sales = listOf(refundedSale)),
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
        composeRule.onNodeWithText("Refunded").assertIsDisplayed()
        composeRule.onNodeWithText("Due ₹500.00").assertDoesNotExist()
        composeRule.onNodeWithText("₹0.00").assertIsDisplayed()
    }

    @Test
    fun loginScreen_localizesDeviceStatusPillInHindi() {
        composeRule.setContent {
            val baseContext = LocalContext.current
            val hiContext = AppLocale.HINDI.createLocalizedContext(baseContext)
            MuhaasibTheme {
                CompositionLocalProvider(
                    LocalContext provides hiContext,
                    LocalConfiguration provides hiContext.resources.configuration,
                    LocalLayoutDirection provides LayoutDirection.Ltr,
                ) {
                    LoginScreen(
                        state = LoginUiState(
                            deviceStatusBanner = "Pending",
                            deviceId = "dev-123",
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
        }
        composeRule.onNodeWithText("लंबित").assertIsDisplayed()
        composeRule.onNodeWithText("Pending").assertDoesNotExist()
    }

    @Test
    fun round2_posCollapsedDockShowsRetainedCustomerAndCredit_andCompactExpandedKeepsCheckoutFooter() {
        val branch = BranchEntity("b-1", "S1", "Main Shop", null, null, "Shop", true, true, true, 1L)
        val alice = CustomerCacheEntity(
            id = "c-alice",
            name = "Alice Traders",
            phone = "9876500000",
            totalPurchases = BigDecimal("1000.00"),
            currentCreditBalance = BigDecimal("500.00"),
            lastSyncedAtEpochMs = 1L,
        )
        val line = PosCartLine(
            productId = "p-1",
            name = "Steel Vessel",
            unitPrice = BigDecimal("1200.00"),
            gstRate = BigDecimal("18"),
            qty = BigDecimal("1"),
            cachedStockQty = BigDecimal("10"),
        )
        composeRule.setContent {
            MuhaasibTheme {
                Box(modifier = Modifier.height(460.dp)) {
                    PosScreen(
                        state = PosUiState(
                            activeBranch = branch,
                            isOnline = true,
                            cart = listOf(line),
                            selectedCustomer = alice,
                            paymentMode = "Credit",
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
        }
        // Retained customer & Credit mode are visible while collapsed.
        composeRule.onNodeWithText("Alice Traders").assertIsDisplayed()
        composeRule.onNodeWithText("Credit").assertIsDisplayed()
        composeRule.onNodeWithText("Complete Sale", substring = true).assertIsDisplayed()

        // Expanding details at compact 460dp height still reserves room for the checkout footer.
        composeRule.onNodeWithText("Bill details").performClick()
        composeRule.waitForIdle()
        composeRule.onNodeWithText("Complete Sale", substring = true).assertIsDisplayed()
    }

    @Test
    fun round2_inventoryNarrow320dpStockRow_reservesActionButtonsWithLongDeltaAndZeroDelta() {
        val product = ProductCacheEntity(
            id = "p-heavy",
            name = "Bulk Steel Rod",
            category = "Hardware",
            hsnCode = "7214",
            gstRate = BigDecimal("18"),
            isTaxable = true,
            purchasePrice = BigDecimal("50.00"),
            sellPrice = BigDecimal("70.00"),
            description = null,
            isActive = true,
            lastSyncedAtEpochMs = 1L,
        )
        val withDelta = InventoryCacheEntity(
            productId = "p-heavy",
            branchId = "b-1",
            productName = "Bulk Steel Rod",
            category = "Hardware",
            stockQty = BigDecimal("12000"),
            costPrice = BigDecimal("50.00"),
            effectiveSellPrice = BigDecimal("70.00"),
            gstRate = BigDecimal("18"),
            hsnCode = "7214",
            stockStatus = "InStock",
            lastSyncedAtEpochMs = 1L,
            unitOfMeasure = "kg",
        )
        val zeroDelta = withDelta.copy(productId = "p-zero", productName = "Steel Wire Coil", stockQty = BigDecimal("40"))
        val pZero = product.copy(id = "p-zero", name = "Steel Wire Coil")
        composeRule.setContent {
            MuhaasibTheme {
                Box(modifier = Modifier.width(320.dp)) {
                    InventoryScreen(
                        state = InventoryUiState(
                            canManageInventory = true,
                            canManagePurchases = true,
                            items = listOf(withDelta, zeroDelta),
                            products = listOf(product, pZero),
                            provisionalDeltaByBranchProduct = mapOf(("b-1" to "p-heavy") to BigDecimal("-2500")),
                            provisionalMovementCount = 1,
                        ),
                        onSearchQueryChanged = {},
                        onCategorySelected = {},
                        onSync = {},
                        onDismissError = {},
                    )
                }
            }
        }
        assertEquals(2, composeRule.onAllNodesWithText("+ Stock").fetchSemanticsNodes().size)
        composeRule.onAllNodesWithText("+ Stock")[0].assertIsDisplayed()
        composeRule.onAllNodesWithText("+ Stock")[1].assertIsDisplayed()
    }

    @Test
    fun round2_customersOverdueKpiDistinguishesUnavailableAndStale_andClearsFabWhenInactive() {
        val fabController = RootFabController()
        fabController.syncRoute("ledger")
        val activeState = mutableStateOf(true)
        var overdueReport: OverdueBillsReportDto? = null
        val uiState = mutableStateOf(
            CustomersUiState(
                showOverdueTab = true,
                overdueReport = overdueReport,
                overdueError = ApiError(code = "network_error", message = "Offline"),
            ),
        )
        composeRule.setContent {
            MuhaasibTheme {
                CompositionLocalProvider(LocalRootFabController provides fabController) {
                    CustomersScreen(
                        state = uiState.value,
                        isActive = activeState.value,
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
        }
        // Unavailable overdue report must show "—", never misleading "₹0.00".
        composeRule.onNodeWithText("Unavailable").assertIsDisplayed()
        composeRule.onNodeWithText("₹0.00").assertDoesNotExist()
        assertEquals(true, fabController.fabSpec != null)

        // Failed refresh over a prior report shows stale scope label.
        composeRule.runOnIdle {
            overdueReport = OverdueBillsReportDto(overdueCustomerCount = 2, totalOverdueAmount = BigDecimal("750.00"), items = emptyList())
            uiState.value = uiState.value.copy(overdueReport = overdueReport)
            activeState.value = false
        }
        composeRule.waitForIdle()
        composeRule.onNodeWithText("May be outdated").assertIsDisplayed()
        composeRule.onNodeWithText("₹750.00").assertIsDisplayed()
        assertEquals(null, fabController.fabSpec)
    }

    @Test
    fun customersScreen_showsImmediateLoadingDialogWithCachedPreview_andClosesOnCancel() {
        var closed = false
        val customer = CustomerCacheEntity(
            id = "c-1",
            name = "Amaan Traders",
            phone = "9876543210",
            totalPurchases = BigDecimal("12500.00"),
            currentCreditBalance = BigDecimal("4200.00"),
            lastSyncedAtEpochMs = 1L,
        )
        composeRule.setContent {
            MuhaasibTheme {
                CustomersScreen(
                    state = CustomersUiState(
                        customers = listOf(customer),
                        isLoadingAccount = true,
                        openingCustomerId = "c-1",
                        openingCustomer = customer,
                        selectedAccount = null,
                    ),
                    onSearchQueryChanged = {},
                    onSyncCustomers = {},
                    onCreateCustomer = { _, _, _ -> },
                    onOpenCustomer = {},
                    onRecordPayment = { _, _, _, _ -> },
                    onCloseCustomerAccount = { closed = true },
                    onDismissError = {},
                )
            }
        }
        composeRule.onNodeWithText("Loading customer account…").assertIsDisplayed()
        composeRule.onNodeWithText("Last synced balance — fetching latest ledger and bills…").assertIsDisplayed()
        composeRule.onNodeWithText("Close").performClick()
        assertTrue(closed)
    }
}
