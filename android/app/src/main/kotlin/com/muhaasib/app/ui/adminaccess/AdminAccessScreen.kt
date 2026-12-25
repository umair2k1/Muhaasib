package com.muhaasib.app.ui.adminaccess

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Tab
import androidx.compose.material3.TabRow
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.AdminAccessValidation
import com.muhaasib.app.data.repository.LocationTypeAdminDto
import com.muhaasib.app.data.repository.PermissionCatalogCodes
import com.muhaasib.app.data.repository.RoleAdminDto
import com.muhaasib.app.data.repository.UserAdminDto
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.OwnerOnlyAccessCard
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

    var showCreateUserDialog by remember { mutableStateOf(false) }
    var assignRoleTarget by remember { mutableStateOf<UserAdminDto?>(null) }
    var assignBranchTarget by remember { mutableStateOf<UserAdminDto?>(null) }
    var deactivateTarget by remember { mutableStateOf<UserAdminDto?>(null) }
    var resetPasswordTarget by remember { mutableStateOf<UserAdminDto?>(null) }
    var discountLimitTarget by remember { mutableStateOf<UserAdminDto?>(null) }

    var showCreateRoleDialog by remember { mutableStateOf(false) }
    var editRoleTarget by remember { mutableStateOf<RoleAdminDto?>(null) }

    var showCreateLocationTypeDialog by remember { mutableStateOf(false) }
    var editLocationTypeTarget by remember { mutableStateOf<LocationTypeAdminDto?>(null) }

    Column(modifier = modifier.fillMaxSize()) {
        TabRow(selectedTabIndex = state.selectedTab.ordinal) {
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
            LinearProgressIndicator(modifier = Modifier.fillMaxWidth())
        }

        if (state.actionError != null) {
            ApiErrorBanner(
                error = state.actionError,
                onDismiss = onDismissActionError,
                screenContext = "Staff & Access Admin",
                modifier = Modifier.padding(horizontal = 12.dp, vertical = 6.dp),
            )
        }

        when (state.selectedTab) {
            AdminAccessTab.USERS -> UsersTabContent(
                users = state.users,
                error = state.usersError,
                onDismissError = onDismissUsersError,
                onRefresh = onRefresh,
                onAddUser = { showCreateUserDialog = true },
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
                onAddRole = { showCreateRoleDialog = true },
                onEditRole = { editRoleTarget = it },
            )
            AdminAccessTab.LOCATION_TYPES -> LocationTypesTabContent(
                items = state.locationTypes,
                includeInactive = state.includeInactiveLocationTypes,
                onIncludeInactiveChange = onIncludeInactiveChange,
                error = state.locationTypesError,
                onDismissError = onDismissLocationTypesError,
                onRefresh = onRefresh,
                onAdd = { showCreateLocationTypeDialog = true },
                onEdit = { editLocationTypeTarget = it },
            )
        }
    }

    if (showCreateUserDialog) {
        CreateUserDialog(
            roles = state.roles,
            branches = state.branches,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showCreateUserDialog = false },
            onSubmit = { email, name, password, roleId, branchId ->
                onCreateUser(email, name, password, roleId, branchId) { showCreateUserDialog = false }
            },
        )
    }
    assignRoleTarget?.let { user ->
        AssignRoleDialog(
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
        AssignBranchDialog(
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
        AlertDialog(
            onDismissRequest = { if (!state.isSubmitting) deactivateTarget = null },
            title = { Text(stringResource(R.string.admin_deactivate_confirm_title)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    if (state.actionError != null) {
                        ApiErrorBanner(
                            error = state.actionError,
                            onDismiss = onDismissActionError,
                            screenContext = "Admin / Deactivate User",
                        )
                    }
                    Text(stringResource(R.string.admin_deactivate_confirm_body, user.displayName, user.email))
                }
            },
            confirmButton = {
                Button(
                    enabled = !state.isSubmitting,
                    onClick = { onDeactivateUser(user.id) { deactivateTarget = null } },
                ) {
                    Text(stringResource(R.string.admin_action_deactivate))
                }
            },
            dismissButton = {
                TextButton(enabled = !state.isSubmitting, onClick = { deactivateTarget = null }) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }
    resetPasswordTarget?.let { user ->
        ResetPasswordDialog(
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
        DiscountLimitDialog(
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
    if (showCreateRoleDialog) {
        RoleEditorDialog(
            existing = null,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showCreateRoleDialog = false },
            onSubmit = { name, perms ->
                onCreateRole(name, perms) { showCreateRoleDialog = false }
            },
        )
    }
    editRoleTarget?.let { role ->
        RoleEditorDialog(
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
    if (showCreateLocationTypeDialog) {
        LocationTypeEditorDialog(
            existing = null,
            isSubmitting = state.isSubmitting,
            error = state.actionError,
            onDismissError = onDismissActionError,
            onDismiss = { showCreateLocationTypeDialog = false },
            onSubmit = { code, name, cash, inv, _ ->
                onCreateLocationType(code, name, cash, inv) { showCreateLocationTypeDialog = false }
            },
        )
    }
    editLocationTypeTarget?.let { lt ->
        LocationTypeEditorDialog(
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
    error: com.muhaasib.app.core.network.ApiError?,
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
        modifier = Modifier
            .fillMaxSize()
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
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
                Button(onClick = onAddUser) {
                    Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(stringResource(R.string.admin_add_user))
                }
                IconButton(onClick = onRefresh) {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }
        }
        if (users.isEmpty() && error == null) {
            item(key = "users-empty") {
                Text(
                    text = stringResource(R.string.admin_users_empty),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.padding(vertical = 16.dp),
                )
            }
        }
        items(users, key = { it.id }) { user ->
            Card(modifier = Modifier.fillMaxWidth()) {
                Column(
                    modifier = Modifier.padding(12.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(user.displayName, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.Bold)
                            Text(user.email, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                        Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                            if (user.isOwner) {
                                AssistChip(onClick = {}, label = { Text(stringResource(R.string.role_owner)) })
                            }
                            AssistChip(
                                onClick = {},
                                label = {
                                    Text(
                                        stringResource(
                                            if (user.isActive) R.string.admin_status_active else R.string.admin_status_inactive,
                                        ),
                                    )
                                },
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
                        style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        OutlinedButton(onClick = { onAssignRole(user) }) { Text(stringResource(R.string.admin_action_assign_role)) }
                        OutlinedButton(onClick = { onAssignBranch(user) }) { Text(stringResource(R.string.admin_action_assign_branch)) }
                        OutlinedButton(onClick = { onSetDiscountLimit(user) }) { Text(stringResource(R.string.admin_action_discount_limit)) }
                        OutlinedButton(onClick = { onResetPassword(user) }) { Text(stringResource(R.string.admin_action_reset_password)) }
                        if (user.isActive && !user.isOwner) {
                            TextButton(onClick = { onDeactivate(user) }) {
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
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onRefresh: () -> Unit,
    onAddRole: () -> Unit,
    onEditRole: (RoleAdminDto) -> Unit,
) {
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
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
                Button(onClick = onAddRole) {
                    Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(6.dp))
                    Text(stringResource(R.string.admin_add_role))
                }
                IconButton(onClick = onRefresh) {
                    Icon(Icons.Default.Refresh, contentDescription = stringResource(R.string.action_refresh))
                }
            }
        }
        items(roles, key = { it.id }) { role ->
            Card(modifier = Modifier.fillMaxWidth()) {
                Column(
                    modifier = Modifier.padding(12.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            Text(role.name, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.Bold)
                            if (role.isOwner) {
                                Icon(Icons.Default.Lock, contentDescription = null, modifier = Modifier.size(16.dp))
                            }
                        }
                        if (role.isOwner) {
                            AssistChip(onClick = {}, label = { Text(stringResource(R.string.admin_role_locked)) })
                        } else {
                            OutlinedButton(onClick = { onEditRole(role) }) {
                                Text(stringResource(R.string.action_edit))
                            }
                        }
                    }
                    Text(
                        text = stringResource(R.string.admin_role_perm_count_format, role.permissions.size),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    if (role.permissions.isNotEmpty()) {
                        FlowRow(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                            role.permissions.sorted().forEach { code ->
                                AssistChip(onClick = {}, label = { Text(code, style = MaterialTheme.typography.labelSmall) })
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun LocationTypesTabContent(
    items: List<LocationTypeAdminDto>,
    includeInactive: Boolean,
    onIncludeInactiveChange: (Boolean) -> Unit,
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onRefresh: () -> Unit,
    onAdd: () -> Unit,
    onEdit: (LocationTypeAdminDto) -> Unit,
) {
    LazyColumn(
        modifier = Modifier
            .fillMaxSize()
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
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
                    Button(onClick = onAdd) {
                        Icon(Icons.Default.Add, contentDescription = null, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(6.dp))
                        Text(stringResource(R.string.admin_add_location_type))
                    }
                    IconButton(onClick = onRefresh) {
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
            Card(modifier = Modifier.fillMaxWidth()) {
                Column(
                    modifier = Modifier.padding(12.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(lt.name, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.Bold)
                            Text(lt.code, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                        OutlinedButton(onClick = { onEdit(lt) }) {
                            Text(stringResource(R.string.action_edit))
                        }
                    }
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        if (lt.holdsInventory) {
                            AssistChip(onClick = {}, label = { Text(stringResource(R.string.admin_lt_holds_inventory)) })
                        }
                        if (lt.maintainsCashBalance) {
                            AssistChip(onClick = {}, label = { Text(stringResource(R.string.admin_lt_maintains_cash)) })
                        }
                        if (lt.isBuiltIn) {
                            AssistChip(onClick = {}, label = { Text(stringResource(R.string.admin_lt_built_in)) })
                        }
                        if (!lt.isActive) {
                            AssistChip(onClick = {}, label = { Text(stringResource(R.string.admin_status_inactive)) })
                        }
                    }
                }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun CreateUserDialog(
    roles: List<RoleAdminDto>,
    branches: List<BranchEntity>,
    isSubmitting: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String, String, String, String?, String?) -> Unit,
) {
    var email by remember { mutableStateOf("") }
    var displayName by remember { mutableStateOf("") }
    var password by remember { mutableStateOf("") }
    var selectedRoleId by remember { mutableStateOf<String?>(null) }
    var selectedBranchId by remember { mutableStateOf<String?>(null) }
    val branchWithoutRole = selectedBranchId != null && selectedRoleId == null

    AlertDialog(
        onDismissRequest = {
            if (!isSubmitting) {
                password = ""
                onDismiss()
            }
        },
        title = { Text(stringResource(R.string.admin_add_user)) },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Admin / Create User")
                }
                OutlinedTextField(
                    value = email,
                    onValueChange = { email = it },
                    label = { Text(stringResource(R.string.admin_email_label)) },
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email),
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = displayName,
                    onValueChange = { displayName = it },
                    label = { Text(stringResource(R.string.admin_display_name_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = password,
                    onValueChange = { password = it },
                    label = { Text(stringResource(R.string.admin_password_label)) },
                    singleLine = true,
                    visualTransformation = PasswordVisualTransformation(),
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password),
                    modifier = Modifier.fillMaxWidth(),
                )
                if (roles.isNotEmpty()) {
                    Text(stringResource(R.string.admin_initial_role_label), style = MaterialTheme.typography.labelMedium)
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        roles.filter { !it.isOwner }.forEach { role ->
                            FilterChip(
                                selected = selectedRoleId == role.id,
                                onClick = {
                                    selectedRoleId = if (selectedRoleId == role.id) null else role.id
                                    if (selectedRoleId == null) selectedBranchId = null
                                },
                                label = { Text(role.name) },
                            )
                        }
                    }
                }
                if (branches.isNotEmpty()) {
                    Text(stringResource(R.string.admin_initial_branch_label), style = MaterialTheme.typography.labelMedium)
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        branches.forEach { branch ->
                            FilterChip(
                                selected = selectedBranchId == branch.id,
                                enabled = selectedRoleId != null,
                                onClick = { selectedBranchId = if (selectedBranchId == branch.id) null else branch.id },
                                label = { Text(branch.code) },
                            )
                        }
                    }
                    if (selectedRoleId == null) {
                        Text(
                            text = stringResource(R.string.admin_initial_role_required_for_branch),
                            style = MaterialTheme.typography.labelSmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            }
        },
        confirmButton = {
            Button(
                enabled = !isSubmitting && email.isNotBlank() && displayName.isNotBlank() && password.length >= 8 && !branchWithoutRole,
                onClick = {
                    val pwd = password
                    password = ""
                    onSubmit(email, displayName, pwd, selectedRoleId, selectedBranchId)
                },
            ) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(
                enabled = !isSubmitting,
                onClick = {
                    password = ""
                    onDismiss()
                },
            ) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun AssignRoleDialog(
    user: UserAdminDto,
    roles: List<RoleAdminDto>,
    branches: List<BranchEntity>,
    isSubmitting: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String, String?) -> Unit,
) {
    var selectedRoleId by remember { mutableStateOf(roles.firstOrNull()?.id.orEmpty()) }
    var selectedBranchId by remember { mutableStateOf<String?>(null) }
    val selectedRole = roles.firstOrNull { it.id == selectedRoleId }

    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.admin_assign_role_title, user.displayName)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Admin / Assign Role")
                }
                FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    roles.forEach { role ->
                        FilterChip(
                            selected = selectedRoleId == role.id,
                            onClick = {
                                selectedRoleId = role.id
                                if (role.isOwner) selectedBranchId = null
                            },
                            label = { Text(role.name) },
                        )
                    }
                }
                if (selectedRole?.isOwner == true) {
                    Text(
                        text = stringResource(R.string.admin_owner_role_tenant_wide_hint),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                } else {
                    Text(stringResource(R.string.admin_branch_scope_label), style = MaterialTheme.typography.labelMedium)
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        FilterChip(
                            selected = selectedBranchId == null,
                            onClick = { selectedBranchId = null },
                            label = { Text(stringResource(R.string.admin_scope_all_branches)) },
                        )
                        branches.forEach { branch ->
                            FilterChip(
                                selected = selectedBranchId == branch.id,
                                onClick = { selectedBranchId = branch.id },
                                label = { Text(branch.code) },
                            )
                        }
                    }
                }
            }
        },
        confirmButton = {
            Button(
                enabled = !isSubmitting && selectedRoleId.isNotBlank(),
                onClick = { onSubmit(selectedRoleId, selectedBranchId) },
            ) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(enabled = !isSubmitting, onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun AssignBranchDialog(
    user: UserAdminDto,
    branches: List<BranchEntity>,
    isSubmitting: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String, Boolean) -> Unit,
) {
    var selectedBranchId by remember { mutableStateOf(branches.firstOrNull()?.id.orEmpty()) }
    var isDefault by remember { mutableStateOf(false) }

    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.admin_assign_branch_title, user.displayName)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Admin / Assign Branch")
                }
                FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    branches.forEach { branch ->
                        FilterChip(
                            selected = selectedBranchId == branch.id,
                            onClick = { selectedBranchId = branch.id },
                            label = { Text("${branch.name} (${branch.code})") },
                        )
                    }
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(checked = isDefault, onCheckedChange = { isDefault = it })
                    Text(stringResource(R.string.admin_set_default_branch))
                }
            }
        },
        confirmButton = {
            Button(
                enabled = !isSubmitting && selectedBranchId.isNotBlank(),
                onClick = { onSubmit(selectedBranchId, isDefault) },
            ) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(enabled = !isSubmitting, onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun ResetPasswordDialog(
    user: UserAdminDto,
    isSubmitting: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String) -> Unit,
) {
    var tempPassword by remember { mutableStateOf("") }

    AlertDialog(
        onDismissRequest = {
            if (!isSubmitting) {
                tempPassword = ""
                onDismiss()
            }
        },
        title = { Text(stringResource(R.string.admin_reset_password_title, user.displayName)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Admin / Reset Password")
                }
                Text(
                    text = stringResource(R.string.admin_reset_password_hint),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                OutlinedTextField(
                    value = tempPassword,
                    onValueChange = { tempPassword = it },
                    label = { Text(stringResource(R.string.admin_temp_password_label)) },
                    singleLine = true,
                    visualTransformation = PasswordVisualTransformation(),
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password),
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                enabled = !isSubmitting && tempPassword.length >= 10,
                onClick = {
                    val value = tempPassword
                    tempPassword = ""
                    onSubmit(value)
                },
            ) {
                Text(stringResource(R.string.action_confirm))
            }
        },
        dismissButton = {
            TextButton(
                enabled = !isSubmitting,
                onClick = {
                    tempPassword = ""
                    onDismiss()
                },
            ) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}

@Composable
private fun DiscountLimitDialog(
    user: UserAdminDto,
    isSubmitting: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (BigDecimal?, BigDecimal?) -> Unit,
) {
    var percentText by remember(user) { mutableStateOf(user.maxDiscountPercent?.toPlainString().orEmpty()) }
    var amountText by remember(user) { mutableStateOf(user.maxDiscountAmount?.toPlainString().orEmpty()) }
    val trimmedPct = percentText.trim()
    val trimmedAmt = amountText.trim()
    val parsedPct = trimmedPct.takeIf { it.isNotEmpty() }?.toBigDecimalOrNull()
    val parsedAmt = trimmedAmt.takeIf { it.isNotEmpty() }?.toBigDecimalOrNull()
    val pctInvalid = trimmedPct.isNotEmpty() && (
        parsedPct == null ||
            parsedPct < BigDecimal.ZERO ||
            parsedPct > AdminAccessValidation.MAX_DISCOUNT_PERCENT ||
            !AdminAccessValidation.hasAtMostTwoDecimals(parsedPct)
        )
    val amtInvalid = trimmedAmt.isNotEmpty() && (
        parsedAmt == null ||
            parsedAmt < BigDecimal.ZERO ||
            parsedAmt > AdminAccessValidation.MAX_DISCOUNT_AMOUNT ||
            !AdminAccessValidation.hasAtMostTwoDecimals(parsedAmt)
        )

    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = { Text(stringResource(R.string.admin_discount_limit_title, user.displayName)) },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Admin / Discount Limit")
                }
                OutlinedTextField(
                    value = percentText,
                    onValueChange = { percentText = it },
                    label = { Text(stringResource(R.string.admin_max_discount_percent_label)) },
                    isError = pctInvalid,
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = amountText,
                    onValueChange = { amountText = it },
                    label = { Text(stringResource(R.string.admin_max_discount_amount_label)) },
                    isError = amtInvalid,
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(
                enabled = !isSubmitting && !pctInvalid && !amtInvalid,
                onClick = { onSubmit(parsedPct, parsedAmt) },
            ) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(enabled = !isSubmitting, onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun RoleEditorDialog(
    existing: RoleAdminDto?,
    isSubmitting: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String, List<String>) -> Unit,
) {
    var name by remember(existing) { mutableStateOf(existing?.name.orEmpty()) }
    val selectedPerms = remember(existing) {
        mutableStateListOf<String>().apply { addAll(existing?.permissions.orEmpty()) }
    }

    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = {
            Text(
                stringResource(if (existing == null) R.string.admin_add_role else R.string.admin_edit_role),
            )
        },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Admin / Role Editor")
                }
                OutlinedTextField(
                    value = name,
                    onValueChange = { name = it },
                    label = { Text(stringResource(R.string.admin_role_name_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                Text(stringResource(R.string.admin_role_permissions_label), style = MaterialTheme.typography.labelMedium)
                Column(
                    modifier = Modifier
                        .heightIn(max = 260.dp)
                        .verticalScroll(rememberScrollState()),
                ) {
                    PermissionCatalogCodes.all.forEach { code ->
                        val checked = code in selectedPerms
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Checkbox(
                                checked = checked,
                                onCheckedChange = { isChecked ->
                                    if (isChecked) {
                                        if (code !in selectedPerms) selectedPerms.add(code)
                                    } else {
                                        selectedPerms.remove(code)
                                    }
                                },
                            )
                            Text(code, style = MaterialTheme.typography.bodySmall)
                        }
                    }
                }
            }
        },
        confirmButton = {
            Button(
                enabled = !isSubmitting && name.isNotBlank(),
                onClick = { onSubmit(name, selectedPerms.toList()) },
            ) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(enabled = !isSubmitting, onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}

@Composable
private fun LocationTypeEditorDialog(
    existing: LocationTypeAdminDto?,
    isSubmitting: Boolean,
    error: com.muhaasib.app.core.network.ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String, String, Boolean, Boolean, Boolean) -> Unit,
) {
    var code by remember(existing) { mutableStateOf(existing?.code.orEmpty()) }
    var name by remember(existing) { mutableStateOf(existing?.name.orEmpty()) }
    var holdsInventory by remember(existing) { mutableStateOf(existing?.holdsInventory ?: true) }
    var maintainsCash by remember(existing) { mutableStateOf(existing?.maintainsCashBalance ?: false) }
    var isActive by remember(existing) { mutableStateOf(existing?.isActive ?: true) }

    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        title = {
            Text(
                stringResource(if (existing == null) R.string.admin_add_location_type else R.string.admin_edit_location_type),
            )
        },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Admin / Location Type")
                }
                if (existing == null) {
                    OutlinedTextField(
                        value = code,
                        onValueChange = { code = it },
                        label = { Text(stringResource(R.string.admin_lt_code_label)) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                OutlinedTextField(
                    value = name,
                    onValueChange = { name = it },
                    label = { Text(stringResource(R.string.admin_lt_name_label)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(checked = holdsInventory, onCheckedChange = { holdsInventory = it })
                    Text(stringResource(R.string.admin_lt_holds_inventory))
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(checked = maintainsCash, onCheckedChange = { maintainsCash = it })
                    Text(stringResource(R.string.admin_lt_maintains_cash))
                }
                if (existing != null) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Switch(checked = isActive, onCheckedChange = { isActive = it })
                        Spacer(Modifier.width(8.dp))
                        Text(stringResource(R.string.admin_status_active))
                    }
                }
                Spacer(Modifier.height(2.dp))
            }
        },
        confirmButton = {
            Button(
                enabled = !isSubmitting &&
                    name.isNotBlank() &&
                    (existing != null || code.isNotBlank()) &&
                    (holdsInventory || maintainsCash),
                onClick = { onSubmit(code, name, maintainsCash, holdsInventory, isActive) },
            ) {
                Text(stringResource(R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(enabled = !isSubmitting, onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
        },
    )
}
