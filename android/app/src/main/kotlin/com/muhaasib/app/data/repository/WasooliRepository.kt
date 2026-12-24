package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.CancelWasooliAssignmentBody
import com.muhaasib.app.api.generated.models.CreateWasooliAssignmentsBody
import com.muhaasib.app.api.generated.models.PagedResultOfWasooliAssignmentDto
import com.muhaasib.app.api.generated.models.PagedResultOfWasooliCollectionDto
import com.muhaasib.app.api.generated.models.PagedResultOfWasooliDepositDto
import com.muhaasib.app.api.generated.models.RecordDirectOwnerCollectionBody
import com.muhaasib.app.api.generated.models.RecordWasooliCollectionBody
import com.muhaasib.app.api.generated.models.RejectWasooliDepositBody
import com.muhaasib.app.api.generated.models.SubmitWasooliDepositBody
import com.muhaasib.app.api.generated.models.UpdateWasooliAssignmentBody
import com.muhaasib.app.api.generated.models.VerifyWasooliDepositBody
import com.muhaasib.app.api.generated.models.WasooliAssignmentDto
import com.muhaasib.app.api.generated.models.WasooliAssignmentItemInput
import com.muhaasib.app.api.generated.models.WasooliCollectionDto
import com.muhaasib.app.api.generated.models.WasooliDepositDto
import com.muhaasib.app.api.generated.models.WasooliWorkerOptionDto
import com.muhaasib.app.api.generated.models.WasooliWorkerReportDto
import com.muhaasib.app.api.generated.models.WorkerCashLedgerResultDto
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
 * Canonical statuses and modes aligned with `Muhaasib.Domain.Wasooli` and `Muhaasib.Domain.Sales.PaymentMode`.
 */
object WasooliAssignmentStatuses {
    const val ACTIVE = "Active"
    const val COMPLETED = "Completed"
    const val CANCELLED = "Cancelled"

    val filterable: List<String> = listOf(ACTIVE, COMPLETED, CANCELLED)
}

object WasooliCollectionSources {
    const val WORKER_DECLARED = "WorkerDeclared"
    const val OWNER_DIRECT_ENTRY = "OwnerDirectEntry"

    val filterable: List<String> = listOf(WORKER_DECLARED, OWNER_DIRECT_ENTRY)
}

object WasooliDepositStatuses {
    const val PENDING_VERIFICATION = "PendingVerification"
    const val VERIFIED = "Verified"
    const val REJECTED = "Rejected"

    val filterable: List<String> = listOf(PENDING_VERIFICATION, VERIFIED, REJECTED)
}

object WorkerCashLedgerEntryTypes {
    const val COLLECTION_DECLARED = "CollectionDeclared"
    const val OWNER_DIRECT_ENTRY_IN = "OwnerDirectEntryIn"
    const val DEPOSIT_VERIFIED = "DepositVerified"
    const val OWNER_DIRECT_DEPOSIT_OUT = "OwnerDirectDepositOut"
    const val OPENING_BALANCE = "OpeningBalance"
}

object WasooliPaymentModes {
    const val CASH = "Cash"
    const val UPI = "UPI"
    const val DEBIT_CARD = "DebitCard"
    const val CREDIT_CARD = "CreditCard"

    val supported: List<String> = listOf(CASH, UPI, DEBIT_CARD, CREDIT_CARD)
}

object WasooliLimits {
    const val MAX_NOTES_LENGTH = 500
    const val MAX_REFERENCE_LENGTH = 120
    val MAX_AMOUNT: BigDecimal = BigDecimal("9999999999999999.99")
}

@Singleton
class WasooliRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    suspend fun listWorkers(
        includeInactive: Boolean = false,
        expectedGeneration: Long? = null,
    ): AppResult<List<WasooliWorkerOptionDto>> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen).wasooliListWorkers(
                includeInactive = includeInactive,
            )
        }
    }

    suspend fun listAssignments(
        workerUserId: String? = null,
        customerId: String? = null,
        branchId: String? = null,
        status: String? = null,
        recentPaymentsLimit: Int = 10,
        page: Int = 1,
        pageSize: Int = 50,
        expectedGeneration: Long? = null,
    ): AppResult<PagedResultOfWasooliAssignmentDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen, branchId = branchId).wasooliListAssignments(
                workerUserId = workerUserId?.takeIf { it.isNotBlank() },
                customerId = customerId?.takeIf { it.isNotBlank() },
                branchId = branchId?.takeIf { it.isNotBlank() },
                status = status?.takeIf { it.isNotBlank() },
                recentPaymentsLimit = recentPaymentsLimit,
                page = page,
                pageSize = pageSize,
            )
        }
    }

    suspend fun getAssignmentById(
        id: String,
        recentPaymentsLimit: Int = 20,
        expectedGeneration: Long? = null,
    ): AppResult<WasooliAssignmentDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen).wasooliGetAssignment(
                id = id,
                recentPaymentsLimit = recentPaymentsLimit,
            )
        }
    }

    suspend fun createAssignments(
        workerUserId: String,
        items: List<WasooliAssignmentItemInput>,
        headerBranchId: String? = null,
        idempotencyKey: String? = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<List<WasooliAssignmentDto>> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen, branchId = headerBranchId).wasooliCreateAssignments(
                createWasooliAssignmentsBody = CreateWasooliAssignmentsBody(
                    workerUserId = workerUserId,
                    items = items,
                ),
                idempotencyKey = idempotencyKey,
            )
        }
    }

    suspend fun updateAssignment(
        id: String,
        targetAmount: BigDecimal? = null,
        updateTargetAmount: Boolean = false,
        dueDate: String? = null,
        updateDueDate: Boolean = false,
        notes: String? = null,
        updateNotes: Boolean = false,
        markCompleted: Boolean = false,
        expectedRowVersion: Int? = null,
        expectedGeneration: Long? = null,
    ): AppResult<WasooliAssignmentDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen).wasooliUpdateAssignment(
                id = id,
                updateWasooliAssignmentBody = UpdateWasooliAssignmentBody(
                    targetAmount = targetAmount,
                    updateTargetAmount = updateTargetAmount,
                    dueDate = dueDate,
                    updateDueDate = updateDueDate,
                    notes = notes,
                    updateNotes = updateNotes,
                    markCompleted = markCompleted,
                    expectedRowVersion = expectedRowVersion,
                ),
            )
        }
    }

    suspend fun cancelAssignment(
        id: String,
        reason: String? = null,
        expectedRowVersion: Int? = null,
        expectedGeneration: Long? = null,
    ): AppResult<WasooliAssignmentDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen).wasooliCancelAssignment(
                id = id,
                cancelWasooliAssignmentBody = CancelWasooliAssignmentBody(
                    reason = reason?.trim()?.ifEmpty { null },
                    expectedRowVersion = expectedRowVersion,
                ),
            )
        }
    }

    suspend fun listCollections(
        workerUserId: String? = null,
        customerId: String? = null,
        branchId: String? = null,
        source: String? = null,
        fromDate: String? = null,
        toDate: String? = null,
        page: Int = 1,
        pageSize: Int = 50,
        expectedGeneration: Long? = null,
    ): AppResult<PagedResultOfWasooliCollectionDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen, branchId = branchId).wasooliListCollections(
                workerUserId = workerUserId?.takeIf { it.isNotBlank() },
                customerId = customerId?.takeIf { it.isNotBlank() },
                branchId = branchId?.takeIf { it.isNotBlank() },
                source = source?.takeIf { it.isNotBlank() },
                fromDate = fromDate?.takeIf { it.isNotBlank() },
                toDate = toDate?.takeIf { it.isNotBlank() },
                page = page,
                pageSize = pageSize,
            )
        }
    }

    suspend fun recordCollection(
        customerId: String,
        amount: BigDecimal,
        paymentMode: String,
        branchId: String? = null,
        assignmentId: String? = null,
        reference: String? = null,
        notes: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        expectedGeneration: Long? = null,
    ): AppResult<WasooliCollectionDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen, branchId = branchId).wasooliRecordCollection(
                idempotencyKey = idempotencyKey,
                recordWasooliCollectionBody = RecordWasooliCollectionBody(
                    customerId = customerId,
                    amount = amount,
                    paymentMode = paymentMode,
                    branchId = branchId?.takeIf { it.isNotBlank() },
                    assignmentId = assignmentId?.takeIf { it.isNotBlank() },
                    reference = reference?.trim()?.ifEmpty { null },
                    notes = notes?.trim()?.ifEmpty { null },
                ),
            )
        }
    }

    suspend fun recordDirectOwnerCollection(
        workerUserId: String,
        customerId: String,
        amount: BigDecimal,
        paymentMode: String,
        branchId: String? = null,
        assignmentId: String? = null,
        depositImmediately: Boolean = true,
        reference: String? = null,
        notes: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        expectedGeneration: Long? = null,
    ): AppResult<WasooliCollectionDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen, branchId = branchId).wasooliRecordDirectOwnerCollection(
                idempotencyKey = idempotencyKey,
                recordDirectOwnerCollectionBody = RecordDirectOwnerCollectionBody(
                    workerUserId = workerUserId,
                    customerId = customerId,
                    amount = amount,
                    paymentMode = paymentMode,
                    branchId = branchId?.takeIf { it.isNotBlank() },
                    assignmentId = assignmentId?.takeIf { it.isNotBlank() },
                    depositImmediately = depositImmediately,
                    reference = reference?.trim()?.ifEmpty { null },
                    notes = notes?.trim()?.ifEmpty { null },
                ),
            )
        }
    }

    suspend fun listDeposits(
        workerUserId: String? = null,
        branchId: String? = null,
        status: String? = null,
        fromDate: String? = null,
        toDate: String? = null,
        page: Int = 1,
        pageSize: Int = 50,
        expectedGeneration: Long? = null,
    ): AppResult<PagedResultOfWasooliDepositDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen, branchId = branchId).wasooliListDeposits(
                workerUserId = workerUserId?.takeIf { it.isNotBlank() },
                branchId = branchId?.takeIf { it.isNotBlank() },
                status = status?.takeIf { it.isNotBlank() },
                fromDate = fromDate?.takeIf { it.isNotBlank() },
                toDate = toDate?.takeIf { it.isNotBlank() },
                page = page,
                pageSize = pageSize,
            )
        }
    }

    suspend fun submitDeposit(
        declaredDepositAmount: BigDecimal,
        branchId: String? = null,
        workerUserId: String? = null,
        notes: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        expectedGeneration: Long? = null,
    ): AppResult<WasooliDepositDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen, branchId = branchId).wasooliSubmitDeposit(
                idempotencyKey = idempotencyKey,
                submitWasooliDepositBody = SubmitWasooliDepositBody(
                    declaredDepositAmount = declaredDepositAmount,
                    branchId = branchId?.takeIf { it.isNotBlank() },
                    workerUserId = workerUserId?.takeIf { it.isNotBlank() },
                    notes = notes?.trim()?.ifEmpty { null },
                ),
            )
        }
    }

    suspend fun verifyDeposit(
        id: String,
        verifiedAmount: BigDecimal,
        branchId: String? = null,
        notes: String? = null,
        expectedRowVersion: Int? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        expectedGeneration: Long? = null,
    ): AppResult<WasooliDepositDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen, branchId = branchId).wasooliVerifyDeposit(
                id = id,
                idempotencyKey = idempotencyKey,
                verifyWasooliDepositBody = VerifyWasooliDepositBody(
                    verifiedAmount = verifiedAmount,
                    notes = notes?.trim()?.ifEmpty { null },
                    expectedRowVersion = expectedRowVersion,
                ),
            )
        }
    }

    suspend fun rejectDeposit(
        id: String,
        reason: String,
        branchId: String? = null,
        expectedRowVersion: Int? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        expectedGeneration: Long? = null,
    ): AppResult<WasooliDepositDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen, branchId = branchId).wasooliRejectDeposit(
                id = id,
                idempotencyKey = idempotencyKey,
                rejectWasooliDepositBody = RejectWasooliDepositBody(
                    reason = reason.trim(),
                    expectedRowVersion = expectedRowVersion,
                ),
            )
        }
    }

    suspend fun getWorkerCashLedger(
        workerUserId: String? = null,
        fromDate: String? = null,
        toDate: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<WorkerCashLedgerResultDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen).wasooliGetWorkerCashLedger(
                workerUserId = workerUserId?.takeIf { it.isNotBlank() },
                fromDate = fromDate?.takeIf { it.isNotBlank() },
                toDate = toDate?.takeIf { it.isNotBlank() },
            )
        }
    }

    suspend fun getWorkerReport(
        fromDate: String? = null,
        toDate: String? = null,
        workerUserId: String? = null,
        branchId: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<WasooliWorkerReportDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.wasooliApi(expectedGeneration = gen, branchId = branchId).wasooliGetWorkerReport(
                fromDate = fromDate?.takeIf { it.isNotBlank() },
                toDate = toDate?.takeIf { it.isNotBlank() },
                workerUserId = workerUserId?.takeIf { it.isNotBlank() },
                branchId = branchId?.takeIf { it.isNotBlank() },
            )
        }
    }
}
