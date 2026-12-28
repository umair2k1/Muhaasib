package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.BranchDto
import com.muhaasib.app.api.generated.models.CreateBranchCommand
import com.muhaasib.app.api.generated.models.UpdateBranchBody
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ApiProblemParser
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.BarcodeSettingsPayload
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.core.network.ShopProfilePayload
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.core.network.safeVoidApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.util.Locale
import javax.inject.Inject
import javax.inject.Singleton

@Singleton
class BusinessSettingsRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    private val authRepository: AuthRepository,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    suspend fun getShopProfile(): AppResult<ShopProfilePayload> = withContext(ioDispatcher) {
        val response = try {
            apiProvider.settingsApi().settingsGetSetting(key = SHOP_PROFILE_KEY)
        } catch (c: CancellationException) {
            throw c
        } catch (t: Throwable) {
            return@withContext AppResult.Failure(ApiProblemParser.fromException(t))
        }

        if (response.isSuccessful) {
            if (response.code() == 204) {
                return@withContext AppResult.Success(ShopProfilePayload())
            }
            val raw = response.body()?.use { it.string() }.orEmpty()
            if (raw.isBlank()) {
                return@withContext AppResult.Success(ShopProfilePayload())
            }
            return@withContext runCatching {
                MuhaasibJson.instance.decodeFromString(ShopProfilePayload.serializer(), raw)
            }.fold(
                onSuccess = { AppResult.Success(it) },
                onFailure = { ex ->
                    val rawReq = response.raw().request
                    AppResult.Failure(
                        ApiError(
                            code = "invalid_response",
                            message = "Unable to parse shop profile response.",
                            httpStatus = response.code(),
                            correlationId = response.headers()["X-Correlation-ID"],
                            traceId = response.headers()["X-Trace-ID"] ?: response.headers()["traceparent"],
                            requestMethod = rawReq.method,
                            requestPath = rawReq.url.encodedPath,
                            exceptionSummary = ex.message,
                            occurredAtUtc = java.time.Instant.now().toString(),
                        ),
                    )
                },
            )
        }

        if (response.code() == 404) {
            return@withContext fallbackPublicProfile()
        }

        val rawReq = response.raw().request
        val rawError = response.errorBody()?.string()
        val parsed = ApiProblemParser.parseHttpError(
            statusCode = response.code(),
            rawBody = rawError,
            correlationIdHeader = response.headers()["X-Correlation-ID"],
            traceIdHeader = response.headers()["X-Trace-ID"] ?: response.headers()["traceparent"],
            requestMethod = rawReq.method,
            requestPath = rawReq.url.encodedPath,
        )
        if (parsed.code == "not_found") {
            fallbackPublicProfile()
        } else {
            AppResult.Failure(parsed)
        }
    }

    private suspend fun fallbackPublicProfile(): AppResult<ShopProfilePayload> =
        when (val pub = safeApiCall { apiProvider.manifestApi().manifestGetPublicProfile() }) {
            is AppResult.Success -> AppResult.Success(
                ShopProfilePayload(shopName = pub.value.name.orEmpty()),
            )
            is AppResult.Failure -> AppResult.Success(ShopProfilePayload())
        }

    suspend fun updateShopProfile(payload: ShopProfilePayload): AppResult<Unit> = withContext(ioDispatcher) {
        val body = MuhaasibJson.instance.encodeToJsonElement(ShopProfilePayload.serializer(), payload)
        safeVoidApiCall {
            apiProvider.settingsApi().settingsPatchSetting(
                key = SHOP_PROFILE_KEY,
                body = body,
            )
        }
    }

    suspend fun getBarcodeSettings(): AppResult<BarcodeSettingsPayload> = withContext(ioDispatcher) {
        val response = try {
            apiProvider.settingsApi().settingsGetSetting(key = BARCODE_SETTINGS_KEY)
        } catch (c: CancellationException) {
            throw c
        } catch (t: Throwable) {
            return@withContext AppResult.Failure(ApiProblemParser.fromException(t))
        }

        if (response.isSuccessful) {
            if (response.code() == 204) {
                return@withContext AppResult.Success(BarcodeSettingsPayload())
            }
            val raw = response.body()?.use { it.string() }.orEmpty()
            if (raw.isBlank()) {
                return@withContext AppResult.Success(BarcodeSettingsPayload())
            }
            return@withContext runCatching {
                MuhaasibJson.instance.decodeFromString(BarcodeSettingsPayload.serializer(), raw)
            }.fold(
                onSuccess = { AppResult.Success(it) },
                onFailure = { ex ->
                    val rawReq = response.raw().request
                    AppResult.Failure(
                        ApiError(
                            code = "invalid_response",
                            message = "Unable to parse barcode settings response.",
                            httpStatus = response.code(),
                            correlationId = response.headers()["X-Correlation-ID"],
                            traceId = response.headers()["X-Trace-ID"] ?: response.headers()["traceparent"],
                            requestMethod = rawReq.method,
                            requestPath = rawReq.url.encodedPath,
                            exceptionSummary = ex.message,
                            occurredAtUtc = java.time.Instant.now().toString(),
                        ),
                    )
                },
            )
        }

        if (response.code() == 404) {
            return@withContext AppResult.Success(BarcodeSettingsPayload())
        }

        val rawReq = response.raw().request
        val parsed = ApiProblemParser.parseHttpError(
            statusCode = response.code(),
            rawBody = response.errorBody()?.string(),
            correlationIdHeader = response.headers()["X-Correlation-ID"],
            traceIdHeader = response.headers()["X-Trace-ID"] ?: response.headers()["traceparent"],
            requestMethod = rawReq.method,
            requestPath = rawReq.url.encodedPath,
        )
        if (parsed.code == "not_found") {
            AppResult.Success(BarcodeSettingsPayload())
        } else {
            AppResult.Failure(parsed)
        }
    }

    suspend fun updateBarcodeSettings(payload: BarcodeSettingsPayload): AppResult<Unit> = withContext(ioDispatcher) {
        val body = MuhaasibJson.instance.encodeToJsonElement(BarcodeSettingsPayload.serializer(), payload)
        safeVoidApiCall {
            apiProvider.settingsApi().settingsPatchSetting(
                key = BARCODE_SETTINGS_KEY,
                body = body,
            )
        }
    }

    companion object {
        const val SHOP_PROFILE_KEY = "shop_profile"
        const val BARCODE_SETTINGS_KEY = "barcode_settings"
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
                    code = code.trim().uppercase(Locale.ROOT),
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
