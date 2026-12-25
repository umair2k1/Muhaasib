package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.AssignBranchBody
import com.muhaasib.app.api.generated.models.AssignRoleBody
import com.muhaasib.app.api.generated.models.CreateLocationTypeCommand
import com.muhaasib.app.api.generated.models.CreateRoleCommand
import com.muhaasib.app.api.generated.models.CreateUserCommand
import com.muhaasib.app.api.generated.models.ResetPasswordBody
import com.muhaasib.app.api.generated.models.SetDiscountLimitBody
import com.muhaasib.app.api.generated.models.UpdateLocationTypeBody
import com.muhaasib.app.api.generated.models.UpdateRoleBody
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.core.network.safeJsonResponseCall
import com.muhaasib.app.core.network.safeVoidApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.Contextual
import kotlinx.serialization.Serializable
import kotlinx.serialization.builtins.ListSerializer
import java.math.BigDecimal
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Canonical permission codes aligned with `Muhaasib.Domain.Identity.PermissionCatalog`.
 */
object PermissionCatalogCodes {
    val all: List<String> = listOf(
        "pos:checkout",
        "sales:discount:apply",
        "sales:wholesale:apply",
        "sales:void",
        "sales:refund",
        "sales:credit:override",
        "sales:read:any-branch",
        "inventory:cost:view",
        "reports:profit:view",
        "inventory:manage",
        "purchases:manage",
        "inventory:adjustments",
        "expenses:manage",
        "liabilities:manage",
        "wasooli:manage",
        "wasooli:collect",
        "settings:manage",
        "users:manage",
        "branches:manage",
    )
}

@Serializable
data class AdminCreatedIdDto(
    val id: String = "",
)

@Serializable
data class UserRoleAssignmentDto(
    val roleId: String = "",
    val roleName: String = "",
    val branchId: String? = null,
)

@Serializable
data class UserBranchAssignmentDto(
    val branchId: String = "",
    val branchName: String = "",
    val branchCode: String = "",
    val isDefault: Boolean = false,
)

@Serializable
data class UserAdminDto(
    val id: String = "",
    val email: String = "",
    val displayName: String = "",
    val isActive: Boolean = true,
    val tokenVersion: Int = 1,
    val roles: List<UserRoleAssignmentDto> = emptyList(),
    val branches: List<UserBranchAssignmentDto> = emptyList(),
    val isOwner: Boolean = false,
    @Contextual val maxDiscountPercent: BigDecimal? = null,
    @Contextual val maxDiscountAmount: BigDecimal? = null,
)

@Serializable
data class RoleAdminDto(
    val id: String = "",
    val name: String = "",
    val permissions: List<String> = emptyList(),
    val isOwner: Boolean = false,
)

@Serializable
data class LocationTypeAdminDto(
    val id: String = "",
    val code: String = "",
    val name: String = "",
    val maintainsCashBalance: Boolean = false,
    val holdsInventory: Boolean = false,
    val isBuiltIn: Boolean = false,
    val isActive: Boolean = true,
)

object AdminAccessValidation {
    private val LOCATION_CODE_REGEX = Regex("^[A-Za-z][A-Za-z0-9_-]{1,49}$")
    private val EMAIL_REGEX = Regex("^[^@\\s]+@[^@\\s]+\\.[^@\\s]+$")
    val MAX_DISCOUNT_AMOUNT: BigDecimal = BigDecimal("9999999999999999.99")
    val MAX_DISCOUNT_PERCENT: BigDecimal = BigDecimal("100")

    fun isValidEmail(email: String): Boolean = EMAIL_REGEX.matches(email.trim())
    fun isValidLocationCode(code: String): Boolean = LOCATION_CODE_REGEX.matches(code.trim())

    fun validateAdminResetPassword(password: String): String? {
        if (password.length < 10) return "Temporary password must be at least 10 characters."
        if (!password.any { it.isLetter() }) return "Password must contain at least one letter."
        if (!password.any { it.isDigit() }) return "Password must contain at least one digit."
        return null
    }

    fun hasAtMostTwoDecimals(value: BigDecimal): Boolean =
        value.stripTrailingZeros().scale() <= 2
}

@Singleton
class AdminAccessRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    private val usersListSerializer = ListSerializer(UserAdminDto.serializer())
    private val rolesListSerializer = ListSerializer(RoleAdminDto.serializer())
    private val locationTypesListSerializer = ListSerializer(LocationTypeAdminDto.serializer())

    suspend fun listUsers(expectedGeneration: Long? = null): AppResult<List<UserAdminDto>> =
        withContext(ioDispatcher) {
            safeJsonResponseCall(
                call = { apiProvider.usersApi(expectedGeneration = expectedGeneration).usersList() },
                decode = { raw -> MuhaasibJson.instance.decodeFromString(usersListSerializer, raw) },
            )
        }

    suspend fun createUser(
        email: String,
        displayName: String,
        password: String,
        initialRoleId: String? = null,
        initialBranchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<String> = withContext(ioDispatcher) {
        val cleanEmail = email.trim()
        val cleanName = displayName.trim()
        if (!AdminAccessValidation.isValidEmail(cleanEmail)) {
            return@withContext AppResult.Failure(ApiError("invalid_email", "Enter a valid email address."))
        }
        if (cleanName.isEmpty() || cleanName.length > 100) {
            return@withContext AppResult.Failure(ApiError("invalid_display_name", "Display name must be 1–100 characters."))
        }
        if (password.length < 8) {
            return@withContext AppResult.Failure(ApiError("invalid_password", "Password must be at least 8 characters."))
        }
        val cleanRoleId = initialRoleId?.trim()?.takeIf { it.isNotEmpty() }
        val cleanBranchId = initialBranchId?.trim()?.takeIf { it.isNotEmpty() }
        if (cleanBranchId != null && cleanRoleId == null) {
            return@withContext AppResult.Failure(
                ApiError("initial_role_required", "Select an initial role when assigning an initial branch."),
            )
        }
        safeJsonResponseCall(
            call = {
                apiProvider.usersApi(expectedGeneration = expectedGeneration).usersCreate(
                    CreateUserCommand(
                        email = cleanEmail,
                        displayName = cleanName,
                        password = password,
                        initialRoleId = cleanRoleId,
                        initialBranchId = cleanBranchId,
                    ),
                )
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(AdminCreatedIdDto.serializer(), raw).id },
        )
    }

    suspend fun assignRole(
        userId: String,
        roleId: String,
        branchId: String?,
        expectedGeneration: Long? = null,
    ): AppResult<Unit> = withContext(ioDispatcher) {
        safeVoidApiCall {
            apiProvider.usersApi(expectedGeneration = expectedGeneration).usersAssignRole(
                id = userId,
                assignRoleBody = AssignRoleBody(
                    roleId = roleId.trim(),
                    branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                ),
            )
        }
    }

    suspend fun assignBranch(
        userId: String,
        branchId: String,
        isDefault: Boolean,
        expectedGeneration: Long? = null,
    ): AppResult<Unit> = withContext(ioDispatcher) {
        safeVoidApiCall {
            apiProvider.usersApi(expectedGeneration = expectedGeneration).usersAssignBranch(
                id = userId,
                assignBranchBody = AssignBranchBody(
                    branchId = branchId.trim(),
                    isDefault = isDefault,
                ),
            )
        }
    }

    suspend fun deactivateUser(
        userId: String,
        expectedGeneration: Long? = null,
    ): AppResult<Unit> = withContext(ioDispatcher) {
        safeVoidApiCall {
            apiProvider.usersApi(expectedGeneration = expectedGeneration).usersDeactivate(id = userId)
        }
    }

    suspend fun resetUserPassword(
        userId: String,
        newTemporaryPassword: String,
        expectedGeneration: Long? = null,
    ): AppResult<Unit> = withContext(ioDispatcher) {
        AdminAccessValidation.validateAdminResetPassword(newTemporaryPassword)?.let { msg ->
            return@withContext AppResult.Failure(ApiError("invalid_password", msg))
        }
        safeVoidApiCall {
            apiProvider.usersApi(expectedGeneration = expectedGeneration).usersResetPassword(
                id = userId,
                resetPasswordBody = ResetPasswordBody(newTemporaryPassword = newTemporaryPassword),
            )
        }
    }

    suspend fun setUserDiscountLimit(
        userId: String,
        maxDiscountPercent: BigDecimal?,
        maxDiscountAmount: BigDecimal?,
        expectedGeneration: Long? = null,
    ): AppResult<Unit> = withContext(ioDispatcher) {
        if (maxDiscountPercent != null) {
            if (maxDiscountPercent < BigDecimal.ZERO ||
                maxDiscountPercent > AdminAccessValidation.MAX_DISCOUNT_PERCENT ||
                !AdminAccessValidation.hasAtMostTwoDecimals(maxDiscountPercent)
            ) {
                return@withContext AppResult.Failure(
                    ApiError("invalid_discount_percent", "Max discount percent must be between 0 and 100 with at most 2 decimals."),
                )
            }
        }
        if (maxDiscountAmount != null) {
            if (maxDiscountAmount < BigDecimal.ZERO ||
                maxDiscountAmount > AdminAccessValidation.MAX_DISCOUNT_AMOUNT ||
                !AdminAccessValidation.hasAtMostTwoDecimals(maxDiscountAmount)
            ) {
                return@withContext AppResult.Failure(
                    ApiError("invalid_discount_amount", "Max discount amount must be non-negative with at most 2 decimals."),
                )
            }
        }
        safeVoidApiCall {
            apiProvider.usersApi(expectedGeneration = expectedGeneration).usersSetDiscountLimit(
                id = userId,
                setDiscountLimitBody = SetDiscountLimitBody(
                    maxDiscountPercent = maxDiscountPercent,
                    maxDiscountAmount = maxDiscountAmount,
                ),
            )
        }
    }

    suspend fun listRoles(expectedGeneration: Long? = null): AppResult<List<RoleAdminDto>> =
        withContext(ioDispatcher) {
            safeJsonResponseCall(
                call = { apiProvider.rolesApi(expectedGeneration = expectedGeneration).rolesList() },
                decode = { raw -> MuhaasibJson.instance.decodeFromString(rolesListSerializer, raw) },
            )
        }

    suspend fun createRole(
        name: String,
        permissionCodes: List<String>,
        expectedGeneration: Long? = null,
    ): AppResult<String> = withContext(ioDispatcher) {
        val cleanName = name.trim()
        if (cleanName.isEmpty() || cleanName.length > 100) {
            return@withContext AppResult.Failure(ApiError("invalid_role_name", "Role name must be 1–100 characters."))
        }
        if (cleanName.equals("Owner", ignoreCase = true)) {
            return@withContext AppResult.Failure(ApiError("owner_role_immutable", "Cannot create an additional 'Owner' role."))
        }
        safeJsonResponseCall(
            call = {
                apiProvider.rolesApi(expectedGeneration = expectedGeneration).rolesCreate(
                    CreateRoleCommand(
                        name = cleanName,
                        permissionCodes = permissionCodes.distinct(),
                    ),
                )
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(AdminCreatedIdDto.serializer(), raw).id },
        )
    }

    suspend fun updateRole(
        roleId: String,
        name: String,
        permissionCodes: List<String>,
        expectedGeneration: Long? = null,
    ): AppResult<Unit> = withContext(ioDispatcher) {
        val cleanName = name.trim()
        if (cleanName.isEmpty() || cleanName.length > 100) {
            return@withContext AppResult.Failure(ApiError("invalid_role_name", "Role name must be 1–100 characters."))
        }
        if (cleanName.equals("Owner", ignoreCase = true)) {
            return@withContext AppResult.Failure(ApiError("owner_role_immutable", "Cannot rename a role to 'Owner'."))
        }
        safeVoidApiCall {
            apiProvider.rolesApi(expectedGeneration = expectedGeneration).rolesUpdate(
                id = roleId,
                updateRoleBody = UpdateRoleBody(
                    name = cleanName,
                    permissionCodes = permissionCodes.distinct(),
                ),
            )
        }
    }

    suspend fun listLocationTypes(
        includeInactive: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<List<LocationTypeAdminDto>> = withContext(ioDispatcher) {
        safeJsonResponseCall(
            call = {
                apiProvider.locationTypesApi(expectedGeneration = expectedGeneration)
                    .locationTypesList(includeInactive = includeInactive)
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(locationTypesListSerializer, raw) },
        )
    }

    suspend fun createLocationType(
        code: String,
        name: String,
        maintainsCashBalance: Boolean,
        holdsInventory: Boolean,
        expectedGeneration: Long? = null,
    ): AppResult<String> = withContext(ioDispatcher) {
        val cleanCode = code.trim()
        val cleanName = name.trim()
        if (!AdminAccessValidation.isValidLocationCode(cleanCode)) {
            return@withContext AppResult.Failure(
                ApiError("invalid_location_code", "Code must be 2–50 letters, digits, hyphens, or underscores starting with a letter."),
            )
        }
        if (cleanName.isEmpty() || cleanName.length > 100) {
            return@withContext AppResult.Failure(ApiError("invalid_location_name", "Name must be 1–100 characters."))
        }
        if (!holdsInventory && !maintainsCashBalance) {
            return@withContext AppResult.Failure(
                ApiError("invalid_location_capabilities", "Location type must hold inventory or maintain a cash balance."),
            )
        }
        when (
            val res = safeApiCall {
                apiProvider.locationTypesApi(expectedGeneration = expectedGeneration).locationTypesCreate(
                    CreateLocationTypeCommand(
                        code = cleanCode,
                        name = cleanName,
                        maintainsCashBalance = maintainsCashBalance,
                        holdsInventory = holdsInventory,
                    ),
                )
            }
        ) {
            is AppResult.Success -> AppResult.Success(res.value.id.orEmpty())
            is AppResult.Failure -> res
        }
    }

    suspend fun updateLocationType(
        id: String,
        name: String,
        maintainsCashBalance: Boolean,
        holdsInventory: Boolean,
        isActive: Boolean,
        expectedGeneration: Long? = null,
    ): AppResult<Unit> = withContext(ioDispatcher) {
        val cleanName = name.trim()
        if (cleanName.isEmpty() || cleanName.length > 100) {
            return@withContext AppResult.Failure(ApiError("invalid_location_name", "Name must be 1–100 characters."))
        }
        if (!holdsInventory && !maintainsCashBalance) {
            return@withContext AppResult.Failure(
                ApiError("invalid_location_capabilities", "Location type must hold inventory or maintain a cash balance."),
            )
        }
        safeVoidApiCall {
            apiProvider.locationTypesApi(expectedGeneration = expectedGeneration).locationTypesUpdate(
                id = id,
                updateLocationTypeBody = UpdateLocationTypeBody(
                    name = cleanName,
                    maintainsCashBalance = maintainsCashBalance,
                    holdsInventory = holdsInventory,
                    isActive = isActive,
                ),
            )
        }
    }
}
