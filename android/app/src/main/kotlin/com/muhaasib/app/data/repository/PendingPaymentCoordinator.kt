package com.muhaasib.app.data.repository

import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.SystemClockProvider
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.ui.components.PendingPaymentDraft
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.combine
import java.math.BigDecimal
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

data class TrackedSalePaymentAttempt(
    val draft: PendingPaymentDraft,
    val branchId: String,
    val idempotencyKey: String,
    val sessionGeneration: Long,
    val wasPreviouslyUncertain: Boolean,
)

sealed interface AttemptAcquisition {
    data class Acquired(val attempt: TrackedSalePaymentAttempt) : AttemptAcquisition
    data class InFlightElsewhere(val draft: PendingPaymentDraft) : AttemptAcquisition
    data class ExpiredForReconciliation(val draft: PendingPaymentDraft) : AttemptAcquisition
    data class UnreconciledAttemptExists(val draft: PendingPaymentDraft) : AttemptAcquisition
    data class OriginalBranchUnavailable(val branchId: String) : AttemptAcquisition
    data object BranchRequired : AttemptAcquisition

    fun toBlockingApiError(): ApiError? = when (this) {
        is Acquired -> null
        is InFlightElsewhere -> ApiError(
            code = "payment_in_flight",
            message = "A payment attempt for this bill is currently in progress.",
        )
        is ExpiredForReconciliation -> ApiError(
            code = "payment_retry_expired",
            message = "This pending retry has passed the safe replay window. Tap Verify on Server to confirm whether it posted.",
        )
        is UnreconciledAttemptExists -> ApiError(
            code = "payment_reconciliation_required",
            message = "Verify the unconfirmed ₹${draft.amountText} (${draft.paymentMode}) attempt on the server before starting a different payment.",
        )
        is OriginalBranchUnavailable -> ApiError(
            code = "original_branch_unavailable",
            message = "Original branch ($branchId) is unavailable for this account. Switch back to that branch or ask an owner for access before retrying.",
        )
        BranchRequired -> ApiError(
            code = "branch_context_required",
            message = "Select an active branch before recording a payment.",
        )
    }
}

data class ReconciliationTarget(
    val saleId: String,
    val idempotencyKey: String,
    val sessionGeneration: Long,
    val isExpired: Boolean,
)

sealed interface ReconciliationStartResult {
    data class Ready(val target: ReconciliationTarget) : ReconciliationStartResult
    data object InFlightElsewhere : ReconciliationStartResult
    data object NotFound : ReconciliationStartResult
}

enum class ReconciliationOutcome {
    CONFIRMED_ON_SERVER,
    RECONCILED_NOT_RECORDED,
    EXPIRED_AND_CLEARED,
    STALE,
}

enum class DiscardPendingOutcome {
    DISCARDED,
    NOT_FOUND,
    IN_FLIGHT,
    UNRECONCILED,
    ;

    fun toBlockingApiError(): ApiError? = when (this) {
        DISCARDED, NOT_FOUND -> null
        IN_FLIGHT -> ApiError(
            code = "payment_in_flight",
            message = "Cannot discard an attempt while a payment request is in progress.",
        )
        UNRECONCILED -> ApiError(
            code = "payment_reconciliation_required",
            message = "Verify on server before discarding an unconfirmed payment attempt.",
        )
    }
}

private data class PendingPaymentSlot(
    val saleId: String,
    val amount: BigDecimal,
    val amountText: String,
    val paymentMode: String,
    val branchId: String,
    val idempotencyKey: String,
    val createdAtEpochMs: Long,
    var inFlight: Boolean = false,
    var wasUncertain: Boolean = false,
    var reconciledNotRecorded: Boolean = false,
) {
    fun isExpired(nowEpochMs: Long): Boolean =
        nowEpochMs - createdAtEpochMs >= PendingPaymentCoordinator.SAFE_IDEMPOTENCY_WINDOW_MS

    fun toDraft(nowEpochMs: Long): PendingPaymentDraft = PendingPaymentDraft(
        saleId = saleId,
        amountText = amountText,
        paymentMode = paymentMode,
        isInFlight = inFlight,
        isExpired = isExpired(nowEpochMs),
        isReconciledAbsent = reconciledNotRecorded,
    )
}

/**
 * Session-scoped coordinator shared across Customers and Sales tabs so unresolved bill payment
 * intents (keyed per saleId) preserve their Idempotency-Key, canonical amount, mode, and original
 * explicit request branch across uncertain failures, protect in-flight keys across tabs, enforce
 * server reconciliation before discarding, and stop exact retries before the server's 7-day purge window.
 */
@Singleton
class PendingPaymentCoordinator @Inject constructor(
    private val sessionVault: SessionVault,
    private val clock: ClockProvider = SystemClockProvider(),
) {
    private val lock = Any()
    private var trackedGeneration: Long = sessionVault.currentGeneration()
    private val slots = linkedMapOf<String, PendingPaymentSlot>()
    private val draftsState = MutableStateFlow<Map<String, PendingPaymentDraft>>(emptyMap())

    fun observePendingDrafts(): Flow<Map<String, PendingPaymentDraft>> =
        combine(draftsState, sessionVault.generationFlow) { map, gen ->
            synchronized(lock) {
                if (gen != trackedGeneration) emptyMap() else map
            }
        }

    fun refreshExpiry() {
        val (gen, _) = sessionVault.snapshotWithGeneration()
        synchronized(lock) {
            if (gen != trackedGeneration) {
                slots.clear()
                trackedGeneration = gen
            }
            publishLocked()
        }
    }

    fun acquireAttempt(
        saleId: String,
        canonicalAmount: BigDecimal,
        paymentMode: String,
    ): AttemptAcquisition {
        val (gen, session) = sessionVault.snapshotWithGeneration()
        val now = clock.nowEpochMs()
        val canonicalText = canonicalAmount.toPlainString()
        synchronized(lock) {
            if (gen != trackedGeneration) {
                slots.clear()
                trackedGeneration = gen
            }

            val existing = slots[saleId]
            if (existing != null) {
                if (existing.inFlight) {
                    publishLocked(now)
                    return AttemptAcquisition.InFlightElsewhere(existing.toDraft(now))
                }
                if (existing.isExpired(now)) {
                    publishLocked(now)
                    return AttemptAcquisition.ExpiredForReconciliation(existing.toDraft(now))
                }
                val samePayload = existing.amount.compareTo(canonicalAmount) == 0 && existing.paymentMode == paymentMode
                if (!samePayload) {
                    if (!existing.reconciledNotRecorded) {
                        publishLocked(now)
                        return AttemptAcquisition.UnreconciledAttemptExists(existing.toDraft(now))
                    }
                    val activeBranch = session?.activeBranchId?.trim()?.takeIf { it.isNotEmpty() }
                    if (activeBranch == null) {
                        publishLocked(now)
                        return AttemptAcquisition.BranchRequired
                    }
                    val replacement = PendingPaymentSlot(
                        saleId = saleId,
                        amount = canonicalAmount,
                        amountText = canonicalText,
                        paymentMode = paymentMode,
                        branchId = activeBranch,
                        idempotencyKey = UUID.randomUUID().toString(),
                        createdAtEpochMs = now,
                        inFlight = true,
                        wasUncertain = false,
                        reconciledNotRecorded = false,
                    )
                    slots[saleId] = replacement
                    publishLocked(now)
                    return AttemptAcquisition.Acquired(
                        TrackedSalePaymentAttempt(
                            draft = replacement.toDraft(now),
                            branchId = replacement.branchId,
                            idempotencyKey = replacement.idempotencyKey,
                            sessionGeneration = gen,
                            wasPreviouslyUncertain = false,
                        ),
                    )
                }

                val branchUnavailable = session != null
                    && !session.allBranches
                    && existing.branchId !in session.branchIds
                if (branchUnavailable) {
                    publishLocked(now)
                    return AttemptAcquisition.OriginalBranchUnavailable(existing.branchId)
                }

                existing.inFlight = true
                publishLocked(now)
                return AttemptAcquisition.Acquired(
                    TrackedSalePaymentAttempt(
                        draft = existing.toDraft(now),
                        branchId = existing.branchId,
                        idempotencyKey = existing.idempotencyKey,
                        sessionGeneration = gen,
                        wasPreviouslyUncertain = existing.wasUncertain,
                    ),
                )
            }

            val activeBranch = session?.activeBranchId?.trim()?.takeIf { it.isNotEmpty() }
            if (activeBranch == null) {
                publishLocked(now)
                return AttemptAcquisition.BranchRequired
            }

            val branchUnavailable = !session.allBranches && activeBranch !in session.branchIds
            if (branchUnavailable) {
                publishLocked(now)
                return AttemptAcquisition.OriginalBranchUnavailable(activeBranch)
            }

            val created = PendingPaymentSlot(
                saleId = saleId,
                amount = canonicalAmount,
                amountText = canonicalText,
                paymentMode = paymentMode,
                branchId = activeBranch,
                idempotencyKey = UUID.randomUUID().toString(),
                createdAtEpochMs = now,
                inFlight = true,
                wasUncertain = false,
                reconciledNotRecorded = false,
            )
            slots[saleId] = created
            publishLocked(now)
            return AttemptAcquisition.Acquired(
                TrackedSalePaymentAttempt(
                    draft = created.toDraft(now),
                    branchId = created.branchId,
                    idempotencyKey = created.idempotencyKey,
                    sessionGeneration = gen,
                    wasPreviouslyUncertain = false,
                ),
            )
        }
    }

    fun beginReconciliation(saleId: String): ReconciliationStartResult {
        val (gen, _) = sessionVault.snapshotWithGeneration()
        val now = clock.nowEpochMs()
        synchronized(lock) {
            if (gen != trackedGeneration) {
                slots.clear()
                trackedGeneration = gen
                publishLocked(now)
                return ReconciliationStartResult.NotFound
            }
            val slot = slots[saleId] ?: return ReconciliationStartResult.NotFound
            if (slot.inFlight) return ReconciliationStartResult.InFlightElsewhere
            return ReconciliationStartResult.Ready(
                ReconciliationTarget(
                    saleId = slot.saleId,
                    idempotencyKey = slot.idempotencyKey,
                    sessionGeneration = gen,
                    isExpired = slot.isExpired(now),
                ),
            )
        }
    }

    fun applyReconciliationResult(
        expectedGeneration: Long,
        saleId: String,
        idempotencyKey: String,
        foundOnServer: Boolean,
    ): ReconciliationOutcome {
        val now = clock.nowEpochMs()
        synchronized(lock) {
            if (trackedGeneration != expectedGeneration) return ReconciliationOutcome.STALE
            val slot = slots[saleId] ?: return ReconciliationOutcome.STALE
            if (slot.idempotencyKey != idempotencyKey || slot.inFlight) return ReconciliationOutcome.STALE
            return if (foundOnServer) {
                slots.remove(saleId)
                publishLocked(now)
                ReconciliationOutcome.CONFIRMED_ON_SERVER
            } else if (slot.isExpired(now)) {
                slots.remove(saleId)
                publishLocked(now)
                ReconciliationOutcome.EXPIRED_AND_CLEARED
            } else {
                slot.reconciledNotRecorded = true
                publishLocked(now)
                ReconciliationOutcome.RECONCILED_NOT_RECORDED
            }
        }
    }

    fun discardRetry(saleId: String): DiscardPendingOutcome {
        val now = clock.nowEpochMs()
        synchronized(lock) {
            val slot = slots[saleId] ?: return DiscardPendingOutcome.NOT_FOUND
            if (slot.inFlight) return DiscardPendingOutcome.IN_FLIGHT
            if (!slot.reconciledNotRecorded) return DiscardPendingOutcome.UNRECONCILED
            slots.remove(saleId)
            publishLocked(now)
            return DiscardPendingOutcome.DISCARDED
        }
    }

    fun markSucceeded(expectedGeneration: Long, saleId: String, idempotencyKey: String) {
        val now = clock.nowEpochMs()
        synchronized(lock) {
            if (trackedGeneration != expectedGeneration) return
            val slot = slots[saleId] ?: return
            if (slot.idempotencyKey != idempotencyKey) return
            slots.remove(saleId)
            publishLocked(now)
        }
    }

    fun markFailedOrUncertain(
        expectedGeneration: Long,
        saleId: String,
        idempotencyKey: String,
        isDefinitivePreCommitRejection: Boolean,
    ) {
        val now = clock.nowEpochMs()
        synchronized(lock) {
            if (trackedGeneration != expectedGeneration) return
            val slot = slots[saleId] ?: return
            if (slot.idempotencyKey != idempotencyKey) return
            if (isDefinitivePreCommitRejection && !slot.wasUncertain) {
                slots.remove(saleId)
            } else {
                slot.inFlight = false
                slot.wasUncertain = true
                slot.reconciledNotRecorded = false
            }
            publishLocked(now)
        }
    }

    fun clearAll() {
        val now = clock.nowEpochMs()
        synchronized(lock) {
            if (slots.isNotEmpty()) {
                slots.clear()
                publishLocked(now)
            }
        }
    }

    private fun publishLocked(nowEpochMs: Long = clock.nowEpochMs()) {
        draftsState.value = slots.mapValues { (_, slot) -> slot.toDraft(nowEpochMs) }
    }

    companion object {
        /**
         * Strictly shorter than backend IdempotencyKeyPurgeJob's 7-day retention window so Android
         * stops offering exact retries before the server can purge the replay key.
         */
        const val SAFE_IDEMPOTENCY_WINDOW_MS: Long = 6L * 24L * 60L * 60L * 1000L
    }
}
