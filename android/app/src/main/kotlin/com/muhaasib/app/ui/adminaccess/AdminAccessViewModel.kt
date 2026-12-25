package com.muhaasib.app.ui.adminaccess

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.AdminAccessRepository
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.LocationTypeAdminDto
import com.muhaasib.app.data.repository.RoleAdminDto
import com.muhaasib.app.data.repository.UserAdminDto
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.math.BigDecimal
import javax.inject.Inject

enum class AdminAccessTab {
    USERS,
    ROLES,
    LOCATION_TYPES,
}

sealed interface AdminAccessEvent {
    data object UserCreated : AdminAccessEvent
    data object RoleAssigned : AdminAccessEvent
    data object BranchAssigned : AdminAccessEvent
    data object UserDeactivated : AdminAccessEvent
    data object PasswordReset : AdminAccessEvent
    data object DiscountLimitUpdated : AdminAccessEvent
    data object RoleCreated : AdminAccessEvent
    data object RoleUpdated : AdminAccessEvent
    data object LocationTypeCreated : AdminAccessEvent
    data object LocationTypeUpdated : AdminAccessEvent
}

data class AdminAccessUiState(
    val isOwner: Boolean = false,
    val selectedTab: AdminAccessTab = AdminAccessTab.USERS,
    val isLoadingUsers: Boolean = false,
    val isLoadingRoles: Boolean = false,
    val isLoadingLocationTypes: Boolean = false,
    val isSubmitting: Boolean = false,
    val includeInactiveLocationTypes: Boolean = false,
    val users: List<UserAdminDto> = emptyList(),
    val roles: List<RoleAdminDto> = emptyList(),
    val locationTypes: List<LocationTypeAdminDto> = emptyList(),
    val branches: List<BranchEntity> = emptyList(),
    val usersError: ApiError? = null,
    val rolesError: ApiError? = null,
    val locationTypesError: ApiError? = null,
    val actionError: ApiError? = null,
)

@HiltViewModel
class AdminAccessViewModel @Inject constructor(
    private val adminRepo: AdminAccessRepository,
    private val authRepo: AuthRepository,
) : ViewModel() {

    private val _uiState = MutableStateFlow(AdminAccessUiState())
    val uiState: StateFlow<AdminAccessUiState> = _uiState.asStateFlow()

    private val _events = Channel<AdminAccessEvent>(Channel.BUFFERED)
    val events: Flow<AdminAccessEvent> = _events.receiveAsFlow()

    private var usersReqSeq: Long = 0L
    private var rolesReqSeq: Long = 0L
    private var locationTypesReqSeq: Long = 0L

    init {
        val session = authRepo.sessionSnapshotWithGeneration().second
        val isOwner = session?.isOwner == true
        _uiState.update { it.copy(isOwner = isOwner) }
        if (isOwner) {
            viewModelScope.launch {
                authRepo.observeBranches().collect { branchList ->
                    _uiState.update { it.copy(branches = branchList) }
                }
            }
            refreshAll()
        }
    }

    fun selectTab(tab: AdminAccessTab) {
        _uiState.update { it.copy(selectedTab = tab, actionError = null) }
    }

    fun refreshAll() {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true) {
            _uiState.update { it.copy(isOwner = false) }
            return
        }
        loadUsers(gen)
        loadRoles(gen)
        loadLocationTypes(gen)
    }

    fun refreshActiveTab() {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true) return
        when (_uiState.value.selectedTab) {
            AdminAccessTab.USERS -> {
                loadUsers(gen)
                loadRoles(gen)
            }
            AdminAccessTab.ROLES -> loadRoles(gen)
            AdminAccessTab.LOCATION_TYPES -> loadLocationTypes(gen)
        }
    }

    fun setIncludeInactiveLocationTypes(include: Boolean) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true) return
        _uiState.update { it.copy(includeInactiveLocationTypes = include) }
        loadLocationTypes(gen, includeInactive = include)
    }

    private fun loadUsers(expectedGen: Long) {
        val reqId = ++usersReqSeq
        _uiState.update { it.copy(isLoadingUsers = true, usersError = null) }
        viewModelScope.launch {
            when (val res = adminRepo.listUsers(expectedGeneration = expectedGen)) {
                is AppResult.Success -> if (isCurrentSession(expectedGen) && reqId == usersReqSeq) {
                    _uiState.update { it.copy(isLoadingUsers = false, users = res.value, usersError = null) }
                }
                is AppResult.Failure -> if (isCurrentSession(expectedGen) && reqId == usersReqSeq) {
                    _uiState.update { it.copy(isLoadingUsers = false, usersError = res.error) }
                }
            }
        }
    }

    private fun loadRoles(expectedGen: Long) {
        val reqId = ++rolesReqSeq
        _uiState.update { it.copy(isLoadingRoles = true, rolesError = null) }
        viewModelScope.launch {
            when (val res = adminRepo.listRoles(expectedGeneration = expectedGen)) {
                is AppResult.Success -> if (isCurrentSession(expectedGen) && reqId == rolesReqSeq) {
                    _uiState.update { it.copy(isLoadingRoles = false, roles = res.value, rolesError = null) }
                }
                is AppResult.Failure -> if (isCurrentSession(expectedGen) && reqId == rolesReqSeq) {
                    _uiState.update { it.copy(isLoadingRoles = false, rolesError = res.error) }
                }
            }
        }
    }

    private fun loadLocationTypes(
        expectedGen: Long,
        includeInactive: Boolean = _uiState.value.includeInactiveLocationTypes,
    ) {
        val reqId = ++locationTypesReqSeq
        _uiState.update { it.copy(isLoadingLocationTypes = true, locationTypesError = null) }
        viewModelScope.launch {
            when (
                val res = adminRepo.listLocationTypes(
                    includeInactive = includeInactive,
                    expectedGeneration = expectedGen,
                )
            ) {
                is AppResult.Success -> if (isCurrentSession(expectedGen) && reqId == locationTypesReqSeq) {
                    _uiState.update {
                        it.copy(isLoadingLocationTypes = false, locationTypes = res.value, locationTypesError = null)
                    }
                }
                is AppResult.Failure -> if (isCurrentSession(expectedGen) && reqId == locationTypesReqSeq) {
                    _uiState.update { it.copy(isLoadingLocationTypes = false, locationTypesError = res.error) }
                }
            }
        }
    }

    fun createUser(
        email: String,
        displayName: String,
        password: String,
        initialRoleId: String?,
        initialBranchId: String?,
        onSuccess: () -> Unit = {},
    ) {
        runOwnerMutation(
            onSuccessEvent = AdminAccessEvent.UserCreated,
            reload = { gen -> loadUsers(gen) },
            onSuccess = onSuccess,
        ) { gen ->
            adminRepo.createUser(email, displayName, password, initialRoleId, initialBranchId, gen)
        }
    }

    fun assignRole(userId: String, roleId: String, branchId: String?, onSuccess: () -> Unit = {}) {
        val role = _uiState.value.roles.firstOrNull { it.id == roleId }
        if (role?.isOwner == true && !branchId.isNullOrBlank()) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "owner_role_tenant_wide_only",
                        message = "An Owner role assignment must be tenant-wide (no specific branch).",
                    ),
                )
            }
            return
        }
        runOwnerMutation(
            onSuccessEvent = AdminAccessEvent.RoleAssigned,
            reload = { gen -> loadUsers(gen) },
            onSuccess = onSuccess,
        ) { gen ->
            adminRepo.assignRole(userId, roleId, branchId, gen)
        }
    }

    fun assignBranch(userId: String, branchId: String, isDefault: Boolean, onSuccess: () -> Unit = {}) {
        runOwnerMutation(
            onSuccessEvent = AdminAccessEvent.BranchAssigned,
            reload = { gen -> loadUsers(gen) },
            onSuccess = onSuccess,
        ) { gen ->
            adminRepo.assignBranch(userId, branchId, isDefault, gen)
        }
    }

    fun deactivateUser(userId: String, onSuccess: () -> Unit = {}) {
        runOwnerMutation(
            onSuccessEvent = AdminAccessEvent.UserDeactivated,
            reload = { gen -> loadUsers(gen) },
            onSuccess = onSuccess,
        ) { gen ->
            adminRepo.deactivateUser(userId, gen)
        }
    }

    fun resetUserPassword(userId: String, newTemporaryPassword: String, onSuccess: () -> Unit = {}) {
        runOwnerMutation(
            onSuccessEvent = AdminAccessEvent.PasswordReset,
            reload = { gen -> loadUsers(gen) },
            onSuccess = onSuccess,
        ) { gen ->
            adminRepo.resetUserPassword(userId, newTemporaryPassword, gen)
        }
    }

    fun setDiscountLimit(
        userId: String,
        maxDiscountPercent: BigDecimal?,
        maxDiscountAmount: BigDecimal?,
        onSuccess: () -> Unit = {},
    ) {
        runOwnerMutation(
            onSuccessEvent = AdminAccessEvent.DiscountLimitUpdated,
            reload = { gen -> loadUsers(gen) },
            onSuccess = onSuccess,
        ) { gen ->
            adminRepo.setUserDiscountLimit(userId, maxDiscountPercent, maxDiscountAmount, gen)
        }
    }

    fun createRole(name: String, permissionCodes: List<String>, onSuccess: () -> Unit = {}) {
        runOwnerMutation(
            onSuccessEvent = AdminAccessEvent.RoleCreated,
            reload = { gen -> loadRoles(gen) },
            onSuccess = onSuccess,
        ) { gen ->
            adminRepo.createRole(name, permissionCodes, gen)
        }
    }

    fun updateRole(roleId: String, name: String, permissionCodes: List<String>, onSuccess: () -> Unit = {}) {
        val target = _uiState.value.roles.firstOrNull { it.id == roleId }
        if (target?.isOwner == true) {
            _uiState.update {
                it.copy(
                    actionError = ApiError(
                        code = "owner_role_immutable",
                        message = "The Owner role has fixed full permissions and cannot be modified.",
                    ),
                )
            }
            return
        }
        runOwnerMutation(
            onSuccessEvent = AdminAccessEvent.RoleUpdated,
            reload = { gen ->
                loadRoles(gen)
                loadUsers(gen)
            },
            onSuccess = onSuccess,
        ) { gen ->
            adminRepo.updateRole(roleId, name, permissionCodes, gen)
        }
    }

    fun createLocationType(
        code: String,
        name: String,
        maintainsCashBalance: Boolean,
        holdsInventory: Boolean,
        onSuccess: () -> Unit = {},
    ) {
        runOwnerMutation(
            onSuccessEvent = AdminAccessEvent.LocationTypeCreated,
            reload = { gen -> loadLocationTypes(gen) },
            onSuccess = onSuccess,
        ) { gen ->
            adminRepo.createLocationType(code, name, maintainsCashBalance, holdsInventory, gen)
        }
    }

    fun updateLocationType(
        id: String,
        name: String,
        maintainsCashBalance: Boolean,
        holdsInventory: Boolean,
        isActive: Boolean,
        onSuccess: () -> Unit = {},
    ) {
        runOwnerMutation(
            onSuccessEvent = AdminAccessEvent.LocationTypeUpdated,
            reload = { gen -> loadLocationTypes(gen) },
            onSuccess = onSuccess,
        ) { gen ->
            adminRepo.updateLocationType(id, name, maintainsCashBalance, holdsInventory, isActive, gen)
        }
    }

    fun dismissUsersError() = _uiState.update { it.copy(usersError = null) }
    fun dismissRolesError() = _uiState.update { it.copy(rolesError = null) }
    fun dismissLocationTypesError() = _uiState.update { it.copy(locationTypesError = null) }
    fun dismissActionError() = _uiState.update { it.copy(actionError = null) }

    private fun runOwnerMutation(
        onSuccessEvent: AdminAccessEvent,
        reload: (Long) -> Unit,
        onSuccess: () -> Unit,
        action: suspend (Long) -> AppResult<*>,
    ) {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        if (session?.isOwner != true || _uiState.value.isSubmitting) return
        _uiState.update { it.copy(isSubmitting = true, actionError = null) }
        viewModelScope.launch {
            when (val res = action(gen)) {
                is AppResult.Success -> if (isCurrentSession(gen)) {
                    _uiState.update { it.copy(isSubmitting = false, actionError = null) }
                    _events.trySend(onSuccessEvent)
                    onSuccess()
                    reload(gen)
                }
                is AppResult.Failure -> if (isCurrentSession(gen)) {
                    _uiState.update { it.copy(isSubmitting = false, actionError = res.error) }
                }
            }
        }
    }

    private fun isCurrentSession(expectedGen: Long): Boolean {
        val (gen, session) = authRepo.sessionSnapshotWithGeneration()
        return gen == expectedGen && session?.isOwner == true
    }
}
