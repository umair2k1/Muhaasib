package com.muhaasib.app

import android.graphics.Color as AndroidColor
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.clickable
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.consumeWindowInsets
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.isImeVisible
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Translate
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.navigation.NavGraph.Companion.findStartDestination
import androidx.navigation.compose.NavHost
import androidx.navigation.compose.composable
import androidx.navigation.compose.currentBackStackEntryAsState
import androidx.navigation.compose.rememberNavController
import com.muhaasib.app.core.diagnostics.ErrorDiagnosticContext
import com.muhaasib.app.core.i18n.AppLocale
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.theme.ThemePreferenceState
import com.muhaasib.app.core.theme.ThemePreferences
import com.muhaasib.app.core.update.AppUpdateManager
import com.muhaasib.app.core.update.AppUpdateUiState
import com.muhaasib.app.data.local.OutboxDao
import com.muhaasib.app.data.offline.GlobalSyncBadgeState
import com.muhaasib.app.ui.update.AppUpdateBanner
import com.muhaasib.app.ui.update.AppUpdateBottomSheet
import kotlinx.coroutines.launch
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.CompactSyncIndicator
import com.muhaasib.app.ui.components.LocalErrorDiagnosticContext
import com.muhaasib.app.ui.components.LocalRootFabController
import com.muhaasib.app.ui.components.LocalShellRoute
import com.muhaasib.app.ui.components.RenderRootFab
import com.muhaasib.app.ui.components.RootFabController
import com.muhaasib.app.ui.components.localizedLocationTypeLabel
import com.muhaasib.app.ui.sync.syncBadgeLabel
import com.muhaasib.app.ui.theme.ThemeMode
import androidx.compose.material3.SnackbarResult
import androidx.hilt.navigation.compose.hiltViewModel
import androidx.lifecycle.HasDefaultViewModelProviderFactory
import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.ViewModelStore
import androidx.lifecycle.ViewModelStoreOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.viewmodel.CreationExtras
import androidx.lifecycle.viewmodel.compose.LocalViewModelStoreOwner
import androidx.lifecycle.viewmodel.compose.viewModel
import com.muhaasib.app.ui.approvals.ApprovalEvent
import com.muhaasib.app.ui.approvals.ApprovalsScreen
import com.muhaasib.app.ui.approvals.ApprovalsViewModel
import com.muhaasib.app.ui.cash.CashScreen
import com.muhaasib.app.ui.cash.CashViewModel
import com.muhaasib.app.ui.expenses.ExpenseEvent
import com.muhaasib.app.ui.expenses.ExpensesScreen
import com.muhaasib.app.ui.expenses.ExpensesViewModel
import com.muhaasib.app.ui.suppliers.SupplierEvent
import com.muhaasib.app.ui.suppliers.InvoiceExtractionEvent
import com.muhaasib.app.ui.suppliers.InvoiceExtractionHost
import com.muhaasib.app.ui.suppliers.InvoiceExtractionViewModel
import com.muhaasib.app.ui.suppliers.SuppliersAndPurchasesScreen
import com.muhaasib.app.ui.suppliers.SuppliersViewModel
import com.muhaasib.app.ui.transfers.TransferEvent
import com.muhaasib.app.ui.transfers.TransfersScreen
import com.muhaasib.app.ui.transfers.TransfersViewModel
import com.muhaasib.app.ui.warranties.WarrantiesScreen
import com.muhaasib.app.ui.warranties.WarrantiesViewModel
import com.muhaasib.app.ui.warranties.WarrantyEvent
import com.muhaasib.app.ui.wasooli.WasooliEvent
import com.muhaasib.app.ui.wasooli.WasooliScreen
import com.muhaasib.app.ui.wasooli.WasooliViewModel
import com.muhaasib.app.ui.savings.SavingsEvent
import com.muhaasib.app.ui.savings.SavingsScreen
import com.muhaasib.app.ui.savings.SavingsViewModel
import com.muhaasib.app.ui.employeeadvances.EmployeeAdvancesEvent
import com.muhaasib.app.ui.employeeadvances.EmployeeAdvancesScreen
import com.muhaasib.app.ui.employeeadvances.EmployeeAdvancesUiState
import com.muhaasib.app.ui.employeeadvances.EmployeeAdvancesViewModel
import com.muhaasib.app.ui.reports.ExportShareHelper
import com.muhaasib.app.ui.reports.ReportsEvent
import com.muhaasib.app.ui.reports.ReportsScreen
import com.muhaasib.app.ui.reports.ReportsUiState
import com.muhaasib.app.ui.reports.ReportsViewModel
import com.muhaasib.app.ui.adminaccess.AdminAccessEvent
import com.muhaasib.app.ui.adminaccess.AdminAccessScreen
import com.muhaasib.app.ui.adminaccess.AdminAccessUiState
import com.muhaasib.app.ui.adminaccess.AdminAccessViewModel
import com.muhaasib.app.ui.diagnostics.DiagnosticsEvent
import com.muhaasib.app.ui.diagnostics.DiagnosticsScreen
import com.muhaasib.app.ui.diagnostics.DiagnosticsUiState
import com.muhaasib.app.ui.diagnostics.DiagnosticsViewModel
import com.muhaasib.app.ui.documents.DocumentsEvent
import com.muhaasib.app.ui.documents.DocumentsScreen
import com.muhaasib.app.ui.documents.DocumentsUiState
import com.muhaasib.app.ui.documents.DocumentsViewModel
import com.muhaasib.app.ui.keymanagement.KeyManagementEvent
import com.muhaasib.app.ui.keymanagement.KeyManagementScreen
import com.muhaasib.app.ui.keymanagement.KeyManagementUiState
import com.muhaasib.app.ui.keymanagement.KeyManagementViewModel
import com.muhaasib.app.ui.liabilities.LiabilitiesEvent
import com.muhaasib.app.ui.liabilities.LiabilitiesScreen
import com.muhaasib.app.ui.liabilities.LiabilitiesUiState
import com.muhaasib.app.ui.liabilities.LiabilitiesViewModel
import com.muhaasib.app.ui.openingbalances.OpeningBalanceFileHelper
import com.muhaasib.app.ui.openingbalances.OpeningBalancesEvent
import com.muhaasib.app.ui.openingbalances.OpeningBalancesScreen
import com.muhaasib.app.ui.openingbalances.OpeningBalancesUiState
import com.muhaasib.app.ui.openingbalances.OpeningBalancesViewModel
import com.muhaasib.app.ui.customers.CustomersScreen
import com.muhaasib.app.ui.customers.CustomersViewModel
import com.muhaasib.app.ui.inventory.InventoryScreen
import com.muhaasib.app.ui.inventory.InventoryViewModel
import com.muhaasib.app.ui.login.LoginScreen
import com.muhaasib.app.ui.login.LoginViewModel
import com.muhaasib.app.ui.navigation.AppRoutes
import com.muhaasib.app.ui.navigation.BackendPermissions
import com.muhaasib.app.ui.navigation.BottomNavDestination
import com.muhaasib.app.ui.navigation.LedgerHubScreen
import com.muhaasib.app.ui.navigation.LedgerSubTab
import com.muhaasib.app.ui.navigation.ModuleId
import com.muhaasib.app.ui.navigation.MoreModulesScreen
import com.muhaasib.app.ui.pos.PosScreen
import com.muhaasib.app.ui.pos.PosViewModel
import com.muhaasib.app.ui.sales.SalesScreen
import com.muhaasib.app.ui.sales.SalesViewModel
import com.muhaasib.app.ui.session.LocaleSelectionOutcome
import com.muhaasib.app.ui.session.SessionViewModel
import com.muhaasib.app.ui.settings.SettingsAndDevicesScreen
import com.muhaasib.app.ui.settings.SettingsViewModel
import com.muhaasib.app.ui.sync.GlobalSyncStatusBar
import com.muhaasib.app.ui.sync.SyncQueueScreen
import com.muhaasib.app.ui.sync.SyncQueueViewModel
import com.muhaasib.app.ui.theme.MuhaasibTheme
import com.muhaasib.app.data.realtime.RealtimeSyncCoordinator
import dagger.hilt.android.AndroidEntryPoint
import javax.inject.Inject

internal class SessionScopedViewModelStoreHolder : ViewModel() {
    private var activeGeneration: Long? = null
    private var store: ViewModelStore? = null

    fun ownerFor(sessionGeneration: Long, parentOwner: ViewModelStoreOwner?): ViewModelStoreOwner {
        if (activeGeneration != sessionGeneration || store == null) {
            store?.clear()
            store = ViewModelStore()
            activeGeneration = sessionGeneration
        }
        val targetStore = store!!
        return object : ViewModelStoreOwner, HasDefaultViewModelProviderFactory {
            override val viewModelStore: ViewModelStore = targetStore

            override val defaultViewModelProviderFactory: ViewModelProvider.Factory
                get() = (parentOwner as? HasDefaultViewModelProviderFactory)
                    ?.defaultViewModelProviderFactory
                    ?: ViewModelProvider.NewInstanceFactory()

            override val defaultViewModelCreationExtras: CreationExtras
                get() = (parentOwner as? HasDefaultViewModelProviderFactory)
                    ?.defaultViewModelCreationExtras
                    ?: CreationExtras.Empty
        }
    }

    fun clear() {
        store?.clear()
        store = null
        activeGeneration = null
    }

    override fun onCleared() {
        clear()
    }
}

internal data class RootScreenBindings(
    val loginViewModel: @Composable () -> LoginViewModel = { hiltViewModel() },
    val posViewModel: @Composable (ViewModelStoreOwner) -> PosViewModel = { hiltViewModel(viewModelStoreOwner = it) },
    val customersViewModel: @Composable (ViewModelStoreOwner) -> CustomersViewModel = { hiltViewModel(viewModelStoreOwner = it) },
    val salesViewModel: @Composable (ViewModelStoreOwner) -> SalesViewModel = { hiltViewModel(viewModelStoreOwner = it) },
    val inventoryViewModel: @Composable (ViewModelStoreOwner) -> InventoryViewModel = { hiltViewModel(viewModelStoreOwner = it) },
    val settingsViewModel: @Composable (ViewModelStoreOwner) -> SettingsViewModel = { hiltViewModel(viewModelStoreOwner = it) },
    val cashViewModel: @Composable (ViewModelStoreOwner) -> CashViewModel = { hiltViewModel(viewModelStoreOwner = it) },
    val expensesViewModel: (@Composable (ViewModelStoreOwner) -> ExpensesViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val suppliersViewModel: (@Composable (ViewModelStoreOwner) -> SuppliersViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val invoiceExtractionViewModel: (@Composable (ViewModelStoreOwner) -> InvoiceExtractionViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val transfersViewModel: (@Composable (ViewModelStoreOwner) -> TransfersViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val warrantiesViewModel: (@Composable (ViewModelStoreOwner) -> WarrantiesViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val wasooliViewModel: (@Composable (ViewModelStoreOwner) -> WasooliViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val savingsViewModel: (@Composable (ViewModelStoreOwner) -> SavingsViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val employeeAdvancesViewModel: (@Composable (ViewModelStoreOwner) -> EmployeeAdvancesViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val reportsViewModel: (@Composable (ViewModelStoreOwner) -> ReportsViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val openingBalancesViewModel: (@Composable (ViewModelStoreOwner) -> OpeningBalancesViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val adminAccessViewModel: (@Composable (ViewModelStoreOwner) -> AdminAccessViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val diagnosticsViewModel: (@Composable (ViewModelStoreOwner) -> DiagnosticsViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val documentsViewModel: (@Composable (ViewModelStoreOwner) -> DocumentsViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val keyManagementViewModel: (@Composable (ViewModelStoreOwner) -> KeyManagementViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val liabilitiesViewModel: (@Composable (ViewModelStoreOwner) -> LiabilitiesViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val approvalsViewModel: (@Composable (ViewModelStoreOwner) -> ApprovalsViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
    val syncQueueViewModel: (@Composable (ViewModelStoreOwner) -> SyncQueueViewModel)? = { hiltViewModel(viewModelStoreOwner = it) },
)

@AndroidEntryPoint
class MainActivity : ComponentActivity() {
    @Inject
    lateinit var realtimeSyncCoordinator: RealtimeSyncCoordinator

    @Inject
    lateinit var themePreferences: ThemePreferences

    @Inject
    lateinit var appUpdateManager: AppUpdateManager

    @Inject
    lateinit var outboxDao: OutboxDao

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        setContent {
            val prefs = if (::themePreferences.isInitialized) themePreferences else null
            val themeState by (prefs?.state?.collectAsStateWithLifecycle()
                ?: remember { mutableStateOf(ThemePreferenceState()) })
            val updater = if (::appUpdateManager.isInitialized) appUpdateManager else null
            val updateState by (updater?.state?.collectAsStateWithLifecycle()
                ?: remember { mutableStateOf(AppUpdateUiState(BuildConfig.VERSION_CODE, BuildConfig.VERSION_NAME)) })
            val systemDark = isSystemInDarkTheme()
            val resolvedDark = when (themeState.themeMode) {
                ThemeMode.SYSTEM -> systemDark
                ThemeMode.LIGHT -> false
                ThemeMode.DARK -> true
            }
            SideEffect {
                val barStyle = if (resolvedDark) {
                    SystemBarStyle.dark(AndroidColor.TRANSPARENT)
                } else {
                    SystemBarStyle.light(AndroidColor.TRANSPARENT, AndroidColor.TRANSPARENT)
                }
                enableEdgeToEdge(
                    statusBarStyle = barStyle,
                    navigationBarStyle = barStyle,
                )
            }
            MuhaasibTheme(
                themeMode = themeState.themeMode,
                dynamicColor = themeState.dynamicColor,
            ) {
                MuhaasibRoot(
                    realtimeRefreshSignals = if (::realtimeSyncCoordinator.isInitialized) {
                        realtimeSyncCoordinator.refreshSignals
                    } else {
                        null
                    },
                    themeMode = themeState.themeMode,
                    dynamicColor = themeState.dynamicColor,
                    onSelectThemeMode = { mode -> prefs?.setThemeMode(mode) ?: true },
                    onToggleDynamicColor = { enabled -> prefs?.setDynamicColor(enabled) ?: true },
                    updateUiState = updateState,
                    onCheckForUpdates = {
                        updater?.let { mgr ->
                            lifecycleScope.launch { mgr.checkForUpdate(force = true) }
                        }
                    },
                    onStartUpdateDownload = { updater?.startDownload() },
                    onCancelUpdateDownload = { updater?.cancelDownload() },
                    onInstallUpdate = {
                        updater?.let { mgr ->
                            lifecycleScope.launch {
                                mgr.installVerifiedUpdate(
                                    additionalBusyCheck = {
                                        if (!::outboxDao.isInitialized) {
                                            false
                                        } else {
                                            // Exceptions propagate to ActiveWriteCoordinator, which fails closed (treats as busy).
                                            outboxDao.countSyncing() > 0
                                        }
                                    },
                                )
                            }
                        }
                    },
                    onDismissUpdateBanner = { updater?.dismissBannerForCurrentVersion() },
                )
            }
        }
    }

    override fun onStart() {
        super.onStart()
        if (::realtimeSyncCoordinator.isInitialized) {
            realtimeSyncCoordinator.onAppForeground()
        }
        if (::appUpdateManager.isInitialized) {
            lifecycleScope.launch { appUpdateManager.onAppForeground() }
        }
    }

    override fun onStop() {
        if (::realtimeSyncCoordinator.isInitialized) {
            realtimeSyncCoordinator.onAppBackground()
        }
        super.onStop()
    }
}

@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
internal fun MuhaasibRoot(
    sessionViewModel: SessionViewModel = hiltViewModel(),
    sessionStoreHolder: SessionScopedViewModelStoreHolder = viewModel(),
    bindings: RootScreenBindings = remember { RootScreenBindings() },
    realtimeRefreshSignals: kotlinx.coroutines.flow.SharedFlow<Set<String>>? = null,
    themeMode: ThemeMode = ThemeMode.SYSTEM,
    dynamicColor: Boolean = false,
    onSelectThemeMode: (ThemeMode) -> Boolean = { true },
    onToggleDynamicColor: (Boolean) -> Boolean = { true },
    updateUiState: AppUpdateUiState = AppUpdateUiState(BuildConfig.VERSION_CODE, BuildConfig.VERSION_NAME),
    onCheckForUpdates: () -> Unit = {},
    onStartUpdateDownload: () -> Unit = {},
    onCancelUpdateDownload: () -> Unit = {},
    onInstallUpdate: () -> Unit = {},
    onDismissUpdateBanner: () -> Unit = {},
) {
    var showUpdateSheet by rememberSaveable { mutableStateOf(false) }
    val shellState by sessionViewModel.state.collectAsStateWithLifecycle()
    val snackbarHostState = remember { SnackbarHostState() }
    val coroutineScope = rememberCoroutineScope()
    val baseContext = LocalContext.current
    val activeLocale = shellState.activeLocale
    val localizedContext = remember(baseContext, activeLocale) {
        activeLocale.createLocalizedContext(baseContext)
    }
    val layoutDirection = if (activeLocale.isRtl) LayoutDirection.Rtl else LayoutDirection.Ltr
    fun showLocaleOutcomeFeedback(locale: AppLocale, outcome: LocaleSelectionOutcome) {
        val feedbackContext = locale.createLocalizedContext(baseContext)
        when (outcome) {
            LocaleSelectionOutcome.SAVED -> {
                coroutineScope.launch {
                    snackbarHostState.showSnackbar(
                        feedbackContext.getString(R.string.language_saved_message, locale.nativeName),
                    )
                }
            }
            LocaleSelectionOutcome.PERSISTENCE_FAILED -> {
                coroutineScope.launch {
                    val result = snackbarHostState.showSnackbar(
                        message = feedbackContext.getString(R.string.language_save_failed_message, locale.nativeName),
                        actionLabel = feedbackContext.getString(R.string.action_retry),
                    )
                    if (result == SnackbarResult.ActionPerformed) {
                        showLocaleOutcomeFeedback(locale, sessionViewModel.retrySaveLocale())
                    }
                }
            }
            LocaleSelectionOutcome.STALE_SESSION -> Unit
        }
    }
    val onSelectLocaleForOwner: (AppLocale, String?) -> Unit = { locale, expectedUserId ->
        val outcome = sessionViewModel.selectLocale(locale, expectedUserId)
        showLocaleOutcomeFeedback(locale, outcome)
    }

    LaunchedEffect(Unit) {
        sessionViewModel.snackbarMessages.collect { msg ->
            snackbarHostState.showSnackbar(msg)
        }
    }

    val session = shellState.session
    LaunchedEffect(session == null, shellState.sessionGeneration) {
        if (session == null) {
            sessionStoreHolder.clear()
        }
    }

    val deviceName = remember {
        val mfg = Build.MANUFACTURER.orEmpty().trim()
        val model = Build.MODEL.orEmpty().trim()
        if (model.startsWith(mfg, ignoreCase = true)) model else "$mfg $model".trim()
    }
    val appVersionLabel = remember { "${BuildConfig.VERSION_NAME} (${BuildConfig.VERSION_CODE})" }

    CompositionLocalProvider(
        LocalContext provides localizedContext,
        LocalConfiguration provides localizedContext.resources.configuration,
        LocalLayoutDirection provides layoutDirection,
    ) {
    if (session == null) {
        val loginViewModel = bindings.loginViewModel()
        val loginState by loginViewModel.uiState.collectAsStateWithLifecycle()
        val loginDiagnosticContext = remember(loginState.serverUrl, loginState.deviceId, loginState.deviceFriendlyName) {
            ErrorDiagnosticContext(
                screenContext = "Login / Device Enrollment",
                appVersion = appVersionLabel,
                serverBaseUrl = loginState.serverUrl,
                deviceName = loginState.deviceFriendlyName.ifBlank { deviceName },
                deviceId = loginState.deviceId,
            )
        }
        CompositionLocalProvider(LocalErrorDiagnosticContext provides loginDiagnosticContext) {
            Scaffold(
                snackbarHost = { SnackbarHost(snackbarHostState, modifier = Modifier.imePadding()) },
            ) { padding ->
                Column(
                    modifier = Modifier
                        .padding(padding)
                        .consumeWindowInsets(padding)
                        .imePadding(),
                ) {
                    if (updateUiState.shouldShowBanner) {
                        AppUpdateBanner(
                            state = updateUiState,
                            onOpenSheet = { showUpdateSheet = true },
                            onDismiss = onDismissUpdateBanner,
                        )
                    }
                    LoginScreen(
                        state = loginState,
                        onServerUrlChanged = loginViewModel::onServerUrlChanged,
                        onApplyServerUrl = loginViewModel::applyServerUrl,
                        onEmailChanged = loginViewModel::onEmailChanged,
                        onPasswordChanged = loginViewModel::onPasswordChanged,
                        onSignIn = loginViewModel::signIn,
                        onRequestEnrollment = loginViewModel::requestEnrollment,
                        activeLocale = activeLocale,
                        onSelectLocale = { locale -> onSelectLocaleForOwner(locale, null) },
                        cleanupError = shellState.signedOutCleanupError,
                        onRetryCleanup = sessionViewModel::retryPendingCleanup,
                        modifier = Modifier.weight(1f),
                    )
                }
            }
            if (showUpdateSheet && updateUiState.availableManifest != null) {
                AppUpdateBottomSheet(
                    state = updateUiState,
                    onStartDownload = onStartUpdateDownload,
                    onCancelDownload = onCancelUpdateDownload,
                    onInstallNow = onInstallUpdate,
                    onLater = {
                        showUpdateSheet = false
                        onDismissUpdateBanner()
                    },
                    onDismiss = { showUpdateSheet = false },
                )
            }
        }
        return@CompositionLocalProvider
    }

    var selectedLedgerTab by rememberSaveable(shellState.sessionGeneration) { mutableStateOf(LedgerSubTab.CUSTOMERS) }
    var isPosCheckoutActive by remember(shellState.sessionGeneration) { mutableStateOf(false) }
    var pendingSavingsCustomer by remember(shellState.sessionGeneration) { mutableStateOf<Pair<String, String?>?>(null) }
    var branchMenuExpanded by remember { mutableStateOf(false) }
    var languageMenuExpanded by remember { mutableStateOf(false) }
    val parentOwner = LocalViewModelStoreOwner.current
    val sessionStoreOwner = remember(shellState.sessionGeneration, parentOwner) {
        sessionStoreHolder.ownerFor(shellState.sessionGeneration, parentOwner)
    }
    val syncQueueVm = bindings.syncQueueViewModel?.invoke(sessionStoreOwner)
    val syncQueueState = syncQueueVm?.uiState?.collectAsStateWithLifecycle()?.value
    val approvalsVm = if (session.isOwner) bindings.approvalsViewModel?.invoke(sessionStoreOwner) else null
    val approvalsState = approvalsVm?.uiState?.collectAsStateWithLifecycle()?.value

    LaunchedEffect(approvalsVm, realtimeRefreshSignals, session.isOwner) {
        if (session.isOwner && approvalsVm != null && realtimeRefreshSignals != null) {
            realtimeRefreshSignals.collect { scopes ->
                if ("all" in scopes || "approvals" in scopes) {
                    approvalsVm.refresh()
                }
            }
        }
    }

    key(shellState.sessionGeneration) {
    val navController = rememberNavController()
    val backStackEntry by navController.currentBackStackEntryAsState()
    val currentRoute = backStackEntry?.destination?.route ?: AppRoutes.POS
    val isDetailRoute = currentRoute == AppRoutes.SETTINGS ||
        currentRoute == AppRoutes.SYNC_QUEUE ||
        currentRoute == AppRoutes.CASH ||
        currentRoute == AppRoutes.EXPENSES ||
        currentRoute == AppRoutes.SUPPLIERS_PURCHASES ||
        currentRoute == AppRoutes.TRANSFERS ||
        currentRoute == AppRoutes.WARRANTIES ||
        currentRoute == AppRoutes.WASOOLI ||
        currentRoute == AppRoutes.SAVINGS ||
        currentRoute == AppRoutes.EMPLOYEE_ADVANCES ||
        currentRoute == AppRoutes.REPORTS ||
        currentRoute == AppRoutes.OPENING_BALANCES ||
        currentRoute == AppRoutes.ADMIN_ACCESS ||
        currentRoute == AppRoutes.DIAGNOSTICS ||
        currentRoute == AppRoutes.DOCUMENTS ||
        currentRoute == AppRoutes.LIABILITIES ||
        currentRoute == AppRoutes.KEY_MANAGEMENT ||
        currentRoute == AppRoutes.APPROVALS
    val activeScreenContext = when (currentRoute) {
        AppRoutes.POS -> "POS"
        AppRoutes.INVENTORY -> "Inventory"
        AppRoutes.LEDGER -> when (selectedLedgerTab) {
            LedgerSubTab.CUSTOMERS -> "Ledger / Customers"
            LedgerSubTab.SALES -> "Ledger / Sales"
        }
        AppRoutes.MORE -> "More / Modules"
        AppRoutes.APPROVALS -> "Approvals Inbox"
        AppRoutes.CASH -> "Cash & Daily Close"
        AppRoutes.EXPENSES -> "Expenses"
        AppRoutes.SUPPLIERS_PURCHASES -> "Suppliers & Purchases"
        AppRoutes.TRANSFERS -> "Stock Transfers"
        AppRoutes.WARRANTIES -> "Warranties & Serials"
        AppRoutes.WASOOLI -> "Wasooli Collections"
        AppRoutes.SAVINGS -> "Customer Savings"
        AppRoutes.EMPLOYEE_ADVANCES -> "Employee Advances"
        AppRoutes.REPORTS -> "Reports & Exports"
        AppRoutes.OPENING_BALANCES -> "Opening Balances & Imports"
        AppRoutes.ADMIN_ACCESS -> "Staff, Roles & Locations"
        AppRoutes.DIAGNOSTICS -> "Diagnostics"
        AppRoutes.DOCUMENTS -> "Document Archive"
        AppRoutes.LIABILITIES -> "Liabilities"
        AppRoutes.KEY_MANAGEMENT -> "Key Management"
        AppRoutes.SETTINGS -> "Settings & Devices"
        AppRoutes.SYNC_QUEUE -> "Sync Queue"
        else -> currentRoute
    }
    val activeDiagnosticContext = remember(
        activeScreenContext,
        session.serverBaseUrl,
        session.deviceId,
        session.isOwner,
        shellState.activeBranch?.id,
        shellState.activeBranch?.code,
    ) {
        ErrorDiagnosticContext(
            screenContext = activeScreenContext,
            appVersion = appVersionLabel,
            serverBaseUrl = session.serverBaseUrl,
            deviceName = deviceName,
            deviceId = session.deviceId,
            activeBranchId = shellState.activeBranch?.id,
            activeBranchCode = shellState.activeBranch?.code,
            userRole = if (session.isOwner) "Owner" else "Worker",
        )
    }

    fun navigateTopLevel(route: String) {
        navController.navigate(route) {
            popUpTo(navController.graph.findStartDestination().id) {
                saveState = true
            }
            launchSingleTop = true
            restoreState = true
        }
    }

    val rootFabController = remember(shellState.sessionGeneration) { RootFabController() }
    LaunchedEffect(rootFabController, currentRoute) {
        rootFabController.syncRoute(currentRoute)
    }
    val showExpandedSyncBar = syncQueueState != null &&
        currentRoute != AppRoutes.SYNC_QUEUE &&
        syncQueueState.globalStatus.let { st ->
            st.badgeState == GlobalSyncBadgeState.OFFLINE ||
                st.badgeState == GlobalSyncBadgeState.NEEDS_ATTENTION ||
                st.pendingVerificationCount > 0 ||
                !st.warningMessage.isNullOrBlank()
        }

    val isImeVisible = WindowInsets.isImeVisible
    CompositionLocalProvider(
        LocalErrorDiagnosticContext provides activeDiagnosticContext,
        LocalRootFabController provides rootFabController,
        LocalShellRoute provides currentRoute,
    ) {
    Scaffold(
        snackbarHost = { SnackbarHost(snackbarHostState, modifier = Modifier.imePadding()) },
        floatingActionButton = {
            if (!isImeVisible) {
                rootFabController.fabSpec?.let { spec ->
                    RenderRootFab(spec)
                }
            }
        },
        topBar = {
            TopAppBar(
                navigationIcon = {
                    if (isDetailRoute) {
                        IconButton(onClick = { navController.popBackStack() }) {
                            Icon(
                                imageVector = Icons.AutoMirrored.Filled.ArrowBack,
                                contentDescription = stringResource(R.string.action_back),
                            )
                        }
                    }
                },
                title = {
                    val active = shellState.activeBranch
                    val titleText = when (currentRoute) {
                        AppRoutes.APPROVALS -> stringResource(R.string.approvals_screen_title)
                        AppRoutes.CASH -> stringResource(R.string.cash_screen_title)
                        AppRoutes.EXPENSES -> stringResource(R.string.expenses_screen_title)
                        AppRoutes.SUPPLIERS_PURCHASES -> stringResource(R.string.suppliers_screen_title)
                        AppRoutes.TRANSFERS -> stringResource(R.string.transfers_screen_title)
                        AppRoutes.WARRANTIES -> stringResource(R.string.warranties_screen_title)
                        AppRoutes.WASOOLI -> stringResource(R.string.wasooli_screen_title)
                        AppRoutes.SAVINGS -> stringResource(R.string.savings_screen_title)
                        AppRoutes.EMPLOYEE_ADVANCES -> stringResource(R.string.advances_screen_title)
                        AppRoutes.REPORTS -> stringResource(R.string.reports_screen_title)
                        AppRoutes.OPENING_BALANCES -> stringResource(R.string.module_opening_balances_title)
                        AppRoutes.ADMIN_ACCESS -> stringResource(R.string.module_admin_access_title)
                        AppRoutes.DIAGNOSTICS -> stringResource(R.string.module_diagnostics_title)
                        AppRoutes.DOCUMENTS -> stringResource(R.string.module_documents_title)
                        AppRoutes.LIABILITIES -> stringResource(R.string.module_liabilities_title)
                        AppRoutes.KEY_MANAGEMENT -> stringResource(R.string.module_key_management_title)
                        AppRoutes.SETTINGS -> stringResource(R.string.module_account_title)
                        AppRoutes.SYNC_QUEUE -> stringResource(R.string.sync_queue_title)
                        else -> active?.name ?: stringResource(R.string.app_name)
                    }
                    if (!isDetailRoute && shellState.branches.isNotEmpty()) {
                        Box {
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                modifier = Modifier.clickable { branchMenuExpanded = true },
                            ) {
                                Text(
                                    text = titleText,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                    modifier = Modifier.weight(1f, fill = false),
                                )
                                Icon(
                                    imageVector = Icons.Default.ArrowDropDown,
                                    contentDescription = stringResource(R.string.select_shop_prompt),
                                )
                            }
                            DropdownMenu(
                                expanded = branchMenuExpanded,
                                onDismissRequest = { branchMenuExpanded = false },
                            ) {
                                shellState.branches.forEach { branch ->
                                    DropdownMenuItem(
                                        text = {
                                            Text("${branch.name} (${branch.code} • ${localizedLocationTypeLabel(branch.locationType)})")
                                        },
                                        onClick = {
                                            sessionViewModel.selectBranch(branch.id)
                                            branchMenuExpanded = false
                                        },
                                    )
                                }
                            }
                        }
                    } else {
                        Text(
                            text = titleText,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    }
                },
                actions = {
                    if (syncQueueState != null && currentRoute != AppRoutes.SYNC_QUEUE) {
                        val compactStateLabel = syncBadgeLabel(syncQueueState.globalStatus)
                        val compactA11yLabel = stringResource(
                            R.string.sync_compact_a11y_format,
                            stringResource(R.string.sync_compact_label),
                            compactStateLabel,
                        )
                        CompactSyncIndicator(
                            status = syncQueueState.globalStatus,
                            contentDescriptionLabel = compactA11yLabel,
                            onClick = {
                                navController.navigate(AppRoutes.SYNC_QUEUE) {
                                    launchSingleTop = true
                                }
                            },
                        )
                        Spacer(Modifier.width(4.dp))
                    }
                    if (!isDetailRoute) {
                        Box {
                            IconButton(onClick = { languageMenuExpanded = true }) {
                                Icon(
                                    imageVector = Icons.Default.Translate,
                                    contentDescription = stringResource(R.string.language_picker_label),
                                )
                            }
                            DropdownMenu(
                                expanded = languageMenuExpanded,
                                onDismissRequest = { languageMenuExpanded = false },
                            ) {
                                AppLocale.entries.forEach { locale ->
                                    val label = if (locale == activeLocale) {
                                        "✓ ${locale.nativeName}"
                                    } else {
                                        locale.nativeName
                                    }
                                    DropdownMenuItem(
                                        text = { Text(label) },
                                        onClick = {
                                            onSelectLocaleForOwner(locale, session.userId)
                                            languageMenuExpanded = false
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
            if (!isImeVisible) {
                NavigationBar {
                BottomNavDestination.entries.forEach { destination ->
                    val isSelected = when (destination) {
                        BottomNavDestination.MORE ->
                            currentRoute == AppRoutes.MORE ||
                                currentRoute == AppRoutes.SETTINGS ||
                                currentRoute == AppRoutes.SYNC_QUEUE ||
                                currentRoute == AppRoutes.CASH ||
                                currentRoute == AppRoutes.EXPENSES ||
                                currentRoute == AppRoutes.SUPPLIERS_PURCHASES ||
                                currentRoute == AppRoutes.TRANSFERS ||
                                currentRoute == AppRoutes.WARRANTIES ||
                                currentRoute == AppRoutes.WASOOLI ||
                                currentRoute == AppRoutes.SAVINGS ||
                                currentRoute == AppRoutes.EMPLOYEE_ADVANCES ||
                                currentRoute == AppRoutes.REPORTS ||
                                currentRoute == AppRoutes.OPENING_BALANCES ||
                                currentRoute == AppRoutes.ADMIN_ACCESS ||
                                currentRoute == AppRoutes.DIAGNOSTICS ||
                                currentRoute == AppRoutes.DOCUMENTS ||
                                currentRoute == AppRoutes.LIABILITIES ||
                                currentRoute == AppRoutes.KEY_MANAGEMENT ||
                                currentRoute == AppRoutes.APPROVALS
                        else -> currentRoute == destination.route
                    }
                    NavigationBarItem(
                        selected = isSelected,
                        onClick = { navigateTopLevel(destination.route) },
                        icon = { Icon(destination.icon, contentDescription = stringResource(destination.labelRes)) },
                        label = {
                            Text(
                                text = stringResource(destination.labelRes),
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                        },
                    )
                }
            }
            }
        },
    ) { padding ->
        Column(
            modifier = Modifier
                .padding(padding)
                .consumeWindowInsets(padding)
                .imePadding(),
        ) {
            if (showExpandedSyncBar && syncQueueState != null) {
                GlobalSyncStatusBar(
                    status = syncQueueState.globalStatus,
                    onOpenQueue = {
                        navController.navigate(AppRoutes.SYNC_QUEUE) {
                            launchSingleTop = true
                        }
                    },
                )
            }
            if (updateUiState.shouldShowBanner && !(currentRoute == AppRoutes.POS && isPosCheckoutActive)) {
                AppUpdateBanner(
                    state = updateUiState,
                    onOpenSheet = { showUpdateSheet = true },
                    onDismiss = onDismissUpdateBanner,
                )
            }
            if (shellState.branchLoadError != null || shellState.branches.isEmpty()) {
                val branchError = shellState.branchLoadError
                    ?: ApiError(
                        code = "branches_unavailable",
                        message = stringResource(R.string.session_branches_load_error),
                    )
                ApiErrorBanner(
                    error = branchError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = sessionViewModel::refreshProfileAndBranches,
                    screenContext = "Branch Loader",
                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp),
                )
            }
            NavHost(
                navController = navController,
                startDestination = AppRoutes.POS,
                modifier = Modifier.weight(1f),
            ) {
                composable(AppRoutes.POS) {
                    val vm = bindings.posViewModel(sessionStoreOwner)
                    val posState by vm.uiState.collectAsStateWithLifecycle()
                    val posCheckoutBusy = posState.cart.isNotEmpty() ||
                        posState.isSubmittingCheckout ||
                        posState.isCreatingCustomer
                    LaunchedEffect(posCheckoutBusy) {
                        isPosCheckoutActive = posCheckoutBusy
                    }
                    DisposableEffect(Unit) {
                        onDispose { isPosCheckoutActive = false }
                    }
                    val posContext = LocalContext.current
                    val posScope = rememberCoroutineScope()
                    PosScreen(
                        state = posState,
                        onSearchQueryChanged = vm::onSearchQueryChanged,
                        onSyncCatalogue = vm::syncCatalogue,
                        onLiveSearch = vm::runLiveServerSearch,
                        onAddCachedItem = vm::addCachedItemToCart,
                        onAddLiveItem = vm::addLiveItemToCart,
                        onUpdateQty = vm::updateLineQty,
                        onSetLineQtyAndUnit = vm::setLineQtyAndUnit,
                        onSelectCustomer = vm::selectCustomer,
                        onCreateQuickCustomer = vm::createQuickCustomer,
                        onDiscountChanged = vm::onDiscountChanged,
                        onDiscountModeChanged = vm::onDiscountModeChanged,
                        onToggleLineExchangePrice = vm::toggleLineExchangePrice,
                        onSetLineDiscount = vm::setLineDiscount,
                        onPaymentModeSelected = vm::onPaymentModeSelected,
                        onAmountPaidChanged = vm::onAmountPaidChanged,
                        onPaymentReferenceChanged = vm::onPaymentReferenceChanged,
                        onMaskedPayerDetailsChanged = vm::onMaskedPayerDetailsChanged,
                        onDueDateChanged = vm::onDueDateChanged,
                        onPrintOfflineReceipt = { printable ->
                            posScope.launch {
                                val printerCfg = kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) {
                                    com.muhaasib.app.core.printing.PrinterPreferences(posContext).load()
                                }
                                com.muhaasib.app.core.printing.OfflineReceiptPdfGenerator.printReceipt(
                                    posContext,
                                    printerCfg,
                                    printable,
                                ).onSuccess { msg ->
                                    snackbarHostState.showSnackbar(msg)
                                }.onFailure { err ->
                                    snackbarHostState.showSnackbar(err.message ?: "Local print failed.")
                                }
                            }
                        },
                        onSubmitCheckout = vm::submitOnlineCheckout,
                        onDismissReceipt = vm::dismissReceipt,
                        onDismissError = vm::dismissError,
                        onConfirmSaveWithOwnerReview = vm::confirmSaveWithOwnerReview,
                        onDismissQueueLimitPrompt = vm::dismissQueueLimitPrompt,
                        onDismissOfflineReceipt = vm::dismissOfflineReceipt,
                        onBarcodeScanned = vm::onBarcodeScanned,
                        onSelectBarcodeMatch = vm::addBarcodeMatchToCart,
                        onDismissBarcodeMatches = vm::dismissBarcodeMatches,
                    )
                }
                composable(AppRoutes.INVENTORY) {
                    val vm = bindings.inventoryViewModel(sessionStoreOwner)
                    val invState by vm.uiState.collectAsStateWithLifecycle()
                    val context = LocalContext.current
                    LaunchedEffect(vm) {
                        vm.messages.collect { snackbarHostState.showSnackbar(it) }
                    }
                    LaunchedEffect(vm) {
                        vm.labelPdfEvents.collect { (jobName, bytes) ->
                            com.muhaasib.app.ui.components.PdfPrintHelper.printPdfBytes(context, jobName, bytes)
                        }
                    }
                    InventoryScreen(
                        state = invState,
                        onSearchQueryChanged = vm::onSearchQueryChanged,
                        onCategorySelected = vm::onCategorySelected,
                        onSync = vm::sync,
                        onSaveProduct = vm::saveProduct,
                        onOpenProductEditor = { product -> vm.loadProductDetailForEditor(product?.id) },
                        onCloseProductEditor = vm::clearProductDetailForEditor,
                        onRecordStockIn = vm::recordStockIn,
                        onDismissActionError = vm::dismissActionError,
                        onDismissError = vm::dismissError,
                        onOpenBarcodeManager = vm::openBarcodeManager,
                        onSelectBarcodeVariant = vm::selectBarcodeVariant,
                        onAddVariantBarcode = vm::addVariantBarcode,
                        onGenerateInternalBarcode = vm::generateInternalBarcode,
                        onDeleteVariantBarcode = vm::deleteVariantBarcode,
                        onPrintBarcodeLabel = vm::printBarcodeLabel,
                        onCloseBarcodeManager = vm::closeBarcodeManager,
                        onCategorySearchChanged = vm::onCategorySearchQueryChanged,
                        onShowInactiveCategoriesChanged = vm::onShowInactiveCategoriesChanged,
                        onRefreshCategories = vm::refreshCategories,
                        onDismissCategoriesError = vm::dismissCategoriesError,
                        onSaveCategory = vm::saveCategory,
                        onToggleCategoryActive = vm::toggleCategoryActive,
                    )
                }
                composable(AppRoutes.LEDGER) {
                    LedgerHubScreen(
                        selectedTab = selectedLedgerTab,
                        onSelectTab = { selectedLedgerTab = it },
                        customersContent = {
                            val vm = bindings.customersViewModel(sessionStoreOwner)
                            val custState by vm.uiState.collectAsStateWithLifecycle()
                            LaunchedEffect(vm) {
                                vm.messages.collect { snackbarHostState.showSnackbar(it) }
                            }
                            CustomersScreen(
                                state = custState,
                                isActive = selectedLedgerTab == LedgerSubTab.CUSTOMERS,
                                onSearchQueryChanged = vm::onSearchQueryChanged,
                                onSyncCustomers = vm::syncCustomers,
                                onCreateCustomer = vm::createCustomer,
                                onOpenCustomer = vm::openCustomerAccount,
                                onRecordPayment = vm::recordBillPayment,
                                onReconcilePendingRetry = vm::reconcilePendingPayment,
                                onCloseCustomerAccount = vm::closeCustomerAccount,
                                onSelectOverdueTab = vm::selectOverdueTab,
                                onSetOverdueFilters = vm::setOverdueFilters,
                                onRefreshOverdue = vm::loadOverdueBills,
                                onLoadMoreOverdue = vm::loadMoreOverdueBills,
                                onOpenReminderComposer = { cId, cName, cPhone, sId, inv, prefilled, udhaariId ->
                                    vm.openReminderComposer(cId, cName, cPhone, sId, inv, prefilled, customerUdhaariId = udhaariId)
                                },
                                onOpenCustomerSavings = { cId, cName ->
                                    pendingSavingsCustomer = cId to cName
                                    navController.navigate(AppRoutes.SAVINGS) {
                                        launchSingleTop = true
                                    }
                                },
                                onUpdateReminderComposer = vm::updateReminderComposer,
                                onSendReminder = vm::logSentReminder,
                                onCloseReminderComposer = vm::closeReminderComposer,
                                onUpdateSaleDueDate = vm::updateSaleDueDate,
                                onOpenAddUdhaari = vm::openAddUdhaariDialog,
                                onUpdateUdhaariForm = vm::updateUdhaariForm,
                                onUseExistingCustomerForUdhaari = vm::useExistingCustomerForUdhaari,
                                onSubmitUdhaari = vm::submitUdhaari,
                                onCloseAddUdhaari = vm::closeAddUdhaariDialog,
                                onOpenReverseUdhaari = vm::openReverseUdhaariDialog,
                                onUpdateReverseUdhaariReason = vm::updateReverseUdhaariReason,
                                onConfirmReverseUdhaari = vm::confirmReverseUdhaari,
                                onCloseReverseUdhaari = vm::closeReverseUdhaariDialog,
                                onOpenAllocatePayment = vm::openAllocatePaymentDialog,
                                onSubmitManualAllocation = vm::submitManualAllocation,
                                onAllocatePaymentFifo = vm::allocatePaymentFifo,
                                onAllocateAllPaymentsFifo = vm::allocateAllPaymentsFifo,
                                onCloseAllocatePayment = vm::closeAllocatePaymentDialog,
                                onLoadMoreUdhaari = vm::loadMoreUdhaari,
                                onLoadMoreAccountPayments = vm::loadMoreAccountPayments,
                                onLoadMoreSales = vm::loadMoreSales,
                                onDismissPaymentError = vm::dismissPaymentDialogError,
                                onDismissListRefreshError = vm::dismissListRefreshError,
                                onDismissCreateError = vm::dismissCreateError,
                                onDismissError = vm::dismissError,
                            )
                        },
                        salesContent = {
                            val vm = bindings.salesViewModel(sessionStoreOwner)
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
                                onReconcilePendingRetry = vm::reconcilePendingPayment,
                                onUpdateSaleDueDate = vm::updateSaleDueDate,
                                onCloseSaleDetail = vm::closeSaleDetail,
                                onDismissPaymentError = vm::dismissPaymentDialogError,
                                onDismissListRefreshError = vm::dismissListRefreshError,
                                onDismissError = vm::dismissError,
                            )
                        },
                    )
                }
                composable(AppRoutes.MORE) {
                    LaunchedEffect(approvalsVm, session.isOwner) {
                        if (session.isOwner) {
                            approvalsVm?.refreshPendingCount()
                        }
                    }
                    val badges = if (session.isOwner && (approvalsState?.pendingCount ?: 0) > 0) {
                        mapOf(ModuleId.APPROVALS to (approvalsState?.pendingCount ?: 0))
                    } else {
                        emptyMap()
                    }
                    MoreModulesScreen(
                        session = session,
                        moduleBadges = badges,
                        activeBranchName = shellState.activeBranch?.name,
                        onOpenRoute = { route ->
                            if (
                                (route == AppRoutes.APPROVALS ||
                                    route == AppRoutes.EMPLOYEE_ADVANCES ||
                                    route == AppRoutes.OPENING_BALANCES ||
                                    route == AppRoutes.ADMIN_ACCESS ||
                                    route == AppRoutes.DIAGNOSTICS ||
                                    route == AppRoutes.DOCUMENTS ||
                                    route == AppRoutes.LIABILITIES ||
                                    route == AppRoutes.KEY_MANAGEMENT) &&
                                !session.isOwner
                            ) {
                                return@MoreModulesScreen
                            }
                            if (route == AppRoutes.REPORTS && !session.isOwner && BackendPermissions.REPORTS_PROFIT_VIEW !in session.permissions) return@MoreModulesScreen
                            navController.navigate(route) {
                                launchSingleTop = true
                            }
                        },
                    )
                }
                composable(AppRoutes.APPROVALS) {
                    val vm = approvalsVm
                    val state = approvalsState
                    val approvedMsg by rememberUpdatedState(stringResource(R.string.approvals_toast_approved))
                    val rejectedMsg by rememberUpdatedState(stringResource(R.string.approvals_toast_rejected))
                    if (vm != null && state != null) {
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                val msg = when (event) {
                                    ApprovalEvent.APPROVED -> approvedMsg
                                    ApprovalEvent.REJECTED -> rejectedMsg
                                }
                                snackbarHostState.showSnackbar(msg)
                            }
                        }
                        ApprovalsScreen(
                            state = state,
                            onSelectFilter = vm::selectFilter,
                            onSelectOperationType = vm::selectOperationType,
                            onSetBranchScoped = vm::setBranchScoped,
                            onRefresh = { vm.refresh() },
                            onLoadMore = vm::loadMore,
                            onOpenDetail = vm::openDetail,
                            onCloseDetail = vm::closeDetail,
                            onRetryDetailReload = vm::retrySelectedDetailReload,
                            onApprove = vm::approve,
                            onReject = vm::reject,
                            onDismissError = vm::dismissError,
                            onDismissActionError = vm::dismissActionError,
                        )
                    } else {
                        ApprovalsScreen(
                            state = com.muhaasib.app.ui.approvals.ApprovalsUiState(session = session),
                            onSelectFilter = {},
                            onSelectOperationType = {},
                            onSetBranchScoped = {},
                            onRefresh = {},
                            onLoadMore = {},
                            onOpenDetail = {},
                            onCloseDetail = {},
                            onApprove = { _, _ -> },
                            onReject = { _, _ -> },
                            onDismissError = {},
                            onDismissActionError = {},
                        )
                    }
                }
                composable(AppRoutes.CASH) {
                    val vm = bindings.cashViewModel(sessionStoreOwner)
                    val cashState by vm.uiState.collectAsStateWithLifecycle()
                    LaunchedEffect(vm) {
                        vm.messages.collect { snackbarHostState.showSnackbar(it) }
                    }
                    CashScreen(
                        state = cashState,
                        onSelectTab = vm::selectTab,
                        onSetIncludeInactive = vm::setIncludeInactiveAccounts,
                        onRefresh = vm::refreshAll,
                        onEnsureDefaultAccounts = vm::ensureDefaultAccounts,
                        onCreateAccount = vm::createAccount,
                        onUpdateAccount = vm::updateAccount,
                        onToggleAccountStatus = vm::toggleAccountStatus,
                        onOpenAccountLedger = vm::openAccountLedger,
                        onCloseAccountLedger = vm::closeAccountLedger,
                        onPrepareTransfer = vm::prepareTransferConfirmation,
                        onConfirmTransfer = vm::confirmCreateTransfer,
                        onDismissTransferConfirmation = vm::dismissTransferConfirmation,
                        onOpenTransferDetail = vm::openTransferDetail,
                        onCloseTransferDetail = vm::closeTransferDetail,
                        onReverseTransfer = vm::reverseTransfer,
                        onOpenDailySession = vm::openDailySession,
                        onOpenSessionDetail = vm::openSessionDetail,
                        onCloseSessionDetail = vm::closeSessionDetail,
                        onSubmitClosing = vm::submitClosing,
                        onApproveClosing = vm::approveClosing,
                        onRejectClosing = vm::rejectClosing,
                        onReopenSession = vm::reopenSession,
                        onDismissError = vm::dismissError,
                        onDismissActionError = vm::dismissActionError,
                    )
                }
                composable(AppRoutes.EXPENSES) {
                    val vm = bindings.expensesViewModel?.invoke(sessionStoreOwner)
                    val latestContext by rememberUpdatedState(LocalContext.current)
                    if (vm != null) {
                        val expensesState by vm.uiState.collectAsStateWithLifecycle()
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                val msgRes = when (event) {
                                    ExpenseEvent.EXPENSE_CREATED -> R.string.expenses_toast_created
                                    ExpenseEvent.EXPENSE_CREATED_ATTACHMENT_FAILED -> R.string.expenses_toast_created_attachment_failed
                                    ExpenseEvent.ATTACHMENT_UPLOADED -> R.string.expenses_toast_receipt_uploaded
                                    ExpenseEvent.APPROVAL_REQUESTED -> R.string.expenses_toast_approval_requested
                                    ExpenseEvent.CATEGORY_CREATED -> R.string.expenses_toast_category_created
                                    ExpenseEvent.CATEGORY_UPDATED -> R.string.expenses_toast_category_updated
                                    ExpenseEvent.CATEGORY_DEACTIVATED -> R.string.expenses_toast_category_deactivated
                                    ExpenseEvent.CATEGORY_ACTIVATED -> R.string.expenses_toast_category_activated
                                }
                                snackbarHostState.showSnackbar(latestContext.getString(msgRes))
                            }
                        }
                        ExpensesScreen(
                            state = expensesState,
                            activeBranchName = shellState.activeBranch?.name,
                            onSelectTab = vm::selectTab,
                            onSelectStatusFilter = vm::selectStatusFilter,
                            onSetBranchScoped = vm::setBranchScoped,
                            onSetCategoryFilter = vm::setCategoryFilter,
                            onApplyDateRange = vm::setDateRange,
                            onRefresh = vm::refresh,
                            onLoadMore = vm::loadMore,
                            onLoadMoreApprovals = vm::loadMoreApprovals,
                            onOpenCreateDialog = vm::openCreateExpenseDialog,
                            onOpenCreateFromApproval = vm::openCreateExpenseFromApproval,
                            onDismissCreateDialog = vm::dismissCreateDialog,
                            onDiscardUnresolvedAttempt = vm::discardUnresolvedCreateAttempt,
                            onDraftDescriptionChanged = vm::updateDraftDescription,
                            onDraftAmountChanged = vm::updateDraftAmount,
                            onDraftCategoryChanged = vm::updateDraftCategory,
                            onDraftDateChanged = vm::updateDraftDate,
                            onDraftPaymentModeChanged = vm::updateDraftPaymentMode,
                            onDraftPaymentAccountChanged = vm::updateDraftPaymentAccount,
                            onDraftNotesChanged = vm::updateDraftNotes,
                            onDraftApprovalReasonChanged = vm::updateDraftApprovalReason,
                            onDraftAttachmentSelected = vm::setDraftAttachment,
                            onDraftAttachmentError = { err -> vm.reportAttachmentError(err) },
                            onSubmitCreateExpense = vm::submitCreateExpense,
                            onSubmitApprovalRequest = vm::submitApprovalRequestForDraft,
                            onOpenExpenseDetail = vm::openExpenseDetail,
                            onCloseExpenseDetail = vm::closeExpenseDetail,
                            onUploadDetailAttachment = vm::uploadDetailAttachment,
                            onRetryDetailAttachmentUpload = vm::retryDetailAttachmentUpload,
                            onDismissDetailAttachmentError = vm::dismissDetailAttachmentError,
                            onOpenCreateCategoryDialog = vm::openCreateCategoryDialog,
                            onOpenEditCategoryDialog = vm::openEditCategoryDialog,
                            onDismissCategoryDialog = vm::dismissCategoryDialog,
                            onCategoryNameChanged = vm::updateCategoryNameInput,
                            onSubmitCategoryDialog = vm::submitCategoryDialog,
                            onToggleCategoryActive = vm::toggleCategoryActive,
                            onDismissError = vm::dismissError,
                            onDismissActionError = vm::dismissActionError,
                        )
                    }
                }
                composable(AppRoutes.SUPPLIERS_PURCHASES) {
                    val vm = bindings.suppliersViewModel?.invoke(sessionStoreOwner)
                    val ocrVm = bindings.invoiceExtractionViewModel?.invoke(sessionStoreOwner)
                    val latestContext by rememberUpdatedState(LocalContext.current)
                    if (vm != null) {
                        val suppliersState by vm.uiState.collectAsStateWithLifecycle()
                        val ocrState = ocrVm?.uiState?.collectAsStateWithLifecycle()?.value
                        if (ocrVm != null) {
                            LaunchedEffect(ocrVm) {
                                ocrVm.events.collect { event ->
                                    val msgRes = when (event) {
                                        InvoiceExtractionEvent.DRAFT_SAVED -> R.string.ocr_toast_draft_saved
                                        InvoiceExtractionEvent.REVIEW_SAVED -> R.string.ocr_toast_review_saved
                                        InvoiceExtractionEvent.POSTED -> {
                                            vm.refreshAll()
                                            R.string.ocr_toast_posted
                                        }
                                        InvoiceExtractionEvent.REJECTED -> R.string.ocr_toast_rejected
                                    }
                                    snackbarHostState.showSnackbar(latestContext.getString(msgRes))
                                }
                            }
                        }
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                val msgRes = when (event) {
                                    SupplierEvent.SUPPLIER_CREATED -> R.string.suppliers_toast_created
                                    SupplierEvent.SUPPLIER_UPDATED -> R.string.suppliers_toast_updated
                                    SupplierEvent.TRANSACTION_RECORDED -> R.string.suppliers_toast_txn_recorded
                                    SupplierEvent.PURCHASE_RECORDED -> R.string.suppliers_toast_purchase_recorded
                                    SupplierEvent.PURCHASE_RECORDED_ATTACHMENT_FAILED -> R.string.suppliers_toast_purchase_attachment_failed
                                    SupplierEvent.PURCHASE_RECLASSIFIED -> R.string.suppliers_toast_purchase_reclassified
                                    SupplierEvent.ATTACHMENT_UPLOADED -> R.string.suppliers_toast_attachment_uploaded
                                    SupplierEvent.APPROVAL_REQUESTED -> R.string.suppliers_toast_approval_requested
                                    SupplierEvent.RETURN_CREATED -> R.string.suppliers_toast_return_created
                                    SupplierEvent.RETURN_PDF_ARCHIVED -> R.string.suppliers_toast_return_pdf_archived
                                }
                                snackbarHostState.showSnackbar(latestContext.getString(msgRes))
                            }
                        }
                        LaunchedEffect(vm) {
                            vm.returnNotePdfEvents.collect { (jobName, bytes) ->
                                com.muhaasib.app.ui.components.PdfPrintHelper.printPdfBytes(latestContext, jobName, bytes)
                            }
                        }
                        SuppliersAndPurchasesScreen(
                            state = suppliersState,
                            activeBranchName = shellState.activeBranch?.name,
                            onSelectTab = vm::selectTab,
                            onRefreshAll = vm::refreshAll,
                            onSyncProducts = vm::syncProductsForPicker,
                            onSupplierSearchChanged = vm::updateSupplierSearch,
                            onSearchSuppliers = { vm.loadSuppliers(page = 1, append = false) },
                            onLoadMoreSuppliers = vm::loadMoreSuppliers,
                            onOpenCreateSupplier = vm::openCreateSupplierDialog,
                            onOpenEditSupplier = vm::openEditSupplierDialog,
                            onUpdateSupplierForm = vm::updateSupplierForm,
                            onDismissSupplierForm = vm::dismissSupplierForm,
                            onSubmitSupplierForm = vm::submitSupplierForm,
                            onOpenSupplierDetail = vm::openSupplierDetail,
                            onCloseSupplierDetail = vm::closeSupplierDetail,
                            onSetLedgerTypeFilter = vm::setLedgerTypeFilter,
                            onLoadMoreSupplierTxns = vm::loadMoreSupplierTransactions,
                            onOpenRecordTransaction = { vm.openRecordTransactionDialog(it) },
                            onUpdateTransactionDraft = vm::updateTransactionDraft,
                            onDismissTransactionDialog = vm::dismissTransactionDialog,
                            onDiscardTransactionRetry = vm::discardTransactionRetryAttempt,
                            onSubmitTransaction = vm::submitTransaction,
                            onRequestTransactionApproval = vm::requestApprovalForTransactionDraft,
                            onSetPurchaseBranchScoped = vm::setPurchaseBranchScoped,
                            onSetPurchaseClassificationFilter = vm::setPurchaseClassificationFilter,
                            onLoadMorePurchases = vm::loadMorePurchases,
                            onOpenNewPurchase = vm::openNewPurchaseDialog,
                            onUpdatePurchaseDraft = vm::updatePurchaseDraft,
                            onSetPurchaseDraftAttachment = vm::setPurchaseDraftAttachment,
                            onReportAttachmentError = vm::reportPurchaseAttachmentError,
                            onDismissPurchaseDialog = vm::dismissPurchaseDialog,
                            onDiscardPurchaseRetry = vm::discardPurchaseRetryAttempt,
                            onSubmitPurchase = vm::submitPurchase,
                            onRequestPurchaseApproval = vm::requestApprovalForPurchaseDraft,
                            onOpenPurchaseDetail = vm::openPurchaseDetail,
                            onClosePurchaseDetail = vm::closePurchaseDetail,
                            onUploadDetailAttachment = vm::uploadDetailPurchaseAttachment,
                            onRetryDetailAttachment = vm::retryDetailPurchaseAttachment,
                            onOpenReclassifyDialog = vm::openReclassifyDialog,
                            onUpdateReclassifyDraft = vm::updateReclassifyDraft,
                            onDismissReclassifyDialog = vm::dismissReclassifyDialog,
                            onDiscardReclassifyRetry = vm::discardReclassifyRetryAttempt,
                            onSubmitReclassify = vm::submitReclassify,
                            onSelectReturnsSupplier = vm::selectReturnsSupplier,
                            onRefreshReturns = { vm.loadReturnsForSelectedSupplier(page = 1, append = false) },
                            onLoadMoreReturns = vm::loadMoreReturns,
                            onOpenCreateReturn = { vm.openCreateReturnDialog() },
                            onUpdateReturnDraft = vm::updateReturnDraft,
                            onAddReturnLine = vm::addReturnLine,
                            onRemoveReturnLine = vm::removeReturnLine,
                            onUpdateReturnLine = vm::updateReturnLine,
                            onDismissReturnDialog = vm::dismissReturnDialog,
                            onDiscardReturnRetry = vm::discardReturnRetryAttempt,
                            onSubmitReturn = vm::submitSupplierReturn,
                            onPrintReturnNotePdf = vm::printReturnNotePdf,
                            onArchiveReturnNotePdf = vm::archiveReturnNotePdf,
                            onDismissSuppliersError = vm::dismissSuppliersError,
                            onDismissSupplierDetailError = vm::dismissSupplierDetailError,
                            onDismissPurchasesError = vm::dismissPurchasesError,
                            onDismissPurchaseDetailError = vm::dismissPurchaseDetailError,
                            onDismissReturnsError = vm::dismissReturnsError,
                            onDismissActionError = vm::dismissActionError,
                            onLoadMorePurchaseInvoices = vm::loadMorePurchaseInvoices,
                            onOpenNewPurchaseInvoice = vm::openNewPurchaseInvoiceDialog,
                            onUpdatePurchaseInvoiceDraft = vm::updatePurchaseInvoiceDraft,
                            onAddPurchaseInvoiceLine = vm::addPurchaseInvoiceLine,
                            onRemovePurchaseInvoiceLine = vm::removePurchaseInvoiceLine,
                            onUpdatePurchaseInvoiceLine = vm::updatePurchaseInvoiceLine,
                            onSelectProductForInvoiceLine = vm::selectProductForInvoiceLine,
                            onStartNewProductForInvoiceLine = vm::startNewProductForInvoiceLine,
                            onPurchaseBarcodeScanned = vm::onPurchaseBarcodeScanned,
                            onSearchHsn = vm::searchHsnCodes,
                            onApplyBoxLabelOcr = vm::applyBoxLabelOcrResult,
                            onSearchPickerProducts = vm::searchProductsForPicker,
                            onSetPurchaseInvoiceDraftAttachment = vm::setPurchaseInvoiceDraftAttachment,
                            onDismissPurchaseInvoiceDialog = vm::dismissPurchaseInvoiceDialog,
                            onDiscardPurchaseInvoiceRetry = vm::discardPurchaseInvoiceRetryAttempt,
                            onSubmitPurchaseInvoice = vm::submitPurchaseInvoice,
                            onRequestPurchaseInvoiceApproval = vm::requestApprovalForPurchaseInvoiceDraft,
                            onOpenPurchaseInvoiceDetail = vm::openPurchaseInvoiceDetail,
                            onClosePurchaseInvoiceDetail = vm::closePurchaseInvoiceDetail,
                            onUploadDetailInvoiceAttachment = vm::uploadDetailInvoiceAttachment,
                            onRetryDetailInvoiceAttachment = vm::retryDetailInvoiceAttachment,
                            onOpenReclassifyInvoiceDialog = vm::openReclassifyInvoiceDialog,
                            onUpdateReclassifyInvoiceDraft = vm::updateReclassifyInvoiceDraft,
                            onDismissReclassifyInvoiceDialog = vm::dismissReclassifyInvoiceDialog,
                            onDiscardReclassifyInvoiceRetry = vm::discardReclassifyInvoiceRetryAttempt,
                            onSubmitReclassifyInvoice = vm::submitReclassifyInvoice,
                            ocrAvailable = ocrState?.isAvailable == true,
                            pendingOcrDraftCount = ocrState?.pendingDraftCount ?: 0,
                            onOpenInvoiceOcr = { ocrVm?.openSheet() },
                        )
                        if (ocrVm != null && ocrState != null) {
                            InvoiceExtractionHost(state = ocrState, viewModel = ocrVm)
                        }
                    }
                }
                composable(AppRoutes.TRANSFERS) {
                    val vm = bindings.transfersViewModel?.invoke(sessionStoreOwner)
                    val latestContext by rememberUpdatedState(LocalContext.current)
                    if (vm != null) {
                        val transfersState by vm.uiState.collectAsStateWithLifecycle()
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                val msgRes = when (event) {
                                    TransferEvent.CREATED_DRAFT -> R.string.transfers_toast_created_draft
                                    TransferEvent.CREATED_DISPATCHED -> R.string.transfers_toast_created_dispatched
                                    TransferEvent.DISPATCHED -> R.string.transfers_toast_dispatched
                                    TransferEvent.RECEIVED -> R.string.transfers_toast_received
                                    TransferEvent.DISCREPANCY_CLOSED -> R.string.transfers_toast_discrepancy_closed
                                }
                                snackbarHostState.showSnackbar(latestContext.getString(msgRes))
                            }
                        }
                        TransfersScreen(
                            state = transfersState,
                            onSelectStatusFilter = vm::selectStatusFilter,
                            onSelectDirectionFilter = vm::selectDirectionFilter,
                            onSetBranchScoped = vm::setBranchScoped,
                            onRefresh = vm::refresh,
                            onLoadMore = vm::loadMore,
                            onOpenDetail = vm::openDetail,
                            onCloseDetail = vm::closeDetail,
                            onOpenCreateDialog = vm::openCreateDialog,
                            onUpdateCreateDraft = vm::updateCreateDraft,
                            onDismissCreateDialog = vm::dismissCreateDialog,
                            onDiscardCreateRetry = vm::discardCreateRetryAttempt,
                            onSubmitCreate = vm::submitCreateTransfer,
                            onScanBarcodeForCreateProduct = vm::scanBarcodeForCreateProduct,
                            onAppendImeiToCreateDraft = vm::appendImeiToCreateDraft,
                            onSyncProducts = vm::syncProductsForPicker,
                            onDispatchSelected = vm::dispatchSelectedTransfer,
                            onOpenReceiveDialog = vm::openReceiveDialog,
                            onUpdateReceiveDraft = vm::updateReceiveDraft,
                            onSetReceiveImeiOutcome = vm::setReceiveImeiOutcome,
                            onScanImeiForReceive = vm::scanImeiForReceive,
                            onPrefillReceiveFull = vm::prefillReceiveFull,
                            onDismissReceiveDialog = vm::dismissReceiveDialog,
                            onDiscardReceiveRetry = vm::discardReceiveRetryAttempt,
                            onSubmitReceive = vm::submitReceiveTransfer,
                            onOpenCloseDiscrepancyDialog = vm::openCloseDiscrepancyDialog,
                            onUpdateCloseDiscrepancyReason = vm::updateCloseDiscrepancyReason,
                            onDismissCloseDiscrepancyDialog = vm::dismissCloseDiscrepancyDialog,
                            onDiscardCloseDiscrepancyRetry = vm::discardCloseDiscrepancyRetryAttempt,
                            onSubmitCloseDiscrepancy = vm::submitCloseDiscrepancy,
                            onDismissListError = vm::dismissListError,
                            onDismissDetailError = vm::dismissDetailError,
                            onDismissActionError = vm::dismissActionError,
                        )
                    }
                }
                composable(AppRoutes.WARRANTIES) {
                    val vm = bindings.warrantiesViewModel?.invoke(sessionStoreOwner)
                    val latestContext by rememberUpdatedState(LocalContext.current)
                    if (vm != null) {
                        val warrantiesState by vm.uiState.collectAsStateWithLifecycle()
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                val msgRes = when (event) {
                                    WarrantyEvent.SERIAL_ATTACHED -> R.string.warranties_toast_serial_attached
                                    WarrantyEvent.SERIAL_ATTACHED_AND_ACTIVATED -> R.string.warranties_toast_serial_attached_activated
                                    WarrantyEvent.WARRANTY_ACTIVATED -> R.string.warranties_toast_activated
                                }
                                snackbarHostState.showSnackbar(latestContext.getString(msgRes))
                            }
                        }
                        WarrantiesScreen(
                            state = warrantiesState,
                            onSelectTab = vm::selectTab,
                            onSetBranchScoped = vm::setBranchScoped,
                            onSearchQueryChanged = vm::updateSearchQuery,
                            onApplySearch = vm::applySearch,
                            onSelectSerialStatus = vm::selectSerialStatus,
                            onSelectWarrantyStatus = vm::selectWarrantyStatus,
                            onRefresh = vm::refresh,
                            onLoadMore = vm::loadMore,
                            onOpenDetail = vm::openDetail,
                            onCloseDetail = vm::closeDetail,
                            onOpenAttachSerial = vm::openAttachSerialDialog,
                            onUpdateAttachSerial = vm::updateAttachSerialDraft,
                            onDismissAttachSerial = vm::dismissAttachSerialDialog,
                            onDiscardAttachRetry = vm::discardAttachRetryAttempt,
                            onSubmitAttachSerial = vm::submitAttachSerial,
                            onOpenActivateWarranty = vm::openActivateWarrantyDialog,
                            onUpdateActivateWarranty = vm::updateActivateWarrantyDraft,
                            onDismissActivateWarranty = vm::dismissActivateWarrantyDialog,
                            onDiscardActivateRetry = vm::discardActivateRetryAttempt,
                            onSubmitActivateWarranty = vm::submitActivateWarranty,
                            onDismissListError = vm::dismissListError,
                            onDismissDetailError = vm::dismissDetailError,
                            onDismissActionError = vm::dismissActionError,
                        )
                    }
                }
                composable(AppRoutes.WASOOLI) {
                    val vm = bindings.wasooliViewModel?.invoke(sessionStoreOwner)
                    val latestContext by rememberUpdatedState(LocalContext.current)
                    if (vm != null) {
                        val wasooliState by vm.uiState.collectAsStateWithLifecycle()
                        LaunchedEffect(vm, realtimeRefreshSignals) {
                            if (realtimeRefreshSignals != null) {
                                realtimeRefreshSignals.collect { scopes ->
                                    if ("all" in scopes || "wasooli" in scopes) {
                                        vm.refreshAll()
                                    }
                                }
                            }
                        }
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                val msgRes = when (event) {
                                    WasooliEvent.ASSIGNMENT_CREATED -> R.string.wasooli_toast_assignment_created
                                    WasooliEvent.ASSIGNMENT_UPDATED -> R.string.wasooli_toast_assignment_updated
                                    WasooliEvent.ASSIGNMENT_COMPLETED -> R.string.wasooli_toast_assignment_completed
                                    WasooliEvent.ASSIGNMENT_CANCELLED -> R.string.wasooli_toast_assignment_cancelled
                                    WasooliEvent.COLLECTION_RECORDED -> R.string.wasooli_toast_collection_recorded
                                    WasooliEvent.DIRECT_COLLECTION_RECORDED -> R.string.wasooli_toast_direct_collection_recorded
                                    WasooliEvent.DEPOSIT_SUBMITTED -> R.string.wasooli_toast_deposit_submitted
                                    WasooliEvent.DEPOSIT_VERIFIED -> R.string.wasooli_toast_deposit_verified
                                    WasooliEvent.DEPOSIT_REJECTED -> R.string.wasooli_toast_deposit_rejected
                                }
                                snackbarHostState.showSnackbar(latestContext.getString(msgRes))
                            }
                        }
                        WasooliScreen(
                            state = wasooliState,
                            onSelectTab = vm::selectTab,
                            onSetBranchScoped = vm::setBranchScoped,
                            onSetWorkerFilter = vm::setWorkerFilter,
                            onSetLedgerWorker = vm::setLedgerWorker,
                            onSetAssignmentStatusFilter = vm::setAssignmentStatusFilter,
                            onSetCollectionSourceFilter = vm::setCollectionSourceFilter,
                            onSetDepositStatusFilter = vm::setDepositStatusFilter,
                            onRefreshAll = vm::refreshAll,
                            onSyncCustomers = vm::syncCustomers,
                            onLoadMoreAssignments = vm::loadMoreAssignments,
                            onLoadMoreCollections = vm::loadMoreCollections,
                            onLoadMoreDeposits = vm::loadMoreDeposits,
                            onOpenAssignmentDetail = vm::openAssignmentDetail,
                            onCloseAssignmentDetail = vm::closeAssignmentDetail,
                            onOpenCreateAssignment = vm::openCreateAssignmentDialog,
                            onUpdateCreateAssignmentDraft = vm::updateCreateAssignmentDraft,
                            onDismissCreateAssignment = vm::dismissCreateAssignmentDialog,
                            onDiscardCreateAssignmentRetry = vm::discardCreateAssignmentRetry,
                            onSubmitCreateAssignment = vm::submitCreateAssignment,
                            onOpenEditAssignment = vm::openEditAssignmentDialog,
                            onUpdateEditAssignmentDraft = vm::updateEditAssignmentDraft,
                            onDismissEditAssignment = vm::dismissEditAssignmentDialog,
                            onSubmitEditAssignment = vm::submitEditAssignment,
                            onMarkAssignmentCompleted = vm::markAssignmentCompleted,
                            onOpenCancelAssignment = vm::openCancelAssignmentDialog,
                            onUpdateCancelAssignmentReason = vm::updateCancelAssignmentReason,
                            onDismissCancelAssignment = vm::dismissCancelAssignmentDialog,
                            onSubmitCancelAssignment = vm::submitCancelAssignment,
                            onOpenRecordCollection = vm::openRecordCollectionDialog,
                            onUpdateRecordCollectionDraft = vm::updateRecordCollectionDraft,
                            onDismissRecordCollection = vm::dismissRecordCollectionDialog,
                            onDiscardRecordCollectionRetry = vm::discardRecordCollectionRetry,
                            onSubmitRecordCollection = vm::submitRecordCollection,
                            onOpenDirectOwnerCollection = vm::openDirectOwnerCollectionDialog,
                            onUpdateDirectOwnerCollectionDraft = vm::updateDirectOwnerCollectionDraft,
                            onDismissDirectOwnerCollection = vm::dismissDirectOwnerCollectionDialog,
                            onDiscardDirectOwnerCollectionRetry = vm::discardDirectOwnerCollectionRetry,
                            onSubmitDirectOwnerCollection = vm::submitDirectOwnerCollection,
                            onOpenSubmitDeposit = vm::openSubmitDepositDialog,
                            onUpdateSubmitDepositDraft = vm::updateSubmitDepositDraft,
                            onDismissSubmitDeposit = vm::dismissSubmitDepositDialog,
                            onDiscardSubmitDepositRetry = vm::discardSubmitDepositRetry,
                            onSubmitDeposit = vm::submitDeposit,
                            onOpenVerifyDeposit = vm::openVerifyDepositDialog,
                            onUpdateVerifyDepositDraft = vm::updateVerifyDepositDraft,
                            onDismissVerifyDeposit = vm::dismissVerifyDepositDialog,
                            onDiscardVerifyDepositRetry = vm::discardVerifyDepositRetry,
                            onSubmitVerifyDeposit = vm::submitVerifyDeposit,
                            onOpenRejectDeposit = vm::openRejectDepositDialog,
                            onUpdateRejectDepositReason = vm::updateRejectDepositReason,
                            onDismissRejectDeposit = vm::dismissRejectDepositDialog,
                            onDiscardRejectDepositRetry = vm::discardRejectDepositRetry,
                            onSubmitRejectDeposit = vm::submitRejectDeposit,
                            onDismissAssignmentsError = vm::dismissAssignmentsError,
                            onDismissAssignmentDetailError = vm::dismissAssignmentDetailError,
                            onDismissCollectionsError = vm::dismissCollectionsError,
                            onDismissDepositsError = vm::dismissDepositsError,
                            onDismissLedgerError = vm::dismissLedgerError,
                            onDismissReportError = vm::dismissReportError,
                            onDismissActionError = vm::dismissActionError,
                            onRetryWorkers = vm::loadWorkers,
                            onDismissWorkersError = vm::dismissWorkersError,
                        )
                    }
                }
                composable(AppRoutes.SAVINGS) {
                    val vm = bindings.savingsViewModel?.invoke(sessionStoreOwner)
                    val latestContext by rememberUpdatedState(LocalContext.current)
                    if (vm != null) {
                        val savingsState by vm.uiState.collectAsStateWithLifecycle()
                        LaunchedEffect(vm, pendingSavingsCustomer) {
                            val target = pendingSavingsCustomer
                            if (target != null) {
                                pendingSavingsCustomer = null
                                vm.openCustomerById(target.first, target.second)
                            }
                        }
                        LaunchedEffect(vm, realtimeRefreshSignals) {
                            if (realtimeRefreshSignals != null) {
                                realtimeRefreshSignals.collect { scopes ->
                                    if ("all" in scopes || "approvals" in scopes || "customers" in scopes || "savings" in scopes) {
                                        vm.refreshAll()
                                    }
                                }
                            }
                        }
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                val msgRes = when (event) {
                                    SavingsEvent.CUSTOMER_ENROLLED -> R.string.savings_toast_enrolled
                                    SavingsEvent.ACCOUNT_CLOSED -> R.string.savings_toast_closed
                                    SavingsEvent.ACCOUNT_REOPENED -> R.string.savings_toast_reopened
                                    SavingsEvent.DEPOSIT_RECORDED -> R.string.savings_toast_deposit_recorded
                                    SavingsEvent.BONUS_RECORDED -> R.string.savings_toast_bonus_recorded
                                    SavingsEvent.WITHDRAWAL_RECORDED -> R.string.savings_toast_withdrawal_recorded
                                    SavingsEvent.TRANSFER_RECORDED -> R.string.savings_toast_transfer_recorded
                                    SavingsEvent.UDHAAR_SETTLED -> R.string.savings_toast_udhaar_settled
                                    SavingsEvent.APPROVAL_REQUESTED -> R.string.savings_toast_approval_requested
                                    SavingsEvent.GIFT_RECORDED -> R.string.savings_toast_gift_recorded
                                    SavingsEvent.POLICY_UPDATED -> R.string.savings_toast_policy_updated
                                    SavingsEvent.SPECIAL_PRICE_UPDATED -> R.string.savings_toast_special_price_updated
                                }
                                snackbarHostState.showSnackbar(latestContext.getString(msgRes))
                            }
                        }
                        SavingsScreen(
                            state = savingsState,
                            onSelectTab = vm::selectTab,
                            onRefreshAll = vm::refreshAll,
                            onSyncCustomers = vm::syncCustomers,
                            onStatusFilterChanged = vm::setStatusFilter,
                            onSearchQueryChanged = vm::setSearchQuery,
                            onApplySearch = vm::applySearch,
                            onOpenCustomerDetail = vm::openCustomerById,
                            onCloseCustomerDetail = vm::closeCustomerDetail,
                            onUpdateLedgerDateFilter = vm::updateLedgerDateFilter,
                            onApplyLedgerDateFilter = vm::applyLedgerDateFilter,
                            onOpenEnrollDialog = vm::openEnrollDialog,
                            onUpdateEnrollCustomer = vm::updateEnrollCustomer,
                            onDismissEnrollDialog = vm::dismissEnrollDialog,
                            onDiscardEnrollRetry = vm::discardEnrollRetry,
                            onSubmitEnroll = vm::submitEnroll,
                            onOpenCloseDialog = vm::openCloseDialog,
                            onUpdateCloseReason = vm::updateCloseReason,
                            onDismissCloseDialog = vm::dismissCloseDialog,
                            onDiscardCloseRetry = vm::discardCloseRetry,
                            onSubmitCloseAccount = vm::submitCloseAccount,
                            onOpenDepositDialog = vm::openDepositDialog,
                            onUpdateDepositDraft = vm::updateDepositDraft,
                            onDismissDepositDialog = vm::dismissDepositDialog,
                            onDiscardDepositRetry = vm::discardDepositRetry,
                            onSubmitDeposit = vm::submitDeposit,
                            onOpenBonusDialog = vm::openBonusDialog,
                            onUpdateBonusDraft = vm::updateBonusDraft,
                            onDismissBonusDialog = vm::dismissBonusDialog,
                            onDiscardBonusRetry = vm::discardBonusRetry,
                            onSubmitBonus = vm::submitBonus,
                            onOpenWithdrawalDialog = vm::openWithdrawalDialog,
                            onUpdateWithdrawalDraft = vm::updateWithdrawalDraft,
                            onDismissWithdrawalDialog = vm::dismissWithdrawalDialog,
                            onDiscardWithdrawalRetry = vm::discardWithdrawalRetry,
                            onSubmitWithdrawal = vm::submitWithdrawal,
                            onOpenTransferDialog = vm::openTransferDialog,
                            onUpdateTransferDraft = vm::updateTransferDraft,
                            onDismissTransferDialog = vm::dismissTransferDialog,
                            onDiscardTransferRetry = vm::discardTransferRetry,
                            onSubmitTransfer = vm::submitTransfer,
                            onOpenUdhaarSettlementDialog = vm::openUdhaarSettlementDialog,
                            onUpdateUdhaarSettlementDraft = vm::updateUdhaarSettlementDraft,
                            onDismissUdhaarSettlementDialog = vm::dismissUdhaarSettlementDialog,
                            onDiscardUdhaarSettlementRetry = vm::discardUdhaarSettlementRetry,
                            onSubmitUdhaarSettlement = vm::submitUdhaarSettlement,
                            onOpenGiftDialog = vm::openGiftDialog,
                            onUpdateGiftDraft = vm::updateGiftDraft,
                            onDismissGiftDialog = vm::dismissGiftDialog,
                            onDiscardGiftRetry = vm::discardGiftRetry,
                            onSubmitGift = vm::submitGift,
                            onSetGiftsCustomerFilter = vm::setGiftsCustomerFilter,
                            onSetApprovalDecisionFilter = vm::setApprovalDecisionFilter,
                            onSetApprovalOperationFilter = vm::setApprovalOperationFilter,
                            onLoadMoreApprovals = vm::loadMoreApprovals,
                            onExecuteApprovedRequest = vm::openExecuteApprovedRequest,
                            onOpenPolicyDialog = vm::openPolicyDialog,
                            onUpdatePolicyDraft = vm::updatePolicyDraft,
                            onDismissPolicyDialog = vm::dismissPolicyDialog,
                            onDiscardPolicyRetry = vm::discardPolicyRetry,
                            onSubmitPolicy = vm::submitPolicy,
                            onLoadProducts = { search -> vm.loadProducts(search = search, page = 1, append = false) },
                            onLoadMoreProducts = vm::loadMoreProducts,
                            onLoadVariantsForProduct = vm::loadVariantsForProduct,
                            onOpenSpecialPriceDialog = vm::openSpecialPriceDialog,
                            onUpdateSpecialPriceText = vm::updateSpecialPriceText,
                            onDismissSpecialPriceDialog = vm::dismissSpecialPriceDialog,
                            onDiscardSpecialPriceRetry = vm::discardSpecialPriceRetry,
                            onSubmitSpecialPrice = vm::submitSpecialPrice,
                            onDismissAccountsError = vm::dismissAccountsError,
                            onDismissDetailError = vm::dismissDetailError,
                            onDismissGiftsError = vm::dismissGiftsError,
                            onDismissApprovalsError = vm::dismissApprovalsError,
                            onDismissPolicyError = vm::dismissPolicyError,
                            onDismissProductsError = vm::dismissProductsError,
                            onDismissActionError = vm::dismissActionError,
                        )
                    }
                }
                composable(AppRoutes.EMPLOYEE_ADVANCES) {
                    val vm = if (session.isOwner) bindings.employeeAdvancesViewModel?.invoke(sessionStoreOwner) else null
                    val latestContext by rememberUpdatedState(LocalContext.current)
                    if (vm != null) {
                        val advancesState by vm.uiState.collectAsStateWithLifecycle()
                        // Refresh on route entry (without clearing locked retry drafts) in case SSE signals were missed while away.
                        LaunchedEffect(vm) {
                            vm.refreshAll()
                        }
                        LaunchedEffect(vm, realtimeRefreshSignals) {
                            if (realtimeRefreshSignals != null) {
                                realtimeRefreshSignals.collect { scopes ->
                                    if ("all" in scopes || "advances" in scopes) {
                                        vm.refreshAll()
                                    }
                                }
                            }
                        }
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                val msgRes = when (event) {
                                    EmployeeAdvancesEvent.ADVANCE_CREATED -> R.string.advances_toast_created
                                    EmployeeAdvancesEvent.ADVANCE_DISBURSED -> R.string.advances_toast_disbursed
                                    EmployeeAdvancesEvent.REPAYMENT_RECORDED -> R.string.advances_toast_repayment_recorded
                                    EmployeeAdvancesEvent.SALARY_DEDUCTION_RECORDED -> R.string.advances_toast_salary_deduction_recorded
                                    EmployeeAdvancesEvent.ENTRY_REVERSED -> R.string.advances_toast_entry_reversed
                                    EmployeeAdvancesEvent.ADVANCE_CANCELLED -> R.string.advances_toast_cancelled
                                }
                                snackbarHostState.showSnackbar(latestContext.getString(msgRes))
                            }
                        }
                        EmployeeAdvancesScreen(
                            state = advancesState,
                            onSelectTab = vm::selectTab,
                            onRefreshAll = vm::refreshAll,
                            onSetBranchScoped = vm::setBranchScoped,
                            onSetEmployeeFilter = vm::setEmployeeFilter,
                            onFilterByEmployeeAndShowAdvances = vm::filterByEmployeeAndShowAdvances,
                            onSetTypeFilter = vm::setTypeFilter,
                            onSetStatusFilter = vm::setStatusFilter,
                            onClearFilters = vm::clearFilters,
                            onLoadMore = vm::loadMore,
                            onRetryWorkers = vm::loadWorkers,
                            onRetryAccounts = vm::loadPaymentAccounts,
                            onRetryExpenses = { vm.loadRecentExpensesForSalaryLink(branchId = null) },
                            onOpenAdvanceDetail = vm::openAdvanceDetail,
                            onCloseAdvanceDetail = vm::closeAdvanceDetail,
                            onReloadDetail = vm::loadAdvanceDetail,
                            onOpenCreateDialog = vm::openCreateDialog,
                            onUpdateCreateDraft = vm::updateCreateDraft,
                            onDismissCreateDialog = vm::dismissCreateDialog,
                            onDiscardCreateRetry = vm::discardCreateRetry,
                            onSubmitCreateAdvance = vm::submitCreateAdvance,
                            onOpenDisburseDialog = vm::openDisburseDialog,
                            onUpdateDisburseDraft = vm::updateDisburseDraft,
                            onDismissDisburseDialog = vm::dismissDisburseDialog,
                            onDiscardDisburseRetry = vm::discardDisburseRetry,
                            onSubmitDisburseAdvance = vm::submitDisburseAdvance,
                            onOpenRepaymentDialog = vm::openRepaymentDialog,
                            onUpdateRepaymentDraft = vm::updateRepaymentDraft,
                            onDismissRepaymentDialog = vm::dismissRepaymentDialog,
                            onDiscardRepaymentRetry = vm::discardRepaymentRetry,
                            onSubmitRepayment = vm::submitRepayment,
                            onOpenReverseEntryDialog = vm::openReverseEntryDialog,
                            onUpdateReverseDraft = vm::updateReverseDraft,
                            onDismissReverseDialog = vm::dismissReverseDialog,
                            onDiscardReverseRetry = vm::discardReverseRetry,
                            onSubmitReverseEntry = vm::submitReverseEntry,
                            onOpenCancelDialog = vm::openCancelDialog,
                            onUpdateCancelDraft = vm::updateCancelDraft,
                            onDismissCancelDialog = vm::dismissCancelDialog,
                            onDiscardCancelRetry = vm::discardCancelRetry,
                            onSubmitCancelAdvance = vm::submitCancelAdvance,
                            onDismissListError = vm::dismissListError,
                            onDismissWorkersError = vm::dismissWorkersError,
                            onDismissAccountsError = vm::dismissAccountsError,
                            onDismissExpensesError = vm::dismissExpensesError,
                            onDismissDetailError = vm::dismissDetailError,
                            onDismissActionError = vm::dismissActionError,
                        )
                    } else {
                        EmployeeAdvancesScreen(
                            state = EmployeeAdvancesUiState(isOwner = false),
                            onSelectTab = {},
                            onRefreshAll = {},
                            onSetBranchScoped = {},
                            onSetEmployeeFilter = {},
                            onFilterByEmployeeAndShowAdvances = {},
                            onSetTypeFilter = {},
                            onSetStatusFilter = {},
                            onClearFilters = {},
                            onLoadMore = {},
                            onRetryWorkers = {},
                            onRetryAccounts = {},
                            onRetryExpenses = {},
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
                            onDismissAccountsError = {},
                            onDismissExpensesError = {},
                            onDismissDetailError = {},
                            onDismissActionError = {},
                        )
                    }
                }
                composable(AppRoutes.REPORTS) {
                    val canViewReports = session.isOwner || BackendPermissions.REPORTS_PROFIT_VIEW in session.permissions
                    val vm = if (canViewReports) bindings.reportsViewModel?.invoke(sessionStoreOwner) else null
                    val latestContext by rememberUpdatedState(LocalContext.current)
                    if (vm != null) {
                        val reportsState by vm.uiState.collectAsStateWithLifecycle()
                        LaunchedEffect(vm) {
                            vm.refreshActiveSection()
                        }
                        LaunchedEffect(vm, realtimeRefreshSignals) {
                            if (realtimeRefreshSignals != null) {
                                realtimeRefreshSignals.collect { scopes ->
                                    if (
                                        "all" in scopes ||
                                        "reports" in scopes ||
                                        "sales" in scopes ||
                                        "cash" in scopes ||
                                        "expenses" in scopes ||
                                        "inventory" in scopes ||
                                        "savings" in scopes ||
                                        "advances" in scopes ||
                                        "approvals" in scopes
                                    ) {
                                        vm.refreshActiveSection()
                                    }
                                }
                            }
                        }
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                when (event) {
                                    is ReportsEvent.ShareExport -> {
                                        val shareRes = ExportShareHelper.shareExport(latestContext, event.payload)
                                        if (shareRes is com.muhaasib.app.core.network.AppResult.Failure) {
                                            vm.reportExportError(shareRes.error)
                                        }
                                    }
                                    is ReportsEvent.PrintPdf -> {
                                        val started = com.muhaasib.app.ui.components.PdfPrintHelper.printPdfBytes(
                                            latestContext,
                                            event.jobName,
                                            event.bytes,
                                        )
                                        if (!started) {
                                            vm.reportExportError(
                                                ApiError(
                                                    code = "print_unavailable",
                                                    message = latestContext.getString(R.string.reports_export_no_app),
                                                ),
                                            )
                                        }
                                    }
                                }
                            }
                        }
                        ReportsScreen(
                            state = reportsState,
                            onSelectTab = vm::selectTab,
                            onSelectPrioritySection = vm::selectPrioritySection,
                            onSelectOperationalSection = vm::selectOperationalSection,
                            onSetBranchScoped = vm::setBranchScoped,
                            onSetSelectedDate = vm::setSelectedDate,
                            onStepSelectedDate = vm::stepSelectedDate,
                            onStepMonth = vm::stepMonth,
                            onSetDateRange = vm::setDateRange,
                            onApplyPresetDays = vm::applyQuickPresetDays,
                            onApplyCurrentMonthPreset = vm::applyCurrentMonthPreset,
                            onSetDayEndBranch = vm::setDayEndBranch,
                            onSetCustomerSearch = vm::setCustomerSearch,
                            onSetCustomerIncludeZero = vm::setCustomerIncludeZero,
                            onSetSupplierSearch = vm::setSupplierSearch,
                            onSetSupplierIncludeZero = vm::setSupplierIncludeZero,
                            onToggleLedgerClassification = vm::toggleLedgerClassification,
                            onClearLedgerClassifications = vm::clearLedgerClassifications,
                            onSetDateRangeCategoryFilter = vm::setDateRangeCategoryFilter,
                            onSetInventoryCategoryFilter = vm::setInventoryCategoryFilter,
                            onToggleMovementType = vm::toggleMovementType,
                            onSetAdvancesIncludeSettled = vm::setAdvancesIncludeSettled,
                            onRefresh = vm::refreshActiveSection,
                            onExport = vm::downloadAndShareExport,
                            onDismissOverviewError = vm::dismissOverviewError,
                            onDismissDailySalesError = vm::dismissDailySalesError,
                            onDismissMonthlySalesError = vm::dismissMonthlySalesError,
                            onDismissBusinessLedgerError = vm::dismissBusinessLedgerError,
                            onDismissDayEndError = vm::dismissDayEndError,
                            onDismissCustomerOutstandingError = vm::dismissCustomerOutstandingError,
                            onDismissDateRangeSalesError = vm::dismissDateRangeSalesError,
                            onDismissDiscountsReturnsError = vm::dismissDiscountsReturnsError,
                            onDismissSupplierOutstandingError = vm::dismissSupplierOutstandingError,
                            onDismissStockAdjustmentsError = vm::dismissStockAdjustmentsError,
                            onDismissProfitAndLossError = vm::dismissProfitAndLossError,
                            onDismissSavingsError = vm::dismissSavingsError,
                            onDismissEmployeeAdvancesError = vm::dismissEmployeeAdvancesError,
                            onDismissExportError = vm::dismissExportError,
                            onDismissFilterError = vm::dismissFilterError,
                        )
                    } else {
                        ReportsScreen(
                            state = ReportsUiState(isOwner = false, permissions = emptySet()),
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
                composable(AppRoutes.OPENING_BALANCES) {
                    val vm = if (session.isOwner) bindings.openingBalancesViewModel?.invoke(sessionStoreOwner) else null
                    val latestContext by rememberUpdatedState(LocalContext.current)
                    if (vm != null) {
                        val obState by vm.uiState.collectAsStateWithLifecycle()
                        LaunchedEffect(vm) {
                            vm.refreshActiveSection()
                        }
                        LaunchedEffect(vm, realtimeRefreshSignals) {
                            if (realtimeRefreshSignals != null) {
                                realtimeRefreshSignals.collect { scopes ->
                                    if ("all" in scopes || "opening_balances" in scopes || "suppliers" in scopes || "inventory" in scopes) {
                                        vm.refreshActiveSection()
                                    }
                                }
                            }
                        }
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                when (event) {
                                    is OpeningBalancesEvent.ShareTemplate -> {
                                        val shareRes = OpeningBalanceFileHelper.shareTemplate(latestContext, event.payload)
                                        if (shareRes is com.muhaasib.app.core.network.AppResult.Failure) {
                                            vm.reportFileError(shareRes.error)
                                        }
                                    }
                                    is OpeningBalancesEvent.SessionSaved ->
                                        snackbarHostState.showSnackbar(latestContext.getString(R.string.ob_session_saved))
                                    is OpeningBalancesEvent.BatchStaged ->
                                        snackbarHostState.showSnackbar(
                                            latestContext.getString(R.string.ob_batch_staged_message, event.batchNumber),
                                        )
                                    is OpeningBalancesEvent.BatchCommitted ->
                                        snackbarHostState.showSnackbar(
                                            latestContext.getString(R.string.ob_batch_committed_message, event.batchNumber),
                                        )
                                    is OpeningBalancesEvent.BatchDiscarded ->
                                        snackbarHostState.showSnackbar(
                                            latestContext.getString(R.string.ob_batch_discarded_message, event.batchNumber),
                                        )
                                    is OpeningBalancesEvent.SignedOff ->
                                        snackbarHostState.showSnackbar(latestContext.getString(R.string.ob_sign_off_success))
                                    is OpeningBalancesEvent.SupplierInvoiceCsvLoaded ->
                                        snackbarHostState.showSnackbar(
                                            latestContext.getString(R.string.ob_si_csv_loaded_format, event.count, event.fileName),
                                        )
                                    is OpeningBalancesEvent.SupplierInvoiceImported ->
                                        snackbarHostState.showSnackbar(
                                            latestContext.getString(R.string.ob_si_result_purchases_format, event.purchasesCreated),
                                        )
                                }
                            }
                        }
                        OpeningBalancesScreen(
                            state = obState,
                            onSelectTab = vm::selectTab,
                            onSelectWizardStep = vm::selectWizardStep,
                            onRefresh = vm::refreshActiveSection,
                            onSetAsOfDate = vm::setAsOfDateInput,
                            onSetControlTotal = vm::setControlTotalInput,
                            onSaveSession = vm::saveSession,
                            onDownloadCombinedTemplate = vm::downloadCombinedWorkbookTemplate,
                            onDownloadCategoryTemplate = vm::downloadCategoryTemplate,
                            onSelectCategory = vm::selectCategory,
                            onSetEntryMode = vm::setEntryMode,
                            onSetSelectedFile = vm::setSelectedImportFile,
                            onReportFileError = vm::reportFileError,
                            onStageSelectedFile = vm::stageSelectedFile,
                            onAddManualRow = vm::addManualRow,
                            onRemoveManualRow = vm::removeManualRow,
                            onUpdateManualRowField = vm::updateManualRowField,
                            onStageManualRows = vm::stageManualRows,
                            onSetBatchCategoryFilter = vm::setBatchCategoryFilter,
                            onSetBatchStatusFilter = vm::setBatchStatusFilter,
                            onOpenBatchDetail = vm::openBatchDetail,
                            onCloseBatchDetail = vm::closeBatchDetail,
                            onRequestCommitBatch = vm::requestCommitConfirmation,
                            onRequestDiscardBatch = vm::requestDiscardConfirmation,
                            onSetSignOffNotes = vm::setSignOffNotes,
                            onRequestSignOff = vm::requestSignOffConfirmation,
                            onSetJournalCategoryFilter = vm::setJournalCategoryFilter,
                            onOpenJournalForBatch = vm::openJournalForBatch,
                            onClearJournalBatchFilter = vm::clearJournalBatchFilter,
                            onSelectSupplier = vm::selectSupplier,
                            onSetSupplierInvoiceNo = vm::setSupplierInvoiceNo,
                            onSetSupplierInvoiceDate = vm::setSupplierInvoiceDate,
                            onSetSupplierSourceRef = vm::setSupplierSourceRef,
                            onAddSupplierInvoiceLine = vm::addSupplierInvoiceLine,
                            onRemoveSupplierInvoiceLine = vm::removeSupplierInvoiceLine,
                            onUpdateSupplierInvoiceLine = vm::updateSupplierInvoiceLine,
                            onLoadSupplierInvoiceCsv = vm::loadSupplierInvoiceLinesFromCsv,
                            onRequestSupplierImport = vm::requestSupplierImportConfirmation,
                            onRecheckPendingSupplierImport = vm::recheckPendingSupplierInvoice,
                            onConfirmPending = vm::confirmPendingAction,
                            onDismissConfirmation = vm::dismissConfirmation,
                            onOpenEmployeeAdvances = {
                                navController.navigate(AppRoutes.EMPLOYEE_ADVANCES) {
                                    launchSingleTop = true
                                }
                            },
                            onDismissStatusError = vm::dismissStatusError,
                            onDismissBatchesError = vm::dismissBatchesError,
                            onDismissBatchDetailError = vm::dismissBatchDetailError,
                            onDismissReconciliationError = vm::dismissReconciliationError,
                            onDismissJournalError = vm::dismissJournalError,
                            onDismissSuppliersError = vm::dismissSuppliersError,
                            onDismissSupplierImportError = vm::dismissSupplierImportError,
                            onDismissActionError = vm::dismissActionError,
                        )
                    } else {
                        OpeningBalancesScreen(
                            state = OpeningBalancesUiState(isOwner = false),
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
                composable(AppRoutes.ADMIN_ACCESS) {
                    val vm = if (session.isOwner) bindings.adminAccessViewModel?.invoke(sessionStoreOwner) else null
                    val latestContext by rememberUpdatedState(LocalContext.current)
                    if (vm != null) {
                        val adminState by vm.uiState.collectAsStateWithLifecycle()
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                val msgRes = when (event) {
                                    AdminAccessEvent.UserCreated -> R.string.admin_toast_user_created
                                    AdminAccessEvent.RoleAssigned -> R.string.admin_toast_role_assigned
                                    AdminAccessEvent.BranchAssigned -> R.string.admin_toast_branch_assigned
                                    AdminAccessEvent.UserDeactivated -> R.string.admin_toast_user_deactivated
                                    AdminAccessEvent.PasswordReset -> R.string.admin_toast_password_reset
                                    AdminAccessEvent.DiscountLimitUpdated -> R.string.admin_toast_discount_updated
                                    AdminAccessEvent.RoleCreated -> R.string.admin_toast_role_created
                                    AdminAccessEvent.RoleUpdated -> R.string.admin_toast_role_updated
                                    AdminAccessEvent.LocationTypeCreated -> R.string.admin_toast_lt_created
                                    AdminAccessEvent.LocationTypeUpdated -> R.string.admin_toast_lt_updated
                                }
                                snackbarHostState.showSnackbar(latestContext.getString(msgRes))
                            }
                        }
                        LaunchedEffect(vm, realtimeRefreshSignals) {
                            realtimeRefreshSignals?.collect { scopes ->
                                if ("all" in scopes || "branches" in scopes) {
                                    vm.refreshAll()
                                }
                            }
                        }
                        AdminAccessScreen(
                            state = adminState,
                            onSelectTab = vm::selectTab,
                            onRefresh = vm::refreshActiveTab,
                            onIncludeInactiveChange = vm::setIncludeInactiveLocationTypes,
                            onCreateUser = vm::createUser,
                            onAssignRole = vm::assignRole,
                            onAssignBranch = vm::assignBranch,
                            onDeactivateUser = vm::deactivateUser,
                            onResetPassword = vm::resetUserPassword,
                            onSetDiscountLimit = vm::setDiscountLimit,
                            onCreateRole = vm::createRole,
                            onUpdateRole = vm::updateRole,
                            onCreateLocationType = vm::createLocationType,
                            onUpdateLocationType = vm::updateLocationType,
                            onDismissUsersError = vm::dismissUsersError,
                            onDismissRolesError = vm::dismissRolesError,
                            onDismissLocationTypesError = vm::dismissLocationTypesError,
                            onDismissActionError = vm::dismissActionError,
                        )
                    } else {
                        AdminAccessScreen(
                            state = AdminAccessUiState(isOwner = false),
                            onSelectTab = {},
                            onRefresh = {},
                            onIncludeInactiveChange = {},
                            onCreateUser = { _, _, _, _, _, _ -> },
                            onAssignRole = { _, _, _, _ -> },
                            onAssignBranch = { _, _, _, _ -> },
                            onDeactivateUser = { _, _ -> },
                            onResetPassword = { _, _, _ -> },
                            onSetDiscountLimit = { _, _, _, _ -> },
                            onCreateRole = { _, _, _ -> },
                            onUpdateRole = { _, _, _, _ -> },
                            onCreateLocationType = { _, _, _, _, _ -> },
                            onUpdateLocationType = { _, _, _, _, _, _ -> },
                            onDismissUsersError = {},
                            onDismissRolesError = {},
                            onDismissLocationTypesError = {},
                            onDismissActionError = {},
                        )
                    }
                }
                composable(AppRoutes.DIAGNOSTICS) {
                    val vm = if (session.isOwner) bindings.diagnosticsViewModel?.invoke(sessionStoreOwner) else null
                    val latestContext by rememberUpdatedState(LocalContext.current)
                    if (vm != null) {
                        val diagState by vm.uiState.collectAsStateWithLifecycle()
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                when (event) {
                                    is DiagnosticsEvent.ShareBundle -> {
                                        val shareRes = ExportShareHelper.shareExport(latestContext, event.payload)
                                        if (shareRes is com.muhaasib.app.core.network.AppResult.Failure) {
                                            vm.reportActionError(shareRes.error)
                                        }
                                    }
                                    is DiagnosticsEvent.ReportUploaded -> {
                                        snackbarHostState.showSnackbar(
                                            latestContext.getString(R.string.diag_toast_report_uploaded, event.correlationId),
                                        )
                                    }
                                }
                            }
                        }
                        DiagnosticsScreen(
                            state = diagState,
                            onSourceChange = vm::setSource,
                            onSeverityChange = vm::setSeverity,
                            onModuleChange = vm::setModuleFilter,
                            onCorrelationIdChange = vm::setCorrelationIdFilter,
                            onOperationIdChange = vm::setOperationIdFilter,
                            onDeviceIdChange = vm::setDeviceIdFilter,
                            onSearchQueryChange = vm::setSearchQuery,
                            onFromDateChange = vm::setFromDate,
                            onToDateChange = vm::setToDate,
                            onSearch = vm::searchLogs,
                            onClearFilters = vm::clearFilters,
                            onExportBundle = vm::exportBundle,
                            onSelectEntry = vm::selectEntry,
                            onUploadClientReport = vm::uploadClientErrorReport,
                            onDismissListError = vm::dismissListError,
                            onDismissActionError = vm::dismissActionError,
                        )
                    } else {
                        DiagnosticsScreen(
                            state = DiagnosticsUiState(isOwner = false),
                            onSourceChange = {},
                            onSeverityChange = {},
                            onModuleChange = {},
                            onCorrelationIdChange = {},
                            onOperationIdChange = {},
                            onDeviceIdChange = {},
                            onSearchQueryChange = {},
                            onFromDateChange = {},
                            onToDateChange = {},
                            onSearch = {},
                            onClearFilters = {},
                            onExportBundle = {},
                            onSelectEntry = {},
                            onUploadClientReport = { _, _, _, _, _, _, _, _, _ -> },
                            onDismissListError = {},
                            onDismissActionError = {},
                        )
                    }
                }
                composable(AppRoutes.DOCUMENTS) {
                    val vm = if (session.isOwner) bindings.documentsViewModel?.invoke(sessionStoreOwner) else null
                    val latestContext by rememberUpdatedState(LocalContext.current)
                    if (vm != null) {
                        val docsState by vm.uiState.collectAsStateWithLifecycle()
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                when (event) {
                                    is DocumentsEvent.ShareDocument -> {
                                        val shareRes = ExportShareHelper.shareExport(latestContext, event.payload)
                                        if (shareRes is com.muhaasib.app.core.network.AppResult.Failure) {
                                            vm.reportActionError(shareRes.error)
                                        }
                                    }
                                    DocumentsEvent.DocumentRemoved ->
                                        snackbarHostState.showSnackbar(latestContext.getString(R.string.docs_toast_removed))
                                    is DocumentsEvent.DocumentReplaced ->
                                        snackbarHostState.showSnackbar(latestContext.getString(R.string.docs_toast_replaced))
                                }
                            }
                        }
                        DocumentsScreen(
                            state = docsState,
                            onLookupIdChange = vm::setLookupIdInput,
                            onLookup = vm::lookupDocument,
                            onDownload = vm::downloadActiveDocument,
                            onRemove = vm::removeDocument,
                            onReplace = vm::replaceDocument,
                            onIncludeRemovedChange = vm::setIncludeRemovedInVerification,
                            onVerifyIntegrity = vm::verifyArchiveIntegrity,
                            onReportActionError = vm::reportActionError,
                            onDismissLookupError = vm::dismissLookupError,
                            onDismissVerificationError = vm::dismissVerificationError,
                            onDismissActionError = vm::dismissActionError,
                        )
                    } else {
                        DocumentsScreen(
                            state = DocumentsUiState(isOwner = false),
                            onLookupIdChange = {},
                            onLookup = {},
                            onDownload = {},
                            onRemove = { _, _, _ -> },
                            onReplace = { _, _, _, _ -> },
                            onIncludeRemovedChange = {},
                            onVerifyIntegrity = {},
                            onReportActionError = {},
                            onDismissLookupError = {},
                            onDismissVerificationError = {},
                            onDismissActionError = {},
                        )
                    }
                }
                composable(AppRoutes.LIABILITIES) {
                    val vm = if (session.isOwner) bindings.liabilitiesViewModel?.invoke(sessionStoreOwner) else null
                    val latestContext by rememberUpdatedState(LocalContext.current)
                    if (vm != null) {
                        val liabState by vm.uiState.collectAsStateWithLifecycle()
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                val msgRes = when (event) {
                                    LiabilitiesEvent.LiabilityCreated -> R.string.liab_toast_created
                                    LiabilitiesEvent.LiabilityUpdated -> R.string.liab_toast_updated
                                    LiabilitiesEvent.RepaymentRecorded -> R.string.liab_toast_repayment_recorded
                                }
                                snackbarHostState.showSnackbar(latestContext.getString(msgRes))
                            }
                        }
                        LaunchedEffect(vm) {
                            vm.refresh()
                        }
                        LaunchedEffect(vm, shellState.activeBranch?.id) {
                            vm.onActiveBranchChanged(shellState.activeBranch?.id)
                        }
                        LaunchedEffect(vm, realtimeRefreshSignals) {
                            realtimeRefreshSignals?.collect { scopes ->
                                if ("all" in scopes || "cash" in scopes) {
                                    vm.refresh()
                                }
                            }
                        }
                        LiabilitiesScreen(
                            state = liabState,
                            onRefresh = vm::refresh,
                            onLoadPage = vm::loadLiabilities,
                            onOpenDetail = vm::openDetail,
                            onCloseDetail = vm::closeDetail,
                            onCreateLiability = vm::createLiability,
                            onUpdateLiability = vm::updateLiability,
                            onRecordRepayment = { id, title, amt, mode, date, notes, acctId, branchId, onSuccess ->
                                vm.recordRepayment(
                                    liabilityId = id,
                                    liabilityTitle = title,
                                    amount = amt,
                                    paymentMode = mode,
                                    paymentDate = date,
                                    notes = notes,
                                    paymentAccountId = acctId,
                                    expectedBranchId = branchId,
                                    onSuccess = onSuccess,
                                )
                            },
                            onRetryPendingRepayment = vm::retryPendingRepayment,
                            onDismissPendingRepayment = vm::dismissPendingRepayment,
                            onDismissListError = vm::dismissListError,
                            onDismissActionError = vm::dismissActionError,
                        )
                    } else {
                        LiabilitiesScreen(
                            state = LiabilitiesUiState(isOwner = false),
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
                composable(AppRoutes.KEY_MANAGEMENT) {
                    val vm = if (session.isOwner) bindings.keyManagementViewModel?.invoke(sessionStoreOwner) else null
                    val latestContext by rememberUpdatedState(LocalContext.current)
                    if (vm != null) {
                        val keyState by vm.uiState.collectAsStateWithLifecycle()
                        LaunchedEffect(vm) {
                            vm.events.collect { event ->
                                val message = when (event) {
                                    is KeyManagementEvent.KeyRotated ->
                                        latestContext.getString(R.string.keys_toast_rotated, event.newVersion)
                                    is KeyManagementEvent.RecoveryConfigured ->
                                        latestContext.getString(R.string.keys_toast_recovery_configured, event.keyVersion)
                                    is KeyManagementEvent.KeyRevoked ->
                                        latestContext.getString(R.string.keys_toast_revoked, event.revokedVersion)
                                }
                                snackbarHostState.showSnackbar(message)
                            }
                        }
                        KeyManagementScreen(
                            state = keyState,
                            onRefresh = vm::refreshKeys,
                            onRotateKey = vm::rotateKey,
                            onConfigureRecovery = vm::configureRecovery,
                            onVerifyRecovery = vm::verifyRecovery,
                            onRevokeKey = vm::revokeKey,
                            onDismissVerification = vm::dismissVerification,
                            onDismissListError = vm::dismissListError,
                            onDismissActionError = vm::dismissActionError,
                        )
                    } else {
                        KeyManagementScreen(
                            state = KeyManagementUiState(isOwner = false),
                            onRefresh = {},
                            onRotateKey = { _, _, _ -> },
                            onConfigureRecovery = { _, _ -> },
                            onVerifyRecovery = { _, _, _ -> },
                            onRevokeKey = { _, _, _, _ -> },
                            onDismissVerification = {},
                            onDismissListError = {},
                            onDismissActionError = {},
                        )
                    }
                }
                composable(AppRoutes.SETTINGS) {
                    val vm = bindings.settingsViewModel(sessionStoreOwner)
                    val settingsState by vm.uiState.collectAsStateWithLifecycle()
                    LaunchedEffect(vm) {
                        vm.messages.collect { snackbarHostState.showSnackbar(it) }
                    }
                    LaunchedEffect(vm, realtimeRefreshSignals, session.isOwner) {
                        if (session.isOwner && realtimeRefreshSignals != null) {
                            realtimeRefreshSignals.collect { scopes ->
                                if ("all" in scopes || "settings" in scopes || "branches" in scopes) {
                                    vm.loadOwnerSettingsIfOwner()
                                }
                                if ("all" in scopes || "devices" in scopes) {
                                    vm.loadDevicesIfOwner()
                                }
                            }
                        }
                    }
                    val appearanceSaveFailedMsg by rememberUpdatedState(stringResource(R.string.settings_appearance_save_failed))
                    val retryLabel by rememberUpdatedState(stringResource(R.string.action_retry))
                    val persistAppearanceChange: (() -> Boolean) -> Unit = { saveAction ->
                        if (!saveAction()) {
                            coroutineScope.launch {
                                val result = snackbarHostState.showSnackbar(
                                    message = appearanceSaveFailedMsg,
                                    actionLabel = retryLabel,
                                )
                                if (result == SnackbarResult.ActionPerformed && !saveAction()) {
                                    snackbarHostState.showSnackbar(appearanceSaveFailedMsg)
                                }
                            }
                        }
                    }
                    SettingsAndDevicesScreen(
                        state = settingsState,
                        onSwitchBranch = vm::switchBranch,
                        onSaveShopProfile = vm::saveShopProfile,
                        onCreateBranch = vm::createBranch,
                        onUpdateBranch = vm::updateBranch,
                        onDismissSettingsActionError = vm::dismissSettingsActionError,
                        onLoadDevices = vm::loadDevices,
                        onApproveDevice = vm::approveDevice,
                        onRejectDevice = vm::rejectDevice,
                        onRevokeDevice = vm::revokeDevice,
                        onDeleteDevice = vm::deleteDevice,
                        onSignOut = sessionViewModel::signOut,
                        onDismissError = vm::dismissError,
                        onSavePrinterConfig = vm::savePrinterConfig,
                        activeLocale = activeLocale,
                        localeSaveError = shellState.localeSaveError,
                        onSelectLocale = { locale -> onSelectLocaleForOwner(locale, session.userId) },
                        onRetrySaveLocale = {
                            val pending = shellState.localeSaveError
                            if (pending != null) {
                                showLocaleOutcomeFeedback(pending, sessionViewModel.retrySaveLocale())
                            }
                        },
                        themeMode = themeMode,
                        dynamicColor = dynamicColor,
                        onSelectThemeMode = { mode -> persistAppearanceChange { onSelectThemeMode(mode) } },
                        onToggleDynamicColor = { enabled -> persistAppearanceChange { onToggleDynamicColor(enabled) } },
                        onToggleSmartConsumerLookup = vm::setSmartConsumerLookupEnabled,
                        onToggleInvoiceOcr = vm::setInvoiceOcrEnabled,
                        onToggleOnDeviceAiFallback = vm::setOnDeviceAiFallbackEnabled,
                        appVersionLabel = appVersionLabel,
                        updateUiState = updateUiState,
                        onCheckForUpdates = onCheckForUpdates,
                        onOpenUpdateSheet = { showUpdateSheet = true },
                    )
                }
                composable(AppRoutes.SYNC_QUEUE) {
                    if (syncQueueVm != null && syncQueueState != null) {
                        val syncContext = LocalContext.current
                        val syncScope = rememberCoroutineScope()
                        SyncQueueScreen(
                            state = syncQueueState,
                            onSyncNow = syncQueueVm::syncNow,
                            onRetryOperation = syncQueueVm::retryOperation,
                            onRequestOwnerReview = syncQueueVm::requestOwnerReview,
                            onReserveInvoiceRange = syncQueueVm::reserveInvoiceRange,
                            onRefreshVerifications = syncQueueVm::refreshPaymentVerifications,
                            onVerifyPayment = syncQueueVm::verifyPayment,
                            onFlagMismatch = syncQueueVm::flagPaymentMismatch,
                            onPrintOperationCopy = { op ->
                                syncScope.launch {
                                    syncQueueVm.buildReceiptCopy(op)
                                        .onSuccess { receipt ->
                                            val cfg = kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) {
                                                com.muhaasib.app.core.printing.PrinterPreferences(syncContext).load()
                                            }
                                            com.muhaasib.app.core.printing.OfflineReceiptPdfGenerator.printReceipt(syncContext, cfg, receipt)
                                                .onSuccess { msg -> snackbarHostState.showSnackbar(msg) }
                                                .onFailure { err -> snackbarHostState.showSnackbar(err.message ?: "Print failed.") }
                                        }
                                        .onFailure { err ->
                                            snackbarHostState.showSnackbar(err.message ?: "Unable to format receipt.")
                                        }
                                }
                            },
                            onDismissError = syncQueueVm::dismissError,
                            onDismissStatusMessage = syncQueueVm::dismissStatusMessage,
                        )
                    }
                }
            }
        }
        if (showUpdateSheet && updateUiState.availableManifest != null) {
            AppUpdateBottomSheet(
                state = updateUiState,
                onStartDownload = onStartUpdateDownload,
                onCancelDownload = onCancelUpdateDownload,
                onInstallNow = onInstallUpdate,
                onLater = {
                    showUpdateSheet = false
                    onDismissUpdateBanner()
                },
                onDismiss = { showUpdateSheet = false },
            )
        }
    }
    }
    }
    }
}
