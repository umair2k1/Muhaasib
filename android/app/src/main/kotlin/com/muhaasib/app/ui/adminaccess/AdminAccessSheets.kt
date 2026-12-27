package com.muhaasib.app.ui.adminaccess

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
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
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.AdminAccessValidation
import com.muhaasib.app.data.repository.LocationTypeAdminDto
import com.muhaasib.app.data.repository.PermissionCatalogCodes
import com.muhaasib.app.data.repository.RoleAdminDto
import com.muhaasib.app.data.repository.UserAdminDto
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.rememberGuardedModalSheetState
import com.muhaasib.app.ui.components.MuhaasibSheetDefaults
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import java.math.BigDecimal

@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
@Composable
internal fun CreateUserSheet(
    roles: List<RoleAdminDto>,
    branches: List<BranchEntity>,
    isSubmitting: Boolean,
    error: ApiError?,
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
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = {
            if (!isSubmitting) {
                password = ""
                onDismiss()
            }
        },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(R.string.admin_add_user),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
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
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = displayName,
                    onValueChange = { displayName = it },
                    label = { Text(stringResource(R.string.admin_display_name_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = password,
                    onValueChange = { password = it },
                    label = { Text(stringResource(R.string.admin_password_label)) },
                    singleLine = true,
                    visualTransformation = PasswordVisualTransformation(),
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password),
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                if (roles.isNotEmpty()) {
                    Text(stringResource(R.string.admin_initial_role_label), style = MaterialTheme.typography.labelMedium)
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        roles.filter { !it.isOwner }.forEach { role ->
                            FilterChip(
                                selected = selectedRoleId == role.id,
                                onClick = {
                                    selectedRoleId = if (selectedRoleId == role.id) null else role.id
                                    if (selectedRoleId == null) selectedBranchId = null
                                },
                                shape = MuhaasibShapeTokens.Pill,
                                label = { Text(role.name) },
                            )
                        }
                    }
                }
                if (branches.isNotEmpty()) {
                    Text(stringResource(R.string.admin_initial_branch_label), style = MaterialTheme.typography.labelMedium)
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        branches.forEach { branch ->
                            FilterChip(
                                selected = selectedBranchId == branch.id,
                                enabled = selectedRoleId != null,
                                onClick = { selectedBranchId = if (selectedBranchId == branch.id) null else branch.id },
                                shape = MuhaasibShapeTokens.Pill,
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
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(
                    enabled = !isSubmitting,
                    onClick = {
                        password = ""
                        onDismiss()
                    },
                ) {
                    Text(stringResource(R.string.action_cancel))
                }
                Button(
                    enabled = !isSubmitting && email.isNotBlank() && displayName.isNotBlank() && password.length >= 8 && !branchWithoutRole,
                    onClick = {
                        val pwd = password
                        password = ""
                        onSubmit(email, displayName, pwd, selectedRoleId, selectedBranchId)
                    },
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.action_save))
                }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
@Composable
internal fun AssignRoleSheet(
    user: UserAdminDto,
    roles: List<RoleAdminDto>,
    branches: List<BranchEntity>,
    isSubmitting: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String, String?) -> Unit,
) {
    var selectedRoleId by remember { mutableStateOf(roles.firstOrNull()?.id.orEmpty()) }
    var selectedBranchId by remember { mutableStateOf<String?>(null) }
    val selectedRole = roles.firstOrNull { it.id == selectedRoleId }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(R.string.admin_assign_role_title, user.displayName),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Admin / Assign Role")
                }
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    roles.forEach { role ->
                        FilterChip(
                            selected = selectedRoleId == role.id,
                            onClick = {
                                selectedRoleId = role.id
                                if (role.isOwner) selectedBranchId = null
                            },
                            shape = MuhaasibShapeTokens.Pill,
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
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                        verticalArrangement = Arrangement.spacedBy(4.dp),
                    ) {
                        FilterChip(
                            selected = selectedBranchId == null,
                            onClick = { selectedBranchId = null },
                            shape = MuhaasibShapeTokens.Pill,
                            label = { Text(stringResource(R.string.admin_scope_all_branches)) },
                        )
                        branches.forEach { branch ->
                            FilterChip(
                                selected = selectedBranchId == branch.id,
                                onClick = { selectedBranchId = branch.id },
                                shape = MuhaasibShapeTokens.Pill,
                                label = { Text(branch.code) },
                            )
                        }
                    }
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(enabled = !isSubmitting, onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    enabled = !isSubmitting && selectedRoleId.isNotBlank(),
                    onClick = { onSubmit(selectedRoleId, selectedBranchId) },
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.action_save))
                }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class, ExperimentalMaterial3Api::class)
@Composable
internal fun AssignBranchSheet(
    user: UserAdminDto,
    branches: List<BranchEntity>,
    isSubmitting: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String, Boolean) -> Unit,
) {
    var selectedBranchId by remember { mutableStateOf(branches.firstOrNull()?.id.orEmpty()) }
    var isDefault by remember { mutableStateOf(false) }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(R.string.admin_assign_branch_title, user.displayName),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Admin / Assign Branch")
                }
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    branches.forEach { branch ->
                        FilterChip(
                            selected = selectedBranchId == branch.id,
                            onClick = { selectedBranchId = branch.id },
                            shape = MuhaasibShapeTokens.Pill,
                            label = { Text("${branch.name} (${branch.code})") },
                        )
                    }
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(checked = isDefault, onCheckedChange = { isDefault = it })
                    Text(stringResource(R.string.admin_set_default_branch))
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(enabled = !isSubmitting, onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    enabled = !isSubmitting && selectedBranchId.isNotBlank(),
                    onClick = { onSubmit(selectedBranchId, isDefault) },
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.action_save))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun DeactivateUserSheet(
    user: UserAdminDto,
    isSubmitting: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onConfirm: () -> Unit,
) {
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)
    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(R.string.admin_deactivate_confirm_title),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(
                        error = error,
                        onDismiss = onDismissError,
                        screenContext = "Admin / Deactivate User",
                    )
                }
                Text(stringResource(R.string.admin_deactivate_confirm_body, user.displayName, user.email))
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(enabled = !isSubmitting, onClick = onDismiss) {
                    Text(stringResource(R.string.action_cancel))
                }
                Button(
                    enabled = !isSubmitting,
                    onClick = onConfirm,
                    colors = ButtonDefaults.buttonColors(containerColor = MaterialTheme.colorScheme.error),
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.admin_action_deactivate))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun ResetPasswordSheet(
    user: UserAdminDto,
    isSubmitting: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String) -> Unit,
) {
    var tempPassword by remember { mutableStateOf("") }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = {
            if (!isSubmitting) {
                tempPassword = ""
                onDismiss()
            }
        },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(R.string.admin_reset_password_title, user.displayName),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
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
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(
                    enabled = !isSubmitting,
                    onClick = {
                        tempPassword = ""
                        onDismiss()
                    },
                ) {
                    Text(stringResource(R.string.action_cancel))
                }
                Button(
                    enabled = !isSubmitting && tempPassword.length >= 10,
                    onClick = {
                        val value = tempPassword
                        tempPassword = ""
                        onSubmit(value)
                    },
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.action_confirm))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun DiscountLimitSheet(
    user: UserAdminDto,
    isSubmitting: Boolean,
    error: ApiError?,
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
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(R.string.admin_discount_limit_title, user.displayName),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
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
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = amountText,
                    onValueChange = { amountText = it },
                    label = { Text(stringResource(R.string.admin_max_discount_amount_label)) },
                    isError = amtInvalid,
                    singleLine = true,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(enabled = !isSubmitting, onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    enabled = !isSubmitting && !pctInvalid && !amtInvalid,
                    onClick = { onSubmit(parsedPct, parsedAmt) },
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.action_save))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun RoleEditorSheet(
    existing: RoleAdminDto?,
    isSubmitting: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String, List<String>) -> Unit,
) {
    var name by remember(existing) { mutableStateOf(existing?.name.orEmpty()) }
    val selectedPerms = remember(existing) {
        mutableStateListOf<String>().apply { addAll(existing?.permissions.orEmpty()) }
    }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(if (existing == null) R.string.admin_add_role else R.string.admin_edit_role),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Admin / Role Editor")
                }
                OutlinedTextField(
                    value = name,
                    onValueChange = { name = it },
                    label = { Text(stringResource(R.string.admin_role_name_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
                    modifier = Modifier.fillMaxWidth(),
                )
                Text(stringResource(R.string.admin_role_permissions_label), style = MaterialTheme.typography.labelMedium)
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
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(enabled = !isSubmitting, onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    enabled = !isSubmitting && name.isNotBlank(),
                    onClick = { onSubmit(name, selectedPerms.toList()) },
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.action_save))
                }
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun LocationTypeEditorSheet(
    existing: LocationTypeAdminDto?,
    isSubmitting: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSubmit: (String, String, Boolean, Boolean, Boolean) -> Unit,
) {
    var code by remember(existing) { mutableStateOf(existing?.code.orEmpty()) }
    var name by remember(existing) { mutableStateOf(existing?.name.orEmpty()) }
    var holdsInventory by remember(existing) { mutableStateOf(existing?.holdsInventory ?: true) }
    var maintainsCash by remember(existing) { mutableStateOf(existing?.maintainsCashBalance ?: false) }
    var isActive by remember(existing) { mutableStateOf(existing?.isActive ?: true) }
    val sheetState = rememberGuardedModalSheetState(isBusy = isSubmitting)

    ModalBottomSheet(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        sheetState = sheetState,
        shape = MuhaasibShapeTokens.BottomSheet,
        containerColor = MaterialTheme.colorScheme.surfaceContainerLow,
        contentWindowInsets = { MuhaasibSheetDefaults.windowInsets() },
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 20.dp)
                .padding(bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                text = stringResource(if (existing == null) R.string.admin_add_location_type else R.string.admin_edit_location_type),
                style = MaterialTheme.typography.titleLarge,
                fontWeight = FontWeight.Bold,
            )
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f, fill = false)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(error = error, onDismiss = onDismissError, screenContext = "Admin / Location Type")
                }
                if (existing == null) {
                    OutlinedTextField(
                        value = code,
                        onValueChange = { code = it },
                        label = { Text(stringResource(R.string.admin_lt_code_label)) },
                        singleLine = true,
                        shape = MaterialTheme.shapes.medium,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
                OutlinedTextField(
                    value = name,
                    onValueChange = { name = it },
                    label = { Text(stringResource(R.string.admin_lt_name_label)) },
                    singleLine = true,
                    shape = MaterialTheme.shapes.medium,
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
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End),
            ) {
                TextButton(enabled = !isSubmitting, onClick = onDismiss) { Text(stringResource(R.string.action_cancel)) }
                Button(
                    enabled = !isSubmitting &&
                        name.isNotBlank() &&
                        (existing != null || code.isNotBlank()) &&
                        (holdsInventory || maintainsCash),
                    onClick = { onSubmit(code, name, maintainsCash, holdsInventory, isActive) },
                    shape = MuhaasibShapeTokens.Pill,
                    modifier = Modifier.heightIn(min = 48.dp),
                ) {
                    Text(stringResource(R.string.action_save))
                }
            }
        }
    }
}
