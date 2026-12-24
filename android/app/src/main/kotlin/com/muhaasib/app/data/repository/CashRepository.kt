package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.ApproveDailyCashClosingRequest
import com.muhaasib.app.api.generated.models.CreateFinancialAccountRequest
import com.muhaasib.app.api.generated.models.CreateInternalTransferRequest
import com.muhaasib.app.api.generated.models.DailyCashSessionDetailDto
import com.muhaasib.app.api.generated.models.DailyCashSessionDto
import com.muhaasib.app.api.generated.models.FinancialAccountDto
import com.muhaasib.app.api.generated.models.FinancialAccountLedgerResponseDto
import com.muhaasib.app.api.generated.models.InternalTransferDto
import com.muhaasib.app.api.generated.models.OpenDailyCashSessionRequest
import com.muhaasib.app.api.generated.models.RejectDailyCashClosingRequest
import com.muhaasib.app.api.generated.models.ReopenDailyCashSessionRequest
import com.muhaasib.app.api.generated.models.ReverseInternalTransferRequest
import com.muhaasib.app.api.generated.models.SetFinancialAccountActiveRequest
import com.muhaasib.app.api.generated.models.SubmitDailyCashClosingRequest
import com.muhaasib.app.api.generated.models.UpdateFinancialAccountRequest
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.math.BigDecimal
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

object CashAccountTypes {
    const val SHOP_CASH = "ShopCash"
    const val WORKER_CASH = "WorkerCash"
    const val BANK = "Bank"
    const val UPI = "Upi"
    const val CARD_CLEARING = "CardClearing"
    const val PENDING_VERIFICATION_CLEARING = "PendingVerificationClearing"
    const val SUPPLIER_PAYABLES = "SupplierPayables"
    const val CUSTOMER_SAVINGS_LIABILITY = "CustomerSavingsLiability"

    val transferable: Set<String> = setOf(
        SHOP_CASH,
        BANK,
        UPI,
        CARD_CLEARING,
        PENDING_VERIFICATION_CLEARING,
    )

    val creatableByOwner: List<String> = listOf(
        SHOP_CASH,
        BANK,
        UPI,
        CARD_CLEARING,
        PENDING_VERIFICATION_CLEARING,
        WORKER_CASH,
    )
}

object CashSessionStatuses {
    const val OPEN = "Open"
    const val PENDING_APPROVAL = "PendingApproval"
    const val CLOSED = "Closed"
}

@Singleton
class CashRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    // ─── Financial Accounts ───────────────────────────────────────────────────

    suspend fun getAccounts(
        accountType: String? = null,
        branchId: String? = null,
        includeInactive: Boolean = false,
        headerBranchId: String? = branchId,
        expectedGeneration: Long? = null,
    ): AppResult<List<FinancialAccountDto>> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = headerBranchId)
                .cashGetAccounts(
                    accountType = accountType?.trim()?.takeIf { it.isNotEmpty() },
                    branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                    includeInactive = includeInactive,
                )
        }
    }

    suspend fun ensureDefaultAccounts(
        expectedGeneration: Long? = null,
    ): AppResult<List<FinancialAccountDto>> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration)
                .cashEnsureDefaultAccounts()
        }
    }

    suspend fun createAccount(
        code: String,
        name: String,
        accountType: String,
        branchId: String? = null,
        ownerUserId: String? = null,
        bankName: String? = null,
        accountNumberLast4: String? = null,
        upiVpa: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        expectedGeneration: Long? = null,
    ): AppResult<FinancialAccountDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashCreateAccount(
                    idempotencyKey = idempotencyKey,
                    createFinancialAccountRequest = CreateFinancialAccountRequest(
                        code = code.trim(),
                        name = name.trim(),
                        accountType = accountType.trim(),
                        branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                        ownerUserId = ownerUserId?.trim()?.takeIf { it.isNotEmpty() },
                        bankName = bankName?.trim()?.takeIf { it.isNotEmpty() },
                        accountNumberLast4 = accountNumberLast4?.trim()?.takeIf { it.isNotEmpty() },
                        upiVpa = upiVpa?.trim()?.takeIf { it.isNotEmpty() },
                    ),
                )
        }
    }

    suspend fun updateAccount(
        accountId: String,
        name: String,
        bankName: String? = null,
        accountNumberLast4: String? = null,
        upiVpa: String? = null,
        expectedRowVersion: Int? = null,
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<FinancialAccountDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashUpdateAccount(
                    accountId = accountId,
                    updateFinancialAccountRequest = UpdateFinancialAccountRequest(
                        name = name.trim(),
                        bankName = bankName?.trim()?.takeIf { it.isNotEmpty() },
                        accountNumberLast4 = accountNumberLast4?.trim()?.takeIf { it.isNotEmpty() },
                        upiVpa = upiVpa?.trim()?.takeIf { it.isNotEmpty() },
                        expectedRowVersion = expectedRowVersion,
                    ),
                )
        }
    }

    suspend fun setAccountStatus(
        accountId: String,
        isActive: Boolean,
        expectedRowVersion: Int? = null,
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<FinancialAccountDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashSetAccountStatus(
                    accountId = accountId,
                    setFinancialAccountActiveRequest = SetFinancialAccountActiveRequest(
                        isActive = isActive,
                        expectedRowVersion = expectedRowVersion,
                    ),
                )
        }
    }

    suspend fun getAccountLedger(
        accountId: String,
        fromDate: String? = null,
        toDate: String? = null,
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<FinancialAccountLedgerResponseDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashGetAccountLedger(
                    accountId = accountId,
                    fromDate = fromDate?.trim()?.takeIf { it.isNotEmpty() },
                    toDate = toDate?.trim()?.takeIf { it.isNotEmpty() },
                )
        }
    }

    // ─── Internal Transfers ───────────────────────────────────────────────────

    suspend fun getTransfers(
        fromDate: String? = null,
        toDate: String? = null,
        accountId: String? = null,
        branchId: String? = null,
        headerBranchId: String? = branchId,
        expectedGeneration: Long? = null,
    ): AppResult<List<InternalTransferDto>> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = headerBranchId)
                .cashGetTransfers(
                    fromDate = fromDate?.trim()?.takeIf { it.isNotEmpty() },
                    toDate = toDate?.trim()?.takeIf { it.isNotEmpty() },
                    accountId = accountId?.trim()?.takeIf { it.isNotEmpty() },
                    branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                )
        }
    }

    suspend fun getTransferById(
        transferId: String,
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<InternalTransferDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashGetTransferById(transferId = transferId)
        }
    }

    suspend fun createTransfer(
        fromAccountId: String,
        toAccountId: String,
        amount: BigDecimal,
        transferDate: String? = null,
        reference: String? = null,
        notes: String? = null,
        branchId: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        expectedGeneration: Long? = null,
    ): AppResult<InternalTransferDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashCreateTransfer(
                    idempotencyKey = idempotencyKey,
                    createInternalTransferRequest = CreateInternalTransferRequest(
                        fromAccountId = fromAccountId,
                        toAccountId = toAccountId,
                        amount = amount,
                        transferDate = transferDate?.trim()?.takeIf { it.isNotEmpty() },
                        reference = reference?.trim()?.takeIf { it.isNotEmpty() },
                        notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                    ),
                )
        }
    }

    suspend fun reverseTransfer(
        transferId: String,
        reason: String,
        reversalDate: String? = null,
        branchId: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        expectedGeneration: Long? = null,
    ): AppResult<InternalTransferDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashReverseTransfer(
                    transferId = transferId,
                    idempotencyKey = idempotencyKey,
                    reverseInternalTransferRequest = ReverseInternalTransferRequest(
                        reason = reason.trim(),
                        reversalDate = reversalDate?.trim()?.takeIf { it.isNotEmpty() },
                    ),
                )
        }
    }

    // ─── Daily Cash Sessions ──────────────────────────────────────────────────

    suspend fun getSessions(
        branchId: String? = null,
        fromDate: String? = null,
        toDate: String? = null,
        status: String? = null,
        headerBranchId: String? = branchId,
        expectedGeneration: Long? = null,
    ): AppResult<List<DailyCashSessionDto>> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = headerBranchId)
                .cashGetSessions(
                    branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                    fromDate = fromDate?.trim()?.takeIf { it.isNotEmpty() },
                    toDate = toDate?.trim()?.takeIf { it.isNotEmpty() },
                    status = status?.trim()?.takeIf { it.isNotEmpty() },
                )
        }
    }

    suspend fun getSessionById(
        sessionId: String,
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<DailyCashSessionDetailDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashGetSessionById(sessionId = sessionId)
        }
    }

    suspend fun openSession(
        branchId: String,
        openingCash: BigDecimal,
        businessDate: String? = null,
        notes: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        expectedGeneration: Long? = null,
    ): AppResult<DailyCashSessionDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashOpenSession(
                    idempotencyKey = idempotencyKey,
                    openDailyCashSessionRequest = OpenDailyCashSessionRequest(
                        branchId = branchId,
                        openingCash = openingCash,
                        businessDate = businessDate?.trim()?.takeIf { it.isNotEmpty() },
                        notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                    ),
                )
        }
    }

    suspend fun submitClosing(
        sessionId: String,
        countedClosingCash: BigDecimal,
        discrepancyReason: String? = null,
        expectedRowVersion: Int? = null,
        branchId: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        expectedGeneration: Long? = null,
    ): AppResult<DailyCashSessionDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashSubmitClosing(
                    sessionId = sessionId,
                    idempotencyKey = idempotencyKey,
                    submitDailyCashClosingRequest = SubmitDailyCashClosingRequest(
                        countedClosingCash = countedClosingCash,
                        discrepancyReason = discrepancyReason?.trim()?.takeIf { it.isNotEmpty() },
                        expectedRowVersion = expectedRowVersion,
                    ),
                )
        }
    }

    suspend fun approveClosing(
        sessionId: String,
        notes: String? = null,
        expectedRowVersion: Int,
        branchId: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        expectedGeneration: Long? = null,
    ): AppResult<DailyCashSessionDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashApproveClosing(
                    sessionId = sessionId,
                    idempotencyKey = idempotencyKey,
                    approveDailyCashClosingRequest = ApproveDailyCashClosingRequest(
                        notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                        expectedRowVersion = expectedRowVersion,
                    ),
                )
        }
    }

    suspend fun rejectClosing(
        sessionId: String,
        reason: String,
        expectedRowVersion: Int? = null,
        branchId: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        expectedGeneration: Long? = null,
    ): AppResult<DailyCashSessionDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashRejectClosing(
                    sessionId = sessionId,
                    idempotencyKey = idempotencyKey,
                    rejectDailyCashClosingRequest = RejectDailyCashClosingRequest(
                        reason = reason.trim(),
                        expectedRowVersion = expectedRowVersion,
                    ),
                )
        }
    }

    suspend fun reopenSession(
        sessionId: String,
        reason: String,
        expectedRowVersion: Int? = null,
        branchId: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        expectedGeneration: Long? = null,
    ): AppResult<DailyCashSessionDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.cashApi(expectedGeneration = expectedGeneration, branchId = branchId)
                .cashReopenSession(
                    sessionId = sessionId,
                    idempotencyKey = idempotencyKey,
                    reopenDailyCashSessionRequest = ReopenDailyCashSessionRequest(
                        reason = reason.trim(),
                        expectedRowVersion = expectedRowVersion,
                    ),
                )
        }
    }
}
