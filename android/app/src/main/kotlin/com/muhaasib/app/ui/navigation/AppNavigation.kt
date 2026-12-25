package com.muhaasib.app.ui.navigation

import androidx.annotation.StringRes
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.Assignment
import androidx.compose.material.icons.automirrored.filled.FactCheck
import androidx.compose.material.icons.automirrored.filled.MenuBook
import androidx.compose.material.icons.filled.AccountBalanceWallet
import androidx.compose.material.icons.filled.AdminPanelSettings
import androidx.compose.material.icons.filled.Apps
import androidx.compose.material.icons.filled.BarChart
import androidx.compose.material.icons.filled.BugReport
import androidx.compose.material.icons.filled.Description
import androidx.compose.material.icons.filled.Inventory2
import androidx.compose.material.icons.filled.LocalShipping
import androidx.compose.material.icons.filled.ManageAccounts
import androidx.compose.material.icons.filled.Payments
import androidx.compose.material.icons.filled.PointOfSale
import androidx.compose.material.icons.filled.Receipt
import androidx.compose.material.icons.filled.RequestQuote
import androidx.compose.material.icons.filled.Savings
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.SwapHoriz
import androidx.compose.material.icons.filled.Sync
import androidx.compose.material.icons.filled.UploadFile
import androidx.compose.material.icons.filled.VerifiedUser
import androidx.compose.material.icons.filled.VpnKey
import androidx.compose.ui.graphics.vector.ImageVector
import com.muhaasib.app.R
import com.muhaasib.app.core.security.StoredSession

object AppRoutes {
    const val POS = "pos"
    const val INVENTORY = "inventory"
    const val LEDGER = "ledger"
    const val MORE = "more"
    const val APPROVALS = "approvals"
    const val CASH = "cash"
    const val EXPENSES = "expenses"
    const val SUPPLIERS_PURCHASES = "suppliers_purchases"
    const val TRANSFERS = "transfers"
    const val WARRANTIES = "warranties"
    const val WASOOLI = "wasooli"
    const val SAVINGS = "savings"
    const val EMPLOYEE_ADVANCES = "employee_advances"
    const val REPORTS = "reports"
    const val OPENING_BALANCES = "opening_balances"
    const val ADMIN_ACCESS = "admin_access"
    const val DIAGNOSTICS = "diagnostics"
    const val DOCUMENTS = "documents"
    const val LIABILITIES = "liabilities"
    const val KEY_MANAGEMENT = "key_management"
    const val SETTINGS = "settings"
    const val SYNC_QUEUE = "sync_queue"
}

enum class BottomNavDestination(
    val route: String,
    @StringRes val labelRes: Int,
    val icon: ImageVector,
) {
    POS(AppRoutes.POS, R.string.nav_pos, Icons.Default.PointOfSale),
    INVENTORY(AppRoutes.INVENTORY, R.string.nav_inventory, Icons.Default.Inventory2),
    LEDGER(AppRoutes.LEDGER, R.string.nav_ledger, Icons.AutoMirrored.Filled.MenuBook),
    MORE(AppRoutes.MORE, R.string.nav_more, Icons.Default.Apps),
}

enum class LedgerSubTab(@StringRes val labelRes: Int) {
    CUSTOMERS(R.string.nav_customers),
    SALES(R.string.nav_sales),
}

enum class ModuleGroup(@StringRes val titleRes: Int) {
    DAILY_OPERATIONS(R.string.module_group_daily_ops),
    STOCK_AND_SUPPLIERS(R.string.module_group_stock_suppliers),
    FIELD_OPS(R.string.module_group_field_ops),
    REPORTS_AND_ADMIN(R.string.module_group_reports_admin),
    ACCOUNT(R.string.module_group_account),
}

enum class ModuleId {
    CASH,
    EXPENSES,
    APPROVALS,
    SYNC_QUEUE,
    SUPPLIERS_PURCHASES,
    TRANSFERS,
    WARRANTIES,
    WASOOLI,
    SAVINGS,
    EMPLOYEE_ADVANCES,
    REPORTS,
    OPENING_BALANCES,
    ADMIN_ACCESS,
    LIABILITIES,
    DOCUMENTS,
    KEY_MANAGEMENT,
    SETUP_ADMIN,
    DIAGNOSTICS,
    ACCOUNT_SETTINGS,
}

data class ModuleItem(
    val id: ModuleId,
    val group: ModuleGroup,
    @StringRes val titleRes: Int,
    @StringRes val subtitleRes: Int,
    val icon: ImageVector,
    val route: String? = null,
    @StringRes val waveBadgeRes: Int? = null,
    val ownerOnly: Boolean = false,
    val requiredAnyPermissions: Set<String> = emptySet(),
) {
    val isAvailable: Boolean get() = route != null
}

/**
 * Backend permission constants aligned with `Muhaasib.Domain.Identity.PermissionCatalog`.
 */
object BackendPermissions {
    const val POS_CHECKOUT = "pos:checkout"
    const val SALES_REFUND = "sales:refund"
    const val REPORTS_PROFIT_VIEW = "reports:profit:view"
    const val INVENTORY_MANAGE = "inventory:manage"
    const val PURCHASES_MANAGE = "purchases:manage"
    const val EXPENSES_MANAGE = "expenses:manage"
    const val WASOOLI_MANAGE = "wasooli:manage"
    const val WASOOLI_COLLECT = "wasooli:collect"
    const val SETTINGS_MANAGE = "settings:manage"
    const val USERS_MANAGE = "users:manage"
    const val BRANCHES_MANAGE = "branches:manage"
}

object ModuleCatalog {
    val all: List<ModuleItem> = listOf(
        // Daily Operations
        ModuleItem(
            id = ModuleId.CASH,
            group = ModuleGroup.DAILY_OPERATIONS,
            titleRes = R.string.module_cash_title,
            subtitleRes = R.string.module_cash_subtitle,
            icon = Icons.Default.AccountBalanceWallet,
            route = AppRoutes.CASH,
            requiredAnyPermissions = setOf(
                BackendPermissions.WASOOLI_MANAGE,
                BackendPermissions.WASOOLI_COLLECT,
                BackendPermissions.EXPENSES_MANAGE,
            ),
        ),
        ModuleItem(
            id = ModuleId.EXPENSES,
            group = ModuleGroup.DAILY_OPERATIONS,
            titleRes = R.string.module_expenses_title,
            subtitleRes = R.string.module_expenses_subtitle,
            icon = Icons.Default.Receipt,
            route = AppRoutes.EXPENSES,
            requiredAnyPermissions = setOf(BackendPermissions.EXPENSES_MANAGE),
        ),
        ModuleItem(
            id = ModuleId.APPROVALS,
            group = ModuleGroup.DAILY_OPERATIONS,
            titleRes = R.string.module_approvals_title,
            subtitleRes = R.string.module_approvals_subtitle,
            icon = Icons.AutoMirrored.Filled.FactCheck,
            route = AppRoutes.APPROVALS,
            ownerOnly = true,
        ),
        ModuleItem(
            id = ModuleId.SYNC_QUEUE,
            group = ModuleGroup.DAILY_OPERATIONS,
            titleRes = R.string.module_sync_queue_title,
            subtitleRes = R.string.module_sync_queue_subtitle,
            icon = Icons.Default.Sync,
            route = AppRoutes.SYNC_QUEUE,
        ),

        // Stock & Suppliers
        ModuleItem(
            id = ModuleId.SUPPLIERS_PURCHASES,
            group = ModuleGroup.STOCK_AND_SUPPLIERS,
            titleRes = R.string.module_suppliers_title,
            subtitleRes = R.string.module_suppliers_subtitle,
            icon = Icons.Default.LocalShipping,
            route = AppRoutes.SUPPLIERS_PURCHASES,
            requiredAnyPermissions = setOf(BackendPermissions.PURCHASES_MANAGE),
        ),
        ModuleItem(
            id = ModuleId.TRANSFERS,
            group = ModuleGroup.STOCK_AND_SUPPLIERS,
            titleRes = R.string.module_transfers_title,
            subtitleRes = R.string.module_transfers_subtitle,
            icon = Icons.Default.SwapHoriz,
            route = AppRoutes.TRANSFERS,
            requiredAnyPermissions = setOf(BackendPermissions.INVENTORY_MANAGE),
        ),
        ModuleItem(
            id = ModuleId.WARRANTIES,
            group = ModuleGroup.STOCK_AND_SUPPLIERS,
            titleRes = R.string.module_warranties_title,
            subtitleRes = R.string.module_warranties_subtitle,
            icon = Icons.Default.VerifiedUser,
            route = AppRoutes.WARRANTIES,
            requiredAnyPermissions = setOf(
                BackendPermissions.INVENTORY_MANAGE,
                BackendPermissions.SALES_REFUND,
            ),
        ),

        // Field Ops & Customer Extras
        ModuleItem(
            id = ModuleId.WASOOLI,
            group = ModuleGroup.FIELD_OPS,
            titleRes = R.string.module_wasooli_title,
            subtitleRes = R.string.module_wasooli_subtitle,
            icon = Icons.AutoMirrored.Filled.Assignment,
            route = AppRoutes.WASOOLI,
            requiredAnyPermissions = setOf(
                BackendPermissions.WASOOLI_COLLECT,
                BackendPermissions.WASOOLI_MANAGE,
            ),
        ),
        ModuleItem(
            id = ModuleId.SAVINGS,
            group = ModuleGroup.FIELD_OPS,
            titleRes = R.string.module_savings_title,
            subtitleRes = R.string.module_savings_subtitle,
            icon = Icons.Default.Savings,
            route = AppRoutes.SAVINGS,
            requiredAnyPermissions = setOf(BackendPermissions.POS_CHECKOUT),
        ),
        ModuleItem(
            id = ModuleId.EMPLOYEE_ADVANCES,
            group = ModuleGroup.FIELD_OPS,
            titleRes = R.string.module_advances_title,
            subtitleRes = R.string.module_advances_subtitle,
            icon = Icons.Default.Payments,
            route = AppRoutes.EMPLOYEE_ADVANCES,
            ownerOnly = true,
        ),

        // Reports & Owner Controls
        ModuleItem(
            id = ModuleId.REPORTS,
            group = ModuleGroup.REPORTS_AND_ADMIN,
            titleRes = R.string.module_reports_title,
            subtitleRes = R.string.module_reports_subtitle,
            icon = Icons.Default.BarChart,
            route = AppRoutes.REPORTS,
            requiredAnyPermissions = setOf(BackendPermissions.REPORTS_PROFIT_VIEW),
        ),
        ModuleItem(
            id = ModuleId.OPENING_BALANCES,
            group = ModuleGroup.REPORTS_AND_ADMIN,
            titleRes = R.string.module_opening_balances_title,
            subtitleRes = R.string.module_opening_balances_subtitle,
            icon = Icons.Default.UploadFile,
            route = AppRoutes.OPENING_BALANCES,
            ownerOnly = true,
        ),
        ModuleItem(
            id = ModuleId.ADMIN_ACCESS,
            group = ModuleGroup.REPORTS_AND_ADMIN,
            titleRes = R.string.module_admin_access_title,
            subtitleRes = R.string.module_admin_access_subtitle,
            icon = Icons.Default.ManageAccounts,
            route = AppRoutes.ADMIN_ACCESS,
            ownerOnly = true,
        ),
        ModuleItem(
            id = ModuleId.LIABILITIES,
            group = ModuleGroup.REPORTS_AND_ADMIN,
            titleRes = R.string.module_liabilities_title,
            subtitleRes = R.string.module_liabilities_subtitle,
            icon = Icons.Default.RequestQuote,
            route = AppRoutes.LIABILITIES,
            ownerOnly = true,
        ),
        ModuleItem(
            id = ModuleId.DOCUMENTS,
            group = ModuleGroup.REPORTS_AND_ADMIN,
            titleRes = R.string.module_documents_title,
            subtitleRes = R.string.module_documents_subtitle,
            icon = Icons.Default.Description,
            route = AppRoutes.DOCUMENTS,
            ownerOnly = true,
        ),
        ModuleItem(
            id = ModuleId.KEY_MANAGEMENT,
            group = ModuleGroup.REPORTS_AND_ADMIN,
            titleRes = R.string.module_key_management_title,
            subtitleRes = R.string.module_key_management_subtitle,
            icon = Icons.Default.VpnKey,
            route = AppRoutes.KEY_MANAGEMENT,
            ownerOnly = true,
        ),
        ModuleItem(
            id = ModuleId.SETUP_ADMIN,
            group = ModuleGroup.REPORTS_AND_ADMIN,
            titleRes = R.string.module_setup_admin_title,
            subtitleRes = R.string.module_setup_admin_subtitle,
            icon = Icons.Default.AdminPanelSettings,
            route = AppRoutes.SETTINGS,
            ownerOnly = true,
        ),
        ModuleItem(
            id = ModuleId.DIAGNOSTICS,
            group = ModuleGroup.REPORTS_AND_ADMIN,
            titleRes = R.string.module_diagnostics_title,
            subtitleRes = R.string.module_diagnostics_subtitle,
            icon = Icons.Default.BugReport,
            route = AppRoutes.DIAGNOSTICS,
            ownerOnly = true,
        ),

        // Always-available account preferences (shop switch, language, sign out)
        ModuleItem(
            id = ModuleId.ACCOUNT_SETTINGS,
            group = ModuleGroup.ACCOUNT,
            titleRes = R.string.module_account_title,
            subtitleRes = R.string.module_account_subtitle,
            icon = Icons.Default.Settings,
            route = AppRoutes.SETTINGS,
        ),
    )

    fun isVisibleTo(item: ModuleItem, session: StoredSession?): Boolean {
        if (session == null) return false
        if (session.isOwner) return true
        if (item.ownerOnly) return false
        if (item.requiredAnyPermissions.isEmpty()) return true
        return session.permissions.any { perm -> perm in item.requiredAnyPermissions }
    }

    fun visibleModules(session: StoredSession?): List<ModuleItem> =
        all.filter { isVisibleTo(it, session) }

    fun visibleGroups(session: StoredSession?): List<Pair<ModuleGroup, List<ModuleItem>>> {
        val visible = visibleModules(session)
        return ModuleGroup.entries.mapNotNull { group ->
            val items = visible.filter { it.group == group }
            if (items.isEmpty()) null else group to items
        }
    }
}
