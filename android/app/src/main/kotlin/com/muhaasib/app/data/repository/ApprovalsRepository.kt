package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.DecideApprovalBody
import com.muhaasib.app.api.generated.models.PagedResultOfApprovalRequestDto
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Canonical decision states aligned with `Muhaasib.Domain.Approvals.ApprovalDecision`.
 */
object ApprovalDecisions {
    const val PENDING = "Pending"
    const val APPROVED = "Approved"
    const val REJECTED = "Rejected"
    const val CANCELLED = "Cancelled"
}

/**
 * Canonical operation types aligned with `Muhaasib.Domain.Approvals.ApprovalOperationTypes`.
 */
object ApprovalOperationTypes {
    const val NO_BILL_RETURN = "NoBillReturn"
    const val SAVINGS_WITHDRAWAL = "SavingsWithdrawal"
    const val SAVINGS_TRANSFER = "SavingsTransfer"
    const val SAVINGS_UDHAAR_SETTLEMENT = "SavingsUdhaarSettlement"
    const val SAVINGS_DISCOUNT_STACK_OVERRIDE = "SavingsDiscountStackOverride"
    const val EMPLOYEE_ADVANCE = "EmployeeAdvance"
    const val CASH_DISCREPANCY = "CashDiscrepancy"
    const val SHOP_DAY_REOPEN = "ShopDayReopen"
    const val BELOW_MSP_SALE = "BelowMspSale"
    const val EXCESS_DISCOUNT = "ExcessDiscount"
    const val PRICE_SUGGESTION = "PriceSuggestion"
    const val CREDIT_LIMIT_BREACH = "CreditLimitBreach"
    const val MANUAL_UDHAARI_THRESHOLD = "ManualUdhaariThreshold"
    const val EXPENSE_THRESHOLD = "ExpenseThreshold"
    const val SUPPLIER_PAYMENT_THRESHOLD = "SupplierPaymentThreshold"
    const val COMPLETED_SALE_CORRECTION = "CompletedSaleCorrection"
    const val OFFLINE_QUEUE_LIMIT_BREACH = "OfflineQueueLimitBreach"
    const val OFFLINE_DUPLICATE_SALE = "OfflineDuplicateSale"
    const val PAYMENT_VERIFICATION_EXCEPTION = "PaymentVerificationException"

    val filterable: List<String> = listOf(
        EXCESS_DISCOUNT,
        BELOW_MSP_SALE,
        PRICE_SUGGESTION,
        CREDIT_LIMIT_BREACH,
        MANUAL_UDHAARI_THRESHOLD,
        EXPENSE_THRESHOLD,
        SUPPLIER_PAYMENT_THRESHOLD,
        NO_BILL_RETURN,
        COMPLETED_SALE_CORRECTION,
        SAVINGS_WITHDRAWAL,
        SAVINGS_TRANSFER,
        SAVINGS_UDHAAR_SETTLEMENT,
        SAVINGS_DISCOUNT_STACK_OVERRIDE,
        EMPLOYEE_ADVANCE,
        CASH_DISCREPANCY,
        SHOP_DAY_REOPEN,
        OFFLINE_QUEUE_LIMIT_BREACH,
        OFFLINE_DUPLICATE_SALE,
        PAYMENT_VERIFICATION_EXCEPTION,
    )
}

@Singleton
class ApprovalsRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    suspend fun listRequests(
        decision: String? = null,
        operationType: String? = null,
        branchId: String? = null,
        page: Int = 1,
        pageSize: Int = DEFAULT_PAGE_SIZE,
        expectedGeneration: Long? = null,
    ): AppResult<PagedResultOfApprovalRequestDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.approvalsApi(expectedGeneration = expectedGeneration)
                .approvalsList(
                    decision = decision?.trim()?.takeIf { it.isNotEmpty() },
                    operationType = operationType?.trim()?.takeIf { it.isNotEmpty() },
                    branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                    page = page.coerceAtLeast(1),
                    pageSize = pageSize.coerceIn(1, 100),
                )
        }
    }

    suspend fun getPendingCount(
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<Int> = withContext(ioDispatcher) {
        when (
            val result = safeApiCall {
                apiProvider.approvalsApi(expectedGeneration = expectedGeneration)
                    .approvalsList(
                        decision = ApprovalDecisions.PENDING,
                        branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                        page = 1,
                        pageSize = 1,
                    )
            }
        ) {
            is AppResult.Success -> AppResult.Success(result.value.totalCount ?: 0)
            is AppResult.Failure -> result
        }
    }

    suspend fun getRequestById(
        id: String,
        expectedGeneration: Long? = null,
    ): AppResult<ApprovalRequestDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.approvalsApi(expectedGeneration = expectedGeneration)
                .approvalsGetById(id = id)
        }
    }

    /**
     * Approves a pending approval request online.
     * Backend enforces optimistic concurrency via `expectedRowVersion` (`xmin`).
     */
    suspend fun approve(
        id: String,
        comment: String? = null,
        expectedRowVersion: Int? = null,
        expectedGeneration: Long? = null,
    ): AppResult<ApprovalRequestDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.approvalsApi(expectedGeneration = expectedGeneration)
                .approvalsApprove(
                    id = id,
                    decideApprovalBody = DecideApprovalBody(
                        comment = comment?.trim()?.takeIf { it.isNotEmpty() },
                        isOffline = false,
                        expectedRowVersion = expectedRowVersion,
                    ),
                )
        }
    }

    /**
     * Rejects a pending approval request online.
     * Backend enforces optimistic concurrency via `expectedRowVersion` (`xmin`).
     */
    suspend fun reject(
        id: String,
        comment: String? = null,
        expectedRowVersion: Int? = null,
        expectedGeneration: Long? = null,
    ): AppResult<ApprovalRequestDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.approvalsApi(expectedGeneration = expectedGeneration)
                .approvalsReject(
                    id = id,
                    decideApprovalBody = DecideApprovalBody(
                        comment = comment?.trim()?.takeIf { it.isNotEmpty() },
                        isOffline = false,
                        expectedRowVersion = expectedRowVersion,
                    ),
                )
        }
    }

    companion object {
        const val DEFAULT_PAGE_SIZE = 30
    }
}
