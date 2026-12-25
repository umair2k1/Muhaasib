package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.CancelEmployeeAdvanceBody
import com.muhaasib.app.api.generated.models.CreateEmployeeAdvanceBody
import com.muhaasib.app.api.generated.models.DisburseEmployeeAdvanceBody
import com.muhaasib.app.api.generated.models.EmployeeAdvanceDetailDto
import com.muhaasib.app.api.generated.models.EmployeeAdvanceDto
import com.muhaasib.app.api.generated.models.PagedResultOfEmployeeAdvanceDto
import com.muhaasib.app.api.generated.models.RecordEmployeeAdvanceRepaymentBody
import com.muhaasib.app.api.generated.models.ReverseEmployeeAdvanceEntryBody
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

/**
 * Canonical constants aligned with `Muhaasib.Domain.FinanceOps.EmployeeAdvanceConstants`.
 */
object EmployeeAdvanceTypes {
    const val SALARY_ADVANCE = "SalaryAdvance"
    const val EMPLOYEE_LOAN = "EmployeeLoan"

    val all: List<String> = listOf(SALARY_ADVANCE, EMPLOYEE_LOAN)
}

object EmployeeAdvanceStatuses {
    const val APPROVED = "Approved"
    const val DISBURSED = "Disbursed"
    const val SETTLED = "Settled"
    const val CANCELLED = "Cancelled"

    val all: List<String> = listOf(APPROVED, DISBURSED, SETTLED, CANCELLED)
}

object EmployeeAdvanceLedgerEntryTypes {
    const val DISBURSEMENT = "Disbursement"
    const val REPAYMENT = "Repayment"
    const val SALARY_DEDUCTION = "SalaryDeduction"
    const val DISBURSEMENT_REVERSAL = "DisbursementReversal"
    const val REPAYMENT_REVERSAL = "RepaymentReversal"

    val repayableTypes: List<String> = listOf(REPAYMENT, SALARY_DEDUCTION)
    val reversalTypes: Set<String> = setOf(DISBURSEMENT_REVERSAL, REPAYMENT_REVERSAL)
    val debitTypes: Set<String> = setOf(DISBURSEMENT, REPAYMENT_REVERSAL)
}

object EmployeeAdvanceLimits {
    const val MAX_NOTES_LENGTH = 1000
    const val MAX_REFERENCE_LENGTH = 128
    const val MAX_REASON_LENGTH = 500
    val MAX_AMOUNT: BigDecimal = BigDecimal("9999999999999999.99")
}

/**
 * Repository wrapping all 7 generated `EmployeeAdvancesApi` endpoints (`api/employee-advances`).
 * All backend operations enforce live Owner access and treat advances as Employee Receivable
 * (never double-counted as business expenses).
 */
@Singleton
class EmployeeAdvancesRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    suspend fun listAdvances(
        employeeUserId: String? = null,
        branchId: String? = null,
        advanceType: String? = null,
        status: String? = null,
        page: Int = 1,
        pageSize: Int = 50,
        headerBranchId: String? = branchId,
        expectedGeneration: Long? = null,
    ): AppResult<PagedResultOfEmployeeAdvanceDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.employeeAdvancesApi(expectedGeneration = gen, branchId = headerBranchId)
                .employeeAdvancesList(
                    employeeUserId = employeeUserId?.trim()?.takeIf { it.isNotEmpty() },
                    branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                    advanceType = advanceType?.trim()?.takeIf { it.isNotEmpty() },
                    status = status?.trim()?.takeIf { it.isNotEmpty() },
                    page = page.coerceAtLeast(1),
                    pageSize = pageSize.coerceIn(1, 200),
                )
        }
    }

    suspend fun getAdvanceById(
        id: String,
        expectedGeneration: Long? = null,
    ): AppResult<EmployeeAdvanceDetailDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.employeeAdvancesApi(expectedGeneration = gen)
                .employeeAdvancesGetById(id = id.trim())
        }
    }

    suspend fun createAdvance(
        body: CreateEmployeeAdvanceBody,
        headerBranchId: String? = body.branchId,
        idempotencyKey: String = UUID.randomUUID().toString(),
        pinBranchHeader: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<EmployeeAdvanceDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.employeeAdvancesApi(
                expectedGeneration = gen,
                branchId = headerBranchId,
                pinBranchHeader = pinBranchHeader,
            )
                .employeeAdvancesCreate(
                    createEmployeeAdvanceBody = body,
                    idempotencyKey = idempotencyKey,
                )
        }
    }

    suspend fun disburseAdvance(
        id: String,
        body: DisburseEmployeeAdvanceBody,
        headerBranchId: String? = body.branchId,
        idempotencyKey: String = UUID.randomUUID().toString(),
        pinBranchHeader: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<EmployeeAdvanceDetailDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.employeeAdvancesApi(
                expectedGeneration = gen,
                branchId = headerBranchId,
                pinBranchHeader = pinBranchHeader,
            )
                .employeeAdvancesDisburse(
                    id = id.trim(),
                    disburseEmployeeAdvanceBody = body,
                    idempotencyKey = idempotencyKey,
                )
        }
    }

    suspend fun recordRepayment(
        id: String,
        body: RecordEmployeeAdvanceRepaymentBody,
        headerBranchId: String? = body.branchId,
        idempotencyKey: String = UUID.randomUUID().toString(),
        pinBranchHeader: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<EmployeeAdvanceDetailDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.employeeAdvancesApi(
                expectedGeneration = gen,
                branchId = headerBranchId,
                pinBranchHeader = pinBranchHeader,
            )
                .employeeAdvancesRecordRepayment(
                    id = id.trim(),
                    recordEmployeeAdvanceRepaymentBody = body,
                    idempotencyKey = idempotencyKey,
                )
        }
    }

    suspend fun reverseEntry(
        id: String,
        entryId: String,
        body: ReverseEmployeeAdvanceEntryBody,
        headerBranchId: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        pinBranchHeader: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<EmployeeAdvanceDetailDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.employeeAdvancesApi(
                expectedGeneration = gen,
                branchId = headerBranchId,
                pinBranchHeader = pinBranchHeader,
            )
                .employeeAdvancesReverseEntry(
                    id = id.trim(),
                    entryId = entryId.trim(),
                    reverseEmployeeAdvanceEntryBody = body,
                    idempotencyKey = idempotencyKey,
                )
        }
    }

    suspend fun cancelAdvance(
        id: String,
        body: CancelEmployeeAdvanceBody,
        headerBranchId: String? = null,
        idempotencyKey: String = UUID.randomUUID().toString(),
        pinBranchHeader: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<EmployeeAdvanceDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.employeeAdvancesApi(
                expectedGeneration = gen,
                branchId = headerBranchId,
                pinBranchHeader = pinBranchHeader,
            )
                .employeeAdvancesCancel(
                    id = id.trim(),
                    cancelEmployeeAdvanceBody = body,
                    idempotencyKey = idempotencyKey,
                )
        }
    }
}
