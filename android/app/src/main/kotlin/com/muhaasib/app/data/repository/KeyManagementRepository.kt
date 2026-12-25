package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.ConfigureRecoveryKeyBody
import com.muhaasib.app.api.generated.models.RecoveryVerificationResult
import com.muhaasib.app.api.generated.models.RevokeTenantKeyBody
import com.muhaasib.app.api.generated.models.RevokeTenantKeyResultReplacementActiveKey
import com.muhaasib.app.api.generated.models.RotateTenantKeyBody
import com.muhaasib.app.api.generated.models.TenantEncryptionKeyDto
import com.muhaasib.app.api.generated.models.VerifyRecoveryPassphraseBody
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

object KeyManagementLimits {
    const val MIN_RECOVERY_PASSPHRASE_LENGTH = 12
    const val MAX_RECOVERY_PASSPHRASE_LENGTH = 256
    const val MAX_REASON_LENGTH = 500

    fun validateOptionalPassphrase(passphrase: String?): String? {
        if (passphrase.isNullOrBlank()) return null
        return validateRequiredPassphrase(passphrase)
    }

    fun validateRequiredPassphrase(passphrase: String): String? {
        if (passphrase.isBlank()) return "Recovery passphrase is required."
        if (passphrase.length < MIN_RECOVERY_PASSPHRASE_LENGTH) {
            return "Recovery passphrase must be at least $MIN_RECOVERY_PASSPHRASE_LENGTH characters."
        }
        if (passphrase.length > MAX_RECOVERY_PASSPHRASE_LENGTH) {
            return "Recovery passphrase cannot exceed $MAX_RECOVERY_PASSPHRASE_LENGTH characters."
        }
        return null
    }

    /** Matches backend `VerifyRecoveryPassphraseValidator` (non-empty, max 256; no 12-char min). */
    fun validateVerifyPassphrase(passphrase: String): String? {
        if (passphrase.isBlank()) return "Recovery passphrase is required."
        if (passphrase.length > MAX_RECOVERY_PASSPHRASE_LENGTH) {
            return "Recovery passphrase cannot exceed $MAX_RECOVERY_PASSPHRASE_LENGTH characters."
        }
        return null
    }
}

data class RevokeKeyOutcome(
    val revokedKey: TenantEncryptionKeyDto?,
    val replacementActiveKey: TenantEncryptionKeyDto?,
)

@Singleton
class KeyManagementRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    suspend fun listKeys(expectedGeneration: Long? = null): AppResult<List<TenantEncryptionKeyDto>> =
        withContext(ioDispatcher) {
            safeApiCall {
                apiProvider.keyManagementApi(expectedGeneration = expectedGeneration).keyManagementList()
            }
        }

    suspend fun rotateKey(
        recoveryPassphrase: String? = null,
        reason: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<TenantEncryptionKeyDto> = withContext(ioDispatcher) {
        val cleanPass = recoveryPassphrase?.takeIf { it.isNotBlank() }
        KeyManagementLimits.validateOptionalPassphrase(cleanPass)?.let { msg ->
            return@withContext AppResult.Failure(ApiError("invalid_recovery_passphrase", msg))
        }
        val cleanReason = reason?.trim()?.takeIf { it.isNotEmpty() }?.take(KeyManagementLimits.MAX_REASON_LENGTH)
        safeApiCall {
            apiProvider.keyManagementApi(
                expectedGeneration = expectedGeneration,
                branchId = branchId,
                pinBranchHeader = pinBranchHeader,
            ).keyManagementRotate(
                idempotencyKey = idempotencyKey,
                rotateTenantKeyBody = RotateTenantKeyBody(
                    recoveryPassphrase = cleanPass,
                    reason = cleanReason,
                ),
            )
        }
    }

    suspend fun configureRecoveryKey(
        recoveryPassphrase: String,
        idempotencyKey: String = UUID.randomUUID().toString(),
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<TenantEncryptionKeyDto> = withContext(ioDispatcher) {
        KeyManagementLimits.validateRequiredPassphrase(recoveryPassphrase)?.let { msg ->
            return@withContext AppResult.Failure(ApiError("invalid_recovery_passphrase", msg))
        }
        safeApiCall {
            apiProvider.keyManagementApi(
                expectedGeneration = expectedGeneration,
                branchId = branchId,
                pinBranchHeader = pinBranchHeader,
            ).keyManagementConfigureRecovery(
                idempotencyKey = idempotencyKey,
                configureRecoveryKeyBody = ConfigureRecoveryKeyBody(recoveryPassphrase = recoveryPassphrase),
            )
        }
    }

    suspend fun verifyRecoveryPassphrase(
        recoveryPassphrase: String,
        keyVersion: Int? = null,
        expectedGeneration: Long? = null,
    ): AppResult<RecoveryVerificationResult> = withContext(ioDispatcher) {
        KeyManagementLimits.validateVerifyPassphrase(recoveryPassphrase)?.let { msg ->
            return@withContext AppResult.Failure(ApiError("invalid_recovery_passphrase", msg))
        }
        safeApiCall {
            apiProvider.keyManagementApi(expectedGeneration = expectedGeneration).keyManagementVerifyRecovery(
                verifyRecoveryPassphraseBody = VerifyRecoveryPassphraseBody(
                    recoveryPassphrase = recoveryPassphrase,
                    keyVersion = keyVersion,
                ),
            )
        }
    }

    suspend fun revokeKey(
        version: Int,
        reason: String? = null,
        replacementRecoveryPassphrase: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<RevokeKeyOutcome> = withContext(ioDispatcher) {
        if (version < 1) {
            return@withContext AppResult.Failure(ApiError("invalid_key_version", "Invalid key version."))
        }
        val cleanPass = replacementRecoveryPassphrase?.takeIf { it.isNotBlank() }
        KeyManagementLimits.validateOptionalPassphrase(cleanPass)?.let { msg ->
            return@withContext AppResult.Failure(ApiError("invalid_recovery_passphrase", msg))
        }
        val cleanReason = reason?.trim()?.takeIf { it.isNotEmpty() }?.take(KeyManagementLimits.MAX_REASON_LENGTH)
        when (
            val res = safeApiCall {
                apiProvider.keyManagementApi(
                    expectedGeneration = expectedGeneration,
                    branchId = branchId,
                    pinBranchHeader = pinBranchHeader,
                ).keyManagementRevoke(
                    version = version,
                    idempotencyKey = idempotencyKey,
                    revokeTenantKeyBody = RevokeTenantKeyBody(
                        reason = cleanReason,
                        replacementRecoveryPassphrase = cleanPass,
                    ),
                )
            }
        ) {
            is AppResult.Success -> AppResult.Success(
                RevokeKeyOutcome(
                    revokedKey = res.value.revokedKey,
                    replacementActiveKey = res.value.replacementActiveKey?.toTenantEncryptionKeyDto(),
                ),
            )
            is AppResult.Failure -> res
        }
    }

    private fun RevokeTenantKeyResultReplacementActiveKey.toTenantEncryptionKeyDto(): TenantEncryptionKeyDto =
        TenantEncryptionKeyDto(
            id = id,
            keyVersion = keyVersion,
            algorithm = algorithm,
            status = status,
            masterKeyId = masterKeyId,
            keyFingerprint = keyFingerprint,
            hasRecoveryKey = hasRecoveryKey,
            createdByUserId = createdByUserId,
            createdByDeviceId = createdByDeviceId,
            createdAt = createdAt,
            rotatedAt = rotatedAt,
            revokedAt = revokedAt,
            revocationReason = revocationReason,
            rowVersion = rowVersion,
        )
}
