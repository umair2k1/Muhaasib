package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.BranchDto
import com.muhaasib.app.api.generated.models.CreateBranchCommand
import com.muhaasib.app.api.generated.models.UpdateBranchBody
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.ShopProfilePayload
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import javax.inject.Inject
import javax.inject.Singleton

@Singleton
class BusinessSettingsRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    private val authRepository: AuthRepository,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    suspend fun getShopProfile(): AppResult<ShopProfilePayload> = withContext(ioDispatcher) {
        when (val res = safeApiCall { apiProvider.shopSettingsApi().getShopProfile() }) {
            is AppResult.Success -> res
            is AppResult.Failure -> {
                if (res.error.httpStatus == 404 || res.error.code == "not_found") {
                    when (val pub = safeApiCall { apiProvider.manifestApi().manifestGetPublicProfile() }) {
                        is AppResult.Success -> AppResult.Success(
                            ShopProfilePayload(shopName = pub.value.name.orEmpty()),
                        )
                        is AppResult.Failure -> AppResult.Success(ShopProfilePayload())
                    }
                } else {
                    res
                }
            }
        }
    }

    suspend fun updateShopProfile(payload: ShopProfilePayload): AppResult<Unit> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.shopSettingsApi().patchShopProfile(body = payload) }
    }

    suspend fun listAllBranches(): AppResult<List<BranchDto>> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.branchesApi().branchesList() }
    }

    suspend fun createBranch(
        code: String,
        name: String,
        address: String?,
        phone: String?,
        email: String?,
        gstin: String?,
        locationType: String,
    ): AppResult<String> = withContext(ioDispatcher) {
        val created = safeApiCall {
            apiProvider.branchesApi().branchesCreate(
                CreateBranchCommand(
                    code = code.trim().uppercase(),
                    name = name.trim(),
                    address = address?.trim()?.ifEmpty { null },
                    phone = phone?.trim()?.ifEmpty { null },
                    email = email?.trim()?.ifEmpty { null },
                    gstin = gstin?.trim()?.ifEmpty { null },
                    locationType = locationType,
                ),
            )
        }
        when (created) {
            is AppResult.Failure -> created
            is AppResult.Success -> {
                authRepository.syncBranches()
                val id = created.value.id.orEmpty()
                AppResult.Success(id)
            }
        }
    }

    suspend fun updateBranch(
        id: String,
        name: String,
        address: String?,
        phone: String?,
        email: String?,
        gstin: String?,
        isActive: Boolean,
        locationType: String,
    ): AppResult<Unit> = withContext(ioDispatcher) {
        val res = safeApiCall {
            apiProvider.branchesApi().branchesUpdate(
                id = id,
                updateBranchBody = UpdateBranchBody(
                    name = name.trim(),
                    address = address?.trim()?.ifEmpty { null },
                    phone = phone?.trim()?.ifEmpty { null },
                    email = email?.trim()?.ifEmpty { null },
                    gstin = gstin?.trim()?.ifEmpty { null },
                    isActive = isActive,
                    locationType = locationType,
                ),
            )
        }
        if (res is AppResult.Success) {
            authRepository.syncBranches()
        }
        res
    }
}
