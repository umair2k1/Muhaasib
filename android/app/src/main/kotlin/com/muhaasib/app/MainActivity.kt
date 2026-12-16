package com.muhaasib.app

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ReceiptLong
import androidx.compose.material.icons.filled.AdminPanelSettings
import androidx.compose.material.icons.filled.Inventory2
import androidx.compose.material.icons.filled.People
import androidx.compose.material.icons.filled.PointOfSale
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.stringResource
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.muhaasib.app.ui.customers.CustomersScreen
import com.muhaasib.app.ui.customers.CustomersViewModel
import com.muhaasib.app.ui.inventory.InventoryScreen
import com.muhaasib.app.ui.inventory.InventoryViewModel
import com.muhaasib.app.ui.login.LoginScreen
import com.muhaasib.app.ui.login.LoginViewModel
import com.muhaasib.app.ui.pos.PosScreen
import com.muhaasib.app.ui.pos.PosViewModel
import com.muhaasib.app.ui.sales.SalesScreen
import com.muhaasib.app.ui.sales.SalesViewModel
import com.muhaasib.app.ui.session.SessionViewModel
import com.muhaasib.app.ui.settings.SettingsAndDevicesScreen
import com.muhaasib.app.ui.settings.SettingsViewModel
import com.muhaasib.app.ui.theme.MuhaasibTheme
import dagger.hilt.android.AndroidEntryPoint

private enum class AppTab(val labelRes: Int, val icon: ImageVector) {
    POS(R.string.nav_pos, Icons.Default.PointOfSale),
    CUSTOMERS(R.string.nav_customers, Icons.Default.People),
    SALES(R.string.nav_sales, Icons.AutoMirrored.Filled.ReceiptLong),
    INVENTORY(R.string.nav_inventory, Icons.Default.Inventory2),
    SETTINGS(R.string.nav_settings, Icons.Default.AdminPanelSettings),
}

@AndroidEntryPoint
class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent {
            MuhaasibTheme {
                MuhaasibRoot()
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun MuhaasibRoot(
    sessionViewModel: SessionViewModel = hiltViewModel(),
) {
    val shellState by sessionViewModel.state.collectAsStateWithLifecycle()
    val snackbarHostState = remember { SnackbarHostState() }

    LaunchedEffect(Unit) {
        sessionViewModel.snackbarMessages.collect { msg ->
            snackbarHostState.showSnackbar(msg)
        }
    }

    val session = shellState.session
    if (session == null) {
        val loginViewModel: LoginViewModel = hiltViewModel()
        val loginState by loginViewModel.uiState.collectAsStateWithLifecycle()
        Scaffold(snackbarHost = { SnackbarHost(snackbarHostState) }) { padding ->
            LoginScreen(
                state = loginState,
                onServerUrlChanged = loginViewModel::onServerUrlChanged,
                onApplyServerUrl = loginViewModel::applyServerUrl,
                onEmailChanged = loginViewModel::onEmailChanged,
                onPasswordChanged = loginViewModel::onPasswordChanged,
                onSignIn = loginViewModel::signIn,
                onRequestEnrollment = loginViewModel::requestEnrollment,
                modifier = Modifier.padding(padding),
            )
        }
        return
    }

    var currentTab by remember { mutableStateOf(AppTab.POS) }
    var branchMenuExpanded by remember { mutableStateOf(false) }

    Scaffold(
        snackbarHost = { SnackbarHost(snackbarHostState) },
        topBar = {
            TopAppBar(
                title = {
                    val active = shellState.activeBranch
                    Text(
                        text = if (active != null) {
                            stringResource(R.string.active_shop_label, active.name, active.code)
                        } else {
                            stringResource(R.string.app_name)
                        },
                    )
                },
                actions = {
                    if (shellState.branches.isNotEmpty()) {
                        Box {
                            TextButton(onClick = { branchMenuExpanded = true }) {
                                Text(stringResource(R.string.select_shop_prompt))
                            }
                            DropdownMenu(
                                expanded = branchMenuExpanded,
                                onDismissRequest = { branchMenuExpanded = false },
                            ) {
                                shellState.branches.forEach { branch ->
                                    DropdownMenuItem(
                                        text = { Text("${branch.name} (${branch.code} • ${branch.locationType})") },
                                        onClick = {
                                            sessionViewModel.selectBranch(branch.id)
                                            branchMenuExpanded = false
                                        },
                                    )
                                }
                            }
                        }
                    }
                },
            )
        },
        bottomBar = {
            NavigationBar {
                AppTab.entries.forEach { tab ->
                    NavigationBarItem(
                        selected = currentTab == tab,
                        onClick = { currentTab = tab },
                        icon = { Icon(tab.icon, contentDescription = stringResource(tab.labelRes)) },
                        label = { Text(stringResource(tab.labelRes)) },
                    )
                }
            }
        },
    ) { padding ->
        Row(modifier = Modifier.padding(padding)) {
            when (currentTab) {
                AppTab.POS -> {
                    val vm: PosViewModel = hiltViewModel()
                    val posState by vm.uiState.collectAsStateWithLifecycle()
                    PosScreen(
                        state = posState,
                        onSearchQueryChanged = vm::onSearchQueryChanged,
                        onSyncCatalogue = vm::syncCatalogue,
                        onLiveSearch = vm::runLiveServerSearch,
                        onAddCachedItem = vm::addCachedItemToCart,
                        onAddLiveItem = vm::addLiveItemToCart,
                        onUpdateQty = vm::updateLineQty,
                        onSelectCustomer = vm::selectCustomer,
                        onCreateQuickCustomer = vm::createQuickCustomer,
                        onDiscountChanged = vm::onDiscountChanged,
                        onPaymentModeSelected = vm::onPaymentModeSelected,
                        onAmountPaidChanged = vm::onAmountPaidChanged,
                        onSubmitCheckout = vm::submitOnlineCheckout,
                        onDismissReceipt = vm::dismissReceipt,
                        onDismissError = vm::dismissError,
                    )
                }
                AppTab.CUSTOMERS -> {
                    val vm: CustomersViewModel = hiltViewModel()
                    val custState by vm.uiState.collectAsStateWithLifecycle()
                    LaunchedEffect(vm) {
                        vm.messages.collect { snackbarHostState.showSnackbar(it) }
                    }
                    CustomersScreen(
                        state = custState,
                        onSearchQueryChanged = vm::onSearchQueryChanged,
                        onSyncCustomers = vm::syncCustomers,
                        onCreateCustomer = vm::createCustomer,
                        onOpenCustomer = vm::openCustomerAccount,
                        onRecordPayment = vm::recordBillPayment,
                        onCloseCustomerAccount = vm::closeCustomerAccount,
                        onDismissError = vm::dismissError,
                    )
                }
                AppTab.SALES -> {
                    val vm: SalesViewModel = hiltViewModel()
                    val salesState by vm.uiState.collectAsStateWithLifecycle()
                    LaunchedEffect(vm) {
                        vm.messages.collect { snackbarHostState.showSnackbar(it) }
                    }
                    SalesScreen(
                        state = salesState,
                        onSearchQueryChanged = vm::onSearchQueryChanged,
                        onDueOnlyChanged = vm::onDueOnlyChanged,
                        onSyncSales = vm::syncSales,
                        onOpenSale = vm::openSaleDetail,
                        onRecordPayment = vm::recordPayment,
                        onCloseSaleDetail = vm::closeSaleDetail,
                        onDismissError = vm::dismissError,
                    )
                }
                AppTab.INVENTORY -> {
                    val vm: InventoryViewModel = hiltViewModel()
                    val invState by vm.uiState.collectAsStateWithLifecycle()
                    InventoryScreen(
                        state = invState,
                        onSearchQueryChanged = vm::onSearchQueryChanged,
                        onCategorySelected = vm::onCategorySelected,
                        onSync = vm::sync,
                        onDismissError = vm::dismissError,
                    )
                }
                AppTab.SETTINGS -> {
                    val vm: SettingsViewModel = hiltViewModel()
                    val settingsState by vm.uiState.collectAsStateWithLifecycle()
                    LaunchedEffect(vm) {
                        vm.messages.collect { snackbarHostState.showSnackbar(it) }
                    }
                    SettingsAndDevicesScreen(
                        state = settingsState,
                        onSwitchBranch = vm::switchBranch,
                        onLoadDevices = vm::loadDevices,
                        onApproveDevice = vm::approveDevice,
                        onRejectDevice = vm::rejectDevice,
                        onRevokeDevice = vm::revokeDevice,
                        onSignOut = vm::signOut,
                        onDismissError = vm::dismissError,
                    )
                }
            }
        }
    }
}
