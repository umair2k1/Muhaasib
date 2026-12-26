package com.muhaasib.app.ui.adminaccess

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.PrimaryTabRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.LocationTypeAdminDto
import com.muhaasib.app.data.repository.RoleAdminDto
import com.muhaasib.app.data.repository.UserAdminDto
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.EmptyState
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.InitialsAvatar
import com.muhaasib.app.ui.components.MuhaasibLinearLoadingIndicator
import com.muhaasib.app.ui.components.OwnerOnlyAccessCard
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import com.muhaasib.app.ui.theme.withTabularNumerals
import java.math.BigDecimal

@Composable
fun AdminAccessScreen(
    state: AdminAccessUiState,
    onSelectTab: (AdminAccessTab) -> Unit,
    onRefresh: () -> Unit,
    onIncludeInactiveChange: (Boolean) -> Unit,
    onCreateUser: (String, String, String, String?, String?, () -> Unit) -> Unit,
    onAssignRole: (String, String, String?, () -> Unit) -> Unit,
    onAssignBranch: (String, String, Boolean, () -> Unit) -> Unit,
    onDeactivateUser: (String, () -> Unit) -> Unit,
    onResetPassword: (String, String, () -> Unit) -> Unit,
    onSetDiscountLimit: (String, BigDecimal?, BigDecimal?, () -> Unit) -> Unit,
    onCreateRole: (String, List<String>, () -> Unit) -> Unit,
    onUpdateRole: (String, String, List<String>, () -> Unit) -> Unit,
    onCreateLocationType: (String, String, Boolean, Boolean, () -> Unit) -> Unit,
    onUpdateLocationType: (String, String, Boolean, Boolean, Boolean, () -> Unit) -> Unit,
    onDismissUsersError: () -> Unit,
    onDismissRolesError: () -> Unit,
    onDismissLocationTypesError: () -> Unit,
    onDismissActionError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    if (!state.isOwner) {
        OwnerOnlyAccessCard(
            title = stringResource(R.string.wave_d_owner_only_title),
            message = stringResource(R.string.wave_d_owner_only_message),
            modifier = modifier,
        )
        return
    }

    var showCreateUserSheet by remember { mutableStateOf(false) }
    var assignRoleTarget by remember { mutableStateOf<UserAdminDto?>(null) }
    var assignBranchTarget by remember { mutableStateOf<UserAdminDto?>(null) }
    var deactivateTarget by remember { mutableStateOf<UserAdminDto?>(null) }
    var resetPasswordTarget by remember { mutableStateOf<UserAdminDto?>(null) }
    var discountLimitTarget by remember { mutableStateOf<UserAdminDto?>(null) }

    var showCreateRoleSheet by remember { mutableStateOf(false) }
    var editRoleTarget by remember { mutableStateOf<RoleAdminDto?>(null) }

    var showCreateLocationTypeSheet by remember { mutableStateOf(false) }
    var editLocationTypeTarget by remember { mutableStateOf<LocationTypeAdminDto?>(null) }

    Column(modifier = modifier.fillMaxSize()) {
        PrimaryTabRow(selectedTabIndex = state.selectedTab.ordinal) {
            Tab(
                selected = state.selectedTab == AdminAccessTab.USERS,
                onClick = { onSelectTab(AdminAccessTab.USERS) },
                text = { Text(stringResource(R.string.admin_tab_users)) },
            )
            Tab(
                selected = state.selectedTab == AdminAccessTab.ROLES,
                onClick = { onSelectTab(AdminAccessTab.ROLES) },
                text = { Text(stringResource(R.string.admin_tab_roles)) },
            )
            Tab(
                selected = state.selectedTab == AdminAccessTab.LOCATION_TYPES,
                onClick = { onSelectTab(AdminAccessTab.LOCATION_TYPES) },
                text = { Text(stringResource(R.string.admin_tab_location_types)) },
            )
        }

        if (state.isLoadingUsers || state.isLoadingRoles || state.isLoadingLocationTypes || state.isSubmitting) {
            MuhaasibLinearLoadingIndicator()
        }

        if (state.actionError != null) {
            ApiErrorBanner(
                error = state.actionError,
                onDismiss = onDismissActionError,
                screenContext = "Staff & Access Admin",
                modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp),
            )
        }

        when (state.selectedTab) {
            AdminAccessTab.USERS -> UsersTabContent(
                users = state.users,
                error = state.usersError,
                onDismissError = onDismissUsersError,
                onRefresh = onRefresh,
                onAddUser = { showCreateUserSheet = true },
                onAssignRole = { assignRoleTarget = it },
                onAssignBranch = { assignBranchTarget = it },
                onSetDiscountLimit = { discountLimitTarget = it },
                onResetPassword = { resetPasswordTarget = it },
                onDeactivate = { deactivateTarget = it },
            )
            AdminAccessTab.ROLES -> RolesTabContent(
                roles = state.roles,
                error = state.rolesError,
                onDismissError = onDismissRolesError,
                onRefresh = onRefresh,
                onAddRole = { showCreateRoleSheet = true },
                onEditRole = { editRoleTarget = it },
            )
            AdminAccessTab.LOCATION_TYPES -> LocationTypesTabContent(
                items = state.locationTypes,
                includeInactive = state.includeInactiveLocationTypes,
                onIncludeInactiveChange = onIncludeInactiveChange,
                error = state.locationTypesError,
                onDismissError = onDismissLocationTypesError,
                onRefresh = onRefresh,
                onAdd = { showCreateLocationTypeSheet = true },
                onEdit = { editLocationTypeTarget = it },
            )
        }
    }

    if (showCreateUserSheet) {
        CreateUserSheet(
            roles = state.roles,
            branches = state.branches,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showCreateUserSheet = false },
            onSubmit = { email, name, password, roleId, branchId ->
                onCreateUser(email, name, password, roleId, branchId) { showCreateUserSheet = false }
            },
        )
    }
    assignRoleTarget?.let { user ->
        AssignRoleSheet(
            user = user,
            roles = state.roles,
            branches = state.branches,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { assignRoleTarget = null },
            onSubmit = { roleId, branchId ->
                onAssignRole(user.id, roleId, branchId) { assignRoleTarget = null }
            },
        )
    }
    assignBranchTarget?.let { user ->
        AssignBranchSheet(
            user = user,
            branches = state.branches,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { assignBranchTarget = null },
            onSubmit = { branchId, isDefault ->
                onAssignBranch(user.id, branchId, isDefault) { assignBranchTarget = null }
            },
        )
    }
    deactivateTarget?.let { user ->
        DeactivateUserSheet(
            user = user,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { deactivateTarget = null },
            onConfirm = { onDeactivateUser(user.id) { deactivateTarget = null } },
        )
    }
    resetPasswordTarget?.let { user ->
        ResetPasswordSheet(
            user = user,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { resetPasswordTarget = null },
            onSubmit = { tempPassword ->
                onResetPassword(user.id, tempPassword) { resetPasswordTarget = null }
            },
        )
    }
    discountLimitTarget?.let { user ->
        DiscountLimitSheet(
            user = user,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { discountLimitTarget = null },
            onSubmit = { pct, amt ->
                onSetDiscountLimit(user.id, pct, amt) { discountLimitTarget = null }
            },
        )
    }
    if (showCreateRoleSheet) {
        RoleEditorSheet(
            existing = null,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showCreateRoleSheet = false },
            onSubmit = { name, perms ->
                onCreateRole(name, perms) { showCreateRoleSheet = false }
            },
        )
    }
    editRoleTarget?.let { role ->
        RoleEditorSheet(
            existing = role,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { editRoleTarget = null },
            onSubmit = { name, perms ->
                onUpdateRole(role.id, name, perms) { editRoleTarget = null }
            },
        )
    }
    if (showCreateLocationTypeSheet) {
        LocationTypeEditorSheet(
            existing = null,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showCreateLocationTypeSheet = false },
            onSubmit = { code, name, cash, inv, _ ->
                onCreateLocationType(code, name, cash, inv) { showCreateLocationTypeSheet = false }
            },
        )
    }
    editLocationTypeTarget?.let { lt ->
        LocationTypeEditorSheet(
            existing = lt,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { editLocationTypeTarget = null },
            onSubmit = { _, name, cash, inv, active ->
                onUpdateLocationType(lt.id, name, cash, inv, active) { editLocationTypeTarget = null }
            },
        )
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun UsersTabContent(
    users: List<UserAdminDto>,
    error: ApiError?,
    onDismissError: () -> Unit,
    onRefresh: () -> Unit,
    onAddUser: () -> Unit,
    onAssignRole: (UserAdminDto) -> Unit,
    onAssignBranch: (UserAdminDto) -> Unit,
    onSetDiscountLimit: (UserAdminDto) -> Unit,
    onResetPassword: (UserAdminDto) -> Unit,
    onDeactivate: (UserAdminDto) -> Unit,
) {
    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        if (error != null) {
            item(key = "users-error") {
                ApiErrorBanner(
                    error = error,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Admin / Users",
                )
            }
        }
        item(key = "users-header") {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Button(
                    onClick = onAddUser,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(stringResource(R.string.admin_add_user))
                }
                IconButton(onClick = onRefresh, modifier = Modifier.size(48.dp)) {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }
        }
        if (users.isEmpty() && error == null) {
            item(key = "users-empty") {
                EmptyState(
                    illustrationRes = R.drawable.ic_empty_accounts,
                    title = stringResource(R.string.admin_users_empty),
                    message = stringResource(R.string.admin_users_empty_subtitle),
                )
            }
        }
        items(users, key = { it.id }) { user ->
            Surface(
                shape = MaterialTheme.shapes.large,
                color = MaterialTheme.colorScheme.surfaceContainerLow,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(
                    modifier = Modifier.padding(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        InitialsAvatar(name = user.displayName, size = 44.dp)
                        Column(modifier = Modifier.weight(1f)) {
                            Text(user.displayName, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
                            Text(user.email, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                        FlowRow(
                            horizontalArrangement = Arrangement.spacedBy(4.dp),
                            verticalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            if (user.isOwner) {
                                StatusPill(text = stringResource(R.string.role_owner), tone = StatusTone.PRIMARY)
                            }
                            StatusPill(
                                text = stringResource(
                                    if (user.isActive) R.string.admin_status_active else R.string.admin_status_inactive,
                                ),
                                tone = if (user.isActive) StatusTone.SUCCESS else StatusTone.NEUTRAL,
                                showDot = true,
                            )
                        }
                    }
                    if (user.roles.isNotEmpty()) {
                        Text(
                            text = stringResource(
                                R.string.admin_user_roles_format,
                                user.roles.joinToString(", ") {
                                    if (it.branchId == null) "${it.roleName} (*)" else it.roleName
                                },
                            ),
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                    if (user.branches.isNotEmpty()) {
                        Text(
                            text = stringResource(
                                R.string.admin_user_branches_format,
                                user.branches.joinToString(", ") {
                                    if (it.isDefault) "${it.branchCode} ★" else it.branchCode
                                },
                            ),
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                    val pctText = user.maxDiscountPercent?.toPlainString() ?: "—"
                    val amtText = user.maxDiscountAmount?.let { Formatters.currency(it) } ?: "—"
                    Text(
                        text = stringResource(R.string.admin_user_discount_format, pctText, amtText),
                        style = MaterialTheme.typography.labelSmall.withTabularNumerals(),
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        OutlinedButton(
                            onClick = { onAssignRole(user) },
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) { Text(stringResource(R.string.admin_action_assign_role)) }
                        OutlinedButton(
                            onClick = { onAssignBranch(user) },
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) { Text(stringResource(R.string.admin_action_assign_branch)) }
                        OutlinedButton(
                            onClick = { onSetDiscountLimit(user) },
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) { Text(stringResource(R.string.admin_action_discount_limit)) }
                        OutlinedButton(
                            onClick = { onResetPassword(user) },
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) { Text(stringResource(R.string.admin_action_reset_password)) }
                        if (user.isActive && !user.isOwner) {
                            TextButton(
                                onClick = { onDeactivate(user) },
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Text(
                                    stringResource(R.string.admin_action_deactivate),
                                    color = MaterialTheme.colorScheme.error,
                                )
                            }
                        }
                    }
                }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun RolesTabContent(
    roles: List<RoleAdminDto>,
    error: ApiError?,
    onDismissError: () -> Unit,
    onRefresh: () -> Unit,
    onAddRole: () -> Unit,
    onEditRole: (RoleAdminDto) -> Unit,
) {
    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        if (error != null) {
            item(key = "roles-error") {
                ApiErrorBanner(
                    error = error,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Admin / Roles",
                )
            }
        }
        item(key = "roles-header") {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Button(
                    onClick = onAddRole,
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(stringResource(R.string.admin_add_role))
                }
                IconButton(onClick = onRefresh, modifier = Modifier.size(48.dp)) {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }
        }
        items(roles, key = { it.id }) { role ->
            Surface(
                shape = MaterialTheme.shapes.large,
                color = MaterialTheme.colorScheme.surfaceContainerLow,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(
                    modifier = Modifier.padding(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                            modifier = Modifier.weight(1f),
                        ) {
                            Text(role.name, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
                            if (role.isOwner) {
                                Icon(Icons.Default.Lock, contentDescription = null, modifier = Modifier.size(16.dp))
                            }
                        }
                        if (role.isOwner) {
                            StatusPill(text = stringResource(R.string.admin_role_locked), tone = StatusTone.PRIMARY)
                        } else {
                            OutlinedButton(
                                onClick = { onEditRole(role) },
                                shape = MuhaasibShapeTokens.Pill,
                                modifier = Modifier.heightIn(min = 48.dp),
                            ) {
                                Text(stringResource(R.string.action_edit))
                            }
                        }
                    }
                    Text(
                        text = stringResource(R.string.admin_role_perm_count_format, role.permissions.size),
                        style = MaterialTheme.typography.bodySmall.withTabularNumerals(),
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    if (role.permissions.isNotEmpty()) {
                        FlowRow(
                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                            verticalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            role.permissions.sorted().forEach { code ->
                                StatusPill(text = code, tone = StatusTone.NEUTRAL)
                            }
                        }
                    }
                }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun LocationTypesTabContent(
    items: List<LocationTypeAdminDto>,
    includeInactive: Boolean,
    onIncludeInactiveChange: (Boolean) -> Unit,
    error: ApiError?,
    onDismissError: () -> Unit,
    onRefresh: () -> Unit,
    onAdd: () -> Unit,
    onEdit: (LocationTypeAdminDto) -> Unit,
) {
    LazyColumn(
        modifier = Modifier.fillMaxSize(),
        contentPadding = PaddingValues(16.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        if (error != null) {
            item(key = "lt-error") {
                ApiErrorBanner(
                    error = error,
                    onDismiss = onDismissError,
                    actionLabel = stringResource(R.string.action_retry),
                    onAction = onRefresh,
                    screenContext = "Admin / Location Types",
                )
            }
        }
        item(key = "lt-header") {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Button(
                        onClick = onAdd,
                        shape = MuhaasibShapeTokens.Pill,
                        modifier = Modifier.heightIn(min = 48.dp),
                    ) {
                        Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(6.dp))
                        Text(stringResource(R.string.admin_add_location_type))
                    }
                    IconButton(onClick = onRefresh, modifier = Modifier.size(48.dp)) {
                        Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                    }
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Switch(checked = includeInactive, onCheckedChange = onIncludeInactiveChange)
                    Spacer(Modifier.width(8.dp))
                    Text(stringResource(R.string.admin_show_inactive))
                }
            }
        }
        items(items, key = { it.id }) { lt ->
            Surface(
                shape = MaterialTheme.shapes.large,
                color = MaterialTheme.colorScheme.surfaceContainerLow,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(
                    modifier = Modifier.padding(16.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(lt.name, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
                            Text(lt.code, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                        OutlinedButton(
                            onClick = { onEdit(lt) },
                            shape = MuhaasibShapeTokens.Pill,
                            modifier = Modifier.heightIn(min = 48.dp),
                        ) {
                            Text(stringResource(R.string.action_edit))
                        }
                    }
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        if (lt.holdsInventory) {
                            StatusPill(text = stringResource(R.string.admin_lt_holds_inventory), tone = StatusTone.INFO)
                        }
                        if (lt.maintainsCashBalance) {
                            StatusPill(text = stringResource(R.string.admin_lt_maintains_cash), tone = StatusTone.SUCCESS)
                        }
                        if (lt.isBuiltIn) {
                            StatusPill(text = stringResource(R.string.admin_lt_built_in), tone = StatusTone.NEUTRAL)
                        }
                        if (!lt.isActive) {
                            StatusPill(text = stringResource(R.string.admin_status_inactive), tone = StatusTone.ERROR)
                        }
                    }
                }
            }
        }
    }
}
