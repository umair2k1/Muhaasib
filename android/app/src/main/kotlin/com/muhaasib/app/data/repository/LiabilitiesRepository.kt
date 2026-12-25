package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.CreateLiabilityCommand
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.RecordRepaymentBody
import com.muhaasib.app.api.generated.models.UpdateLiabilityBody
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.core.network.safeJsonResponseCall
import com.muhaasib.app.core.network.safeVoidApiCall
import com.muhaasib.app.core.security.KeyValueVault
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.Contextual
import kotlinx.serialization.Serializable
import java.math.BigDecimal
import java.time.LocalDate
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Canonical liability types aligned with `Muhaasib.Domain.FinanceOps.LiabilityType`.
 */
object LiabilityTypes {
    const val LOAN = "Loan"
    const val CREDIT_CARD = "CreditCard"
    const val FINANCING = "Financing"
    const val INVESTMENT = "Investment"

    val all: List<String> = listOf(LOAN, CREDIT_CARD, FINANCING, INVESTMENT)
}

object LiabilityStatuses {
    const val ACTIVE = "Active"
    const val SETTLED = "Settled"
    const val CLOSED = "Closed"

    val suggestions: List<String> = listOf(ACTIVE, SETTLED, CLOSED)
}

@Serializable
data class LiabilityAdminDto(
    val id: String = "",
    val title: String = "",
    val type: String = LiabilityTypes.LOAN,
    val lenderName: String? = null,
    @Contextual val totalPrincipal: BigDecimal = BigDecimal.ZERO,
    @Contextual val currentBalance: BigDecimal = BigDecimal.ZERO,
    val dueDate: String? = null,
    val status: String? = LiabilityStatuses.ACTIVE,
    val notes: String? = null,
)

@Serializable
data class LiabilityPagedResultDto(
    val items: List<LiabilityAdminDto> = emptyList(),
    val totalCount: Int = 0,
    val page: Int = 1,
    val pageSize: Int = 50,
)

@Serializable
data class PendingLiabilityRepayment(
    val liabilityId: String,
    val liabilityTitle: String,
    val idempotencyKey: String,
    @Contextual val amount: BigDecimal,
    val paymentMode: String,
    val paymentDate: String,
    val notes: String? = null,
    val paymentAccountId: String? = null,
    val branchId: String? = null,
)

@Singleton
class LiabilitiesRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher,
    private val keyValueVault: KeyValueVault,
) {
    private val optionalVault: KeyValueVault? = keyValueVault

    constructor(
        apiProvider: MuhaasibApiProvider,
        ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
    ) : this(apiProvider, ioDispatcher, NoOpKeyValueVault)

    private object NoOpKeyValueVault : KeyValueVault {
        override fun getString(key: String): String? = null
        override fun putString(key: String, value: String) = Unit
        override fun putStringSync(key: String, value: String): Boolean = true
        override fun remove(key: String): Boolean = true
        override fun clear(): Boolean = true
    }

    fun loadPendingRepayment(tenantId: String, userId: String): PendingLiabilityRepayment? {
        val raw = optionalVault?.getString(pendingKey(tenantId, userId)) ?: return null
        return runCatching {
            MuhaasibJson.instance.decodeFromString(PendingLiabilityRepayment.serializer(), raw)
        }.getOrNull()
    }

    fun savePendingRepayment(tenantId: String, userId: String, pending: PendingLiabilityRepayment) {
        val encoded = MuhaasibJson.instance.encodeToString(PendingLiabilityRepayment.serializer(), pending)
        optionalVault?.putStringSync(pendingKey(tenantId, userId), encoded)
    }

    fun clearPendingRepayment(tenantId: String, userId: String) {
        optionalVault?.remove(pendingKey(tenantId, userId))
    }

    private fun pendingKey(tenantId: String, userId: String): String =
        "pending_liability_repayment:$tenantId:$userId"
    suspend fun listLiabilities(
        page: Int = 1,
        pageSize: Int = 50,
        expectedGeneration: Long? = null,
    ): AppResult<LiabilityPagedResultDto> = withContext(ioDispatcher) {
        val safePage = page.coerceAtLeast(1)
        val safeSize = pageSize.coerceIn(1, 100)
        safeJsonResponseCall(
            call = {
                apiProvider.liabilitiesApi(expectedGeneration = expectedGeneration)
                    .liabilitiesList(page = safePage, pageSize = safeSize)
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(LiabilityPagedResultDto.serializer(), raw) },
        )
    }

    suspend fun getLiabilityById(
        id: String,
        expectedGeneration: Long? = null,
    ): AppResult<LiabilityAdminDto> = withContext(ioDispatcher) {
        safeJsonResponseCall(
            call = {
                apiProvider.liabilitiesApi(expectedGeneration = expectedGeneration).liabilitiesGetById(id = id.trim())
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(LiabilityAdminDto.serializer(), raw) },
        )
    }

    suspend fun createLiability(
        title: String,
        type: String,
        lenderName: String?,
        totalPrincipal: BigDecimal,
        dueDate: String?,
        notes: String?,
        idempotencyKey: String = UUID.randomUUID().toString(),
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<String> = withContext(ioDispatcher) {
        val cleanTitle = title.trim()
        if (cleanTitle.isEmpty()) {
            return@withContext AppResult.Failure(ApiError("liability_title_required", "Title is required."))
        }
        if (type !in LiabilityTypes.all) {
            return@withContext AppResult.Failure(ApiError("invalid_liability_type", "Select a valid liability type."))
        }
        if (totalPrincipal <= BigDecimal.ZERO) {
            return@withContext AppResult.Failure(ApiError("invalid_principal", "Principal amount must be greater than zero."))
        }
        val cleanDue = dueDate?.trim()?.takeIf { it.isNotEmpty() }
        if (cleanDue != null && runCatching { LocalDate.parse(cleanDue) }.isFailure) {
            return@withContext AppResult.Failure(ApiError("invalid_due_date", "Enter due date as YYYY-MM-DD."))
        }
        safeJsonResponseCall(
            call = {
                apiProvider.liabilitiesApi(
                    expectedGeneration = expectedGeneration,
                    branchId = branchId,
                    pinBranchHeader = pinBranchHeader,
                ).liabilitiesCreate(
                    createLiabilityCommand = CreateLiabilityCommand(
                        title = cleanTitle,
                        type = type,
                        lenderName = lenderName?.trim()?.takeIf { it.isNotEmpty() },
                        totalPrincipal = totalPrincipal,
                        dueDate = cleanDue,
                        notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                    ),
                    idempotencyKey = idempotencyKey,
                )
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(AdminCreatedIdDto.serializer(), raw).id },
        )
    }

    suspend fun updateLiability(
        id: String,
        title: String,
        lenderName: String?,
        dueDate: String?,
        status: String?,
        notes: String?,
        expectedGeneration: Long? = null,
    ): AppResult<Unit> = withContext(ioDispatcher) {
        val cleanTitle = title.trim()
        if (cleanTitle.isEmpty()) {
            return@withContext AppResult.Failure(ApiError("liability_title_required", "Title is required."))
        }
        val cleanDue = dueDate?.trim()?.takeIf { it.isNotEmpty() }
        if (cleanDue != null && runCatching { LocalDate.parse(cleanDue) }.isFailure) {
            return@withContext AppResult.Failure(ApiError("invalid_due_date", "Enter due date as YYYY-MM-DD."))
        }
        safeVoidApiCall {
            apiProvider.liabilitiesApi(expectedGeneration = expectedGeneration).liabilitiesUpdate(
                id = id.trim(),
                updateLiabilityBody = UpdateLiabilityBody(
                    title = cleanTitle,
                    lenderName = lenderName?.trim()?.takeIf { it.isNotEmpty() },
                    dueDate = cleanDue,
                    status = status?.trim()?.takeIf { it.isNotEmpty() },
                    notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                ),
            )
        }
    }

    suspend fun recordRepayment(
        liabilityId: String,
        amount: BigDecimal,
        paymentMode: String,
        paymentDate: String,
        notes: String?,
        paymentAccountId: String?,
        idempotencyKey: String = UUID.randomUUID().toString(),
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<String> = withContext(ioDispatcher) {
        if (amount <= BigDecimal.ZERO) {
            return@withContext AppResult.Failure(ApiError("invalid_payment_amount", "Repayment amount must be greater than zero."))
        }
        val cleanMode = paymentMode.trim()
        if (cleanMode.isEmpty()) {
            return@withContext AppResult.Failure(ApiError("payment_mode_required", "Select a payment mode."))
        }
        val cleanDate = paymentDate.trim()
        if (runCatching { LocalDate.parse(cleanDate) }.isFailure) {
            return@withContext AppResult.Failure(ApiError("payment_date_required", "Enter payment date as YYYY-MM-DD."))
        }
        safeJsonResponseCall(
            call = {
                apiProvider.liabilitiesApi(
                    expectedGeneration = expectedGeneration,
                    branchId = branchId,
                    pinBranchHeader = pinBranchHeader,
                ).liabilitiesRecordRepayment(
                    id = liabilityId.trim(),
                    recordRepaymentBody = RecordRepaymentBody(
                        amount = amount,
                        paymentMode = cleanMode,
                        paymentDate = cleanDate,
                        notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                        paymentAccountId = paymentAccountId?.trim()?.takeIf { it.isNotEmpty() },
                    ),
                    idempotencyKey = idempotencyKey,
                )
            },
            decode = { raw -> MuhaasibJson.instance.decodeFromString(AdminCreatedIdDto.serializer(), raw).id },
        )
    }

    suspend fun loadPaymentAccounts(
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<List<FinancialAccountDto>> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashGetAccounts(branchId = branchId, includeInactive = false)
        }
    }
}
