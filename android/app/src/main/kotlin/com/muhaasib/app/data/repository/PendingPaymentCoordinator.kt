package com.muhaasib.app.data.repository

import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.SystemClockProvider
import com.muhaasib.app.core.security.KeyValueVault
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.di.IoDispatcher
import com.muhaasib.app.ui.components.PendingPaymentDraft
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.math.BigDecimal
import java.util.UUID
import java.util.concurrent.atomic.AtomicLong
import javax.inject.Inject
import javax.inject.Singleton

data class TrackedSalePaymentAttempt(
    val draft: PendingPaymentDraft,
    val branchId: String,
    val idempotencyKey: String,
    val sessionGeneration: Long,
    val submissionToken: Long,
    val submissionRevision: Long,
    val wasPreviouslyUncertain: Boolean,
)

sealed interface AttemptAcquisition {
    data class Acquired(val attempt: TrackedSalePaymentAttempt) : AttemptAcquisition
    data class InFlightElsewhere(val draft: PendingPaymentDraft) : AttemptAcquisition
    data class ExpiredForReconciliation(val draft: PendingPaymentDraft) : AttemptAcquisition
    data class UnreconciledAttemptExists(val draft: PendingPaymentDraft) : AttemptAcquisition
    data class OriginalBranchUnavailable(val branchId: String) : AttemptAcquisition
    data object PersistenceFailed : AttemptAcquisition
    data object BranchRequired : AttemptAcquisition
    data object SessionRetired : AttemptAcquisition

    fun toBlockingApiError(): ApiError? = when (this) {
        is Acquired -> null
        is InFlightElsewhere -> ApiError(
            code = "payment_in_flight",
            message = "A payment attempt for this bill is currently in progress.",
        )
        is ExpiredForReconciliation -> ApiError(
            code = "payment_retry_expired",
            message = "This pending retry has passed the safe replay window. Tap Verify on Server to confirm or release it.",
        )
        is UnreconciledAttemptExists -> ApiError(
            code = "payment_reconciliation_required",
            message = "Verify the unconfirmed ₹${draft.amountText} (${draft.paymentMode}) attempt on the server before starting a different payment.",
        )
        is OriginalBranchUnavailable -> ApiError(
            code = "original_branch_unavailable",
            message = "Original branch ($branchId) is unavailable for this account. Switch back to that branch or ask an owner for access before retrying.",
        )
        PersistenceFailed -> ApiError(
            code = "payment_persistence_failed",
            message = "Could not securely save payment recovery state before sending. Please retry.",
        )
        BranchRequired -> ApiError(
            code = "branch_context_required",
            message = "Select an active branch before recording a payment.",
        )
        SessionRetired -> ApiError(
            code = "session_retired",
            message = "Session changed while preparing payment. Please try again.",
        )
    }
}

data class ReconciliationTarget(
    val saleId: String,
    val idempotencyKey: String,
    val sessionGeneration: Long,
    val submissionToken: Long,
    val submissionRevision: Long,
    val isExpired: Boolean,
)

sealed interface ReconciliationStartResult {
    data class Ready(val target: ReconciliationTarget) : ReconciliationStartResult
    data object InFlightElsewhere : ReconciliationStartResult
    data object NotFound : ReconciliationStartResult
}

enum class ReconciliationOutcome {
    CONFIRMED_ON_SERVER,
    ABORTED_AND_CLEARED,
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
            message = "Tap Verify on Server to resolve the unconfirmed payment attempt.",
        )
    }
}

@Serializable
private data class PersistedPendingPaymentRecord(
    val serverBaseUrl: String,
    val tenantId: String,
    val userId: String,
    val saleId: String,
    val amountText: String,
    val paymentMode: String,
    val branchId: String,
    val idempotencyKey: String,
    val createdAtEpochMs: Long,
    val createdAtElapsedMs: Long? = null,
    val submissionRevision: Long = 1L,
)

@Serializable
private data class PersistedSettledPaymentTombstone(
    val serverBaseUrl: String,
    val tenantId: String,
    val userId: String,
    val saleId: String,
    val idempotencyKey: String,
    val submissionRevision: Long = 1L,
)

private data class PendingPaymentSlot(
    val serverBaseUrl: String,
    val tenantId: String,
    val userId: String,
    val saleId: String,
    val amount: BigDecimal,
    val amountText: String,
    val paymentMode: String,
    val branchId: String,
    val idempotencyKey: String,
    val createdAtEpochMs: Long,
    val createdAtElapsedMs: Long?,
    var submissionRevision: Long = 1L,
    var activeSubmissionToken: Long? = null,
    var wasUncertain: Boolean = false,
    var isSettledPendingFlush: Boolean = false,
) {
    val inFlight: Boolean
        get() = !isSettledPendingFlush && activeSubmissionToken != null

    fun isExpired(nowEpochMs: Long, nowElapsedMs: Long): Boolean {
        val elapsedExpired = createdAtElapsedMs != null &&
            (nowElapsedMs - createdAtElapsedMs >= PendingPaymentCoordinator.SAFE_IDEMPOTENCY_WINDOW_MS)
        val wallExpired = nowEpochMs - createdAtEpochMs >= PendingPaymentCoordinator.SAFE_IDEMPOTENCY_WINDOW_MS
        return elapsedExpired || wallExpired
    }

    fun toDraft(nowEpochMs: Long, nowElapsedMs: Long): PendingPaymentDraft = PendingPaymentDraft(
        saleId = saleId,
        amountText = amountText,
        paymentMode = paymentMode,
        isInFlight = inFlight,
        isExpired = isExpired(nowEpochMs, nowElapsedMs),
    )

    fun toPersistedRecord(): PersistedPendingPaymentRecord = PersistedPendingPaymentRecord(
        serverBaseUrl = serverBaseUrl,
        tenantId = tenantId,
        userId = userId,
        saleId = saleId,
        amountText = amountText,
        paymentMode = paymentMode,
        branchId = branchId,
        idempotencyKey = idempotencyKey,
        createdAtEpochMs = createdAtEpochMs,
        createdAtElapsedMs = createdAtElapsedMs,
        submissionRevision = submissionRevision,
    )

    fun toTombstone(): PersistedSettledPaymentTombstone = PersistedSettledPaymentTombstone(
        serverBaseUrl = serverBaseUrl,
        tenantId = tenantId,
        userId = userId,
        saleId = saleId,
        idempotencyKey = idempotencyKey,
        submissionRevision = submissionRevision,
    )
}

/**
 * Session-scoped and disk-backed coordinator shared across Customers and Sales tabs so unresolved
 * bill payment intents persist across process restarts (restoring as uncertain, not in-flight),
 * preserve their Idempotency-Key, canonical amount, mode, and original explicit branch, guard
 * active requests with token ownership + cancellation recovery, enforce server-fenced Verify
 * reconciliation before clearing, and use monotonic + wall-clock expiry before 7-day key purge.
 */
@Singleton
class PendingPaymentCoordinator @Inject constructor(
    private val sessionVault: SessionVault,
    private val clock: ClockProvider = SystemClockProvider(),
    private val vault: KeyValueVault,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }
    private val lock = Any()
    private val coordinatorScope = CoroutineScope(SupervisorJob() + ioDispatcher)
    private val pendingRefreshGeneration = AtomicLong(-1L)
    private var trackedGeneration: Long = -1L
    private var initializedForSession: StoredSession? = null
    private var nextTokenCounter: Long = 1L
    private val slots = linkedMapOf<String, PendingPaymentSlot>()

    private data class DraftSnapshot(
        val trackedGeneration: Long = -1L,
        val drafts: Map<String, PendingPaymentDraft> = emptyMap(),
    )

    private val draftsState = MutableStateFlow(DraftSnapshot())

    init {
        synchronized(lock) {
            syncSessionStateLocked()
        }
    }

    fun observePendingDrafts(): Flow<Map<String, PendingPaymentDraft>> =
        combine(draftsState, sessionVault.generationFlow) { snapshot, gen ->
            if (gen != snapshot.trackedGeneration) {
                if (pendingRefreshGeneration.compareAndSet(-1L, gen)) {
                    coordinatorScope.launch { refreshExpiry() }
                }
                emptyMap()
            } else {
                snapshot.drafts
            }
        }

    suspend fun refreshExpiryOffMain() = withContext(ioDispatcher) {
        refreshExpiry()
    }

    fun refreshExpiry() {
        val nowEpoch = clock.nowEpochMs()
        val nowElapsed = clock.elapsedRealtimeMs()
        synchronized(lock) {
            pendingRefreshGeneration.set(-1L)
            val (_, session) = syncSessionStateLocked(nowEpoch, nowElapsed)
            flushSettledPendingSlotsLocked(session)
            publishLocked(nowEpoch, nowElapsed)
        }
    }

    fun retryPendingDiskFlush(): Boolean {
        val nowEpoch = clock.nowEpochMs()
        val nowElapsed = clock.elapsedRealtimeMs()
        synchronized(lock) {
            val (_, session) = syncSessionStateLocked(nowEpoch, nowElapsed)
            val flushed = flushSettledPendingSlotsLocked(session)
            publishLocked(nowEpoch, nowElapsed)
            return flushed
        }
    }

    suspend fun acquireAttemptOffMain(
        expectedGeneration: Long,
        saleId: String,
        canonicalAmount: BigDecimal,
        paymentMode: String,
    ): AttemptAcquisition = withContext(ioDispatcher) {
        acquireAttempt(expectedGeneration, saleId, canonicalAmount, paymentMode)
    }

    fun acquireAttempt(
        expectedGeneration: Long,
        saleId: String,
        canonicalAmount: BigDecimal,
        paymentMode: String,
    ): AttemptAcquisition {
        val nowEpoch = clock.nowEpochMs()
        val nowElapsed = clock.elapsedRealtimeMs()
        val canonicalText = canonicalAmount.toPlainString()
        synchronized(lock) {
            val (gen, session) = syncSessionStateLocked(nowEpoch, nowElapsed)
            if (expectedGeneration <= 0L || gen != expectedGeneration || session == null) {
                publishLocked(nowEpoch, nowElapsed)
                return AttemptAcquisition.SessionRetired
            }
            flushSettledPendingSlotsLocked(session)
            val existing = slots[saleId]
            if (existing != null) {
                if (existing.isSettledPendingFlush) {
                    publishLocked(nowEpoch, nowElapsed)
                    return AttemptAcquisition.PersistenceFailed
                }
                if (existing.inFlight) {
                    publishLocked(nowEpoch, nowElapsed)
                    return AttemptAcquisition.InFlightElsewhere(existing.toDraft(nowEpoch, nowElapsed))
                }
                if (existing.isExpired(nowEpoch, nowElapsed)) {
                    publishLocked(nowEpoch, nowElapsed)
                    return AttemptAcquisition.ExpiredForReconciliation(existing.toDraft(nowEpoch, nowElapsed))
                }
                val samePayload = existing.amount.compareTo(canonicalAmount) == 0 && existing.paymentMode == paymentMode
                if (!samePayload) {
                    publishLocked(nowEpoch, nowElapsed)
                    return AttemptAcquisition.UnreconciledAttemptExists(existing.toDraft(nowEpoch, nowElapsed))
                }
                if (!session.allBranches && existing.branchId !in session.branchIds) {
                    publishLocked(nowEpoch, nowElapsed)
                    return AttemptAcquisition.OriginalBranchUnavailable(existing.branchId)
                }
                val prevRevision = existing.submissionRevision
                val prevToken = existing.activeSubmissionToken
                val token = nextTokenCounter++
                existing.submissionRevision += 1L
                existing.activeSubmissionToken = token
                if (!persistSlotsForSessionLocked(session)) {
                    existing.submissionRevision = prevRevision
                    existing.activeSubmissionToken = prevToken
                    publishLocked(nowEpoch, nowElapsed)
                    return AttemptAcquisition.PersistenceFailed
                }
                val draft = existing.toDraft(nowEpoch, nowElapsed)
                publishLocked(nowEpoch, nowElapsed)
                return AttemptAcquisition.Acquired(
                    TrackedSalePaymentAttempt(
                        draft = draft,
                        branchId = existing.branchId,
                        idempotencyKey = existing.idempotencyKey,
                        sessionGeneration = gen,
                        submissionToken = token,
                        submissionRevision = existing.submissionRevision,
                        wasPreviouslyUncertain = existing.wasUncertain,
                    ),
                )
            }

            val activeBranch = session.activeBranchId?.trim()?.takeIf { it.isNotEmpty() }
            if (activeBranch == null) {
                publishLocked(nowEpoch, nowElapsed)
                return AttemptAcquisition.BranchRequired
            }

            val token = nextTokenCounter++
            val slot = PendingPaymentSlot(
                serverBaseUrl = normalizedSessionServer(session),
                tenantId = session.tenantId,
                userId = session.userId,
                saleId = saleId,
                amount = canonicalAmount,
                amountText = canonicalText,
                paymentMode = paymentMode,
                branchId = activeBranch,
                idempotencyKey = UUID.randomUUID().toString(),
                createdAtEpochMs = nowEpoch,
                createdAtElapsedMs = nowElapsed,
                submissionRevision = 1L,
                activeSubmissionToken = token,
                wasUncertain = false,
            )
            slots[saleId] = slot
            // Durably commit unresolved attempt to EncryptedSharedPreferences BEFORE first HTTP POST fires.
            if (!persistSlotsForSessionLocked(session)) {
                slots.remove(saleId)
                publishLocked(nowEpoch, nowElapsed)
                return AttemptAcquisition.PersistenceFailed
            }
            val draft = slot.toDraft(nowEpoch, nowElapsed)
            publishLocked(nowEpoch, nowElapsed)
            return AttemptAcquisition.Acquired(
                TrackedSalePaymentAttempt(
                    draft = draft,
                    branchId = slot.branchId,
                    idempotencyKey = slot.idempotencyKey,
                    sessionGeneration = gen,
                    submissionToken = token,
                    submissionRevision = slot.submissionRevision,
                    wasPreviouslyUncertain = false,
                ),
            )
        }
    }

    suspend fun beginReconciliationOffMain(
        expectedGeneration: Long,
        saleId: String,
    ): ReconciliationStartResult = withContext(ioDispatcher) {
        beginReconciliation(expectedGeneration, saleId)
    }

    fun beginReconciliation(expectedGeneration: Long, saleId: String): ReconciliationStartResult {
        val nowEpoch = clock.nowEpochMs()
        val nowElapsed = clock.elapsedRealtimeMs()
        synchronized(lock) {
            val (gen, session) = syncSessionStateLocked(nowEpoch, nowElapsed)
            if (expectedGeneration <= 0L || gen != expectedGeneration || session == null) {
                return ReconciliationStartResult.NotFound
            }
            flushSettledPendingSlotsLocked(session)
            val slot = slots[saleId]?.takeUnless { it.isSettledPendingFlush } ?: return ReconciliationStartResult.NotFound
            if (slot.inFlight) {
                publishLocked(nowEpoch, nowElapsed)
                return ReconciliationStartResult.InFlightElsewhere
            }
            val token = nextTokenCounter++
            slot.activeSubmissionToken = token
            publishLocked(nowEpoch, nowElapsed)
            return ReconciliationStartResult.Ready(
                ReconciliationTarget(
                    saleId = saleId,
                    idempotencyKey = slot.idempotencyKey,
                    sessionGeneration = gen,
                    submissionToken = token,
                    submissionRevision = slot.submissionRevision,
                    isExpired = slot.isExpired(nowEpoch, nowElapsed),
                ),
            )
        }
    }

    suspend fun applyReconciliationResultOffMain(
        expectedGeneration: Long,
        saleId: String,
        idempotencyKey: String,
        expectedToken: Long,
        expectedRevision: Long,
        committedOnServer: Boolean?,
    ): ReconciliationOutcome = withContext(ioDispatcher + NonCancellable) {
        applyReconciliationResult(
            expectedGeneration = expectedGeneration,
            saleId = saleId,
            idempotencyKey = idempotencyKey,
            expectedToken = expectedToken,
            expectedRevision = expectedRevision,
            committedOnServer = committedOnServer,
        )
    }

    fun applyReconciliationResult(
        expectedGeneration: Long,
        saleId: String,
        idempotencyKey: String,
        expectedToken: Long,
        expectedRevision: Long,
        committedOnServer: Boolean?,
    ): ReconciliationOutcome {
        val nowEpoch = clock.nowEpochMs()
        val nowElapsed = clock.elapsedRealtimeMs()
        synchronized(lock) {
            val (_, session) = syncSessionStateLocked(nowEpoch, nowElapsed)
            if (trackedGeneration != expectedGeneration) return ReconciliationOutcome.STALE
            val slot = slots[saleId]?.takeUnless { it.isSettledPendingFlush } ?: return ReconciliationOutcome.STALE
            if (slot.idempotencyKey != idempotencyKey || slot.submissionRevision != expectedRevision) {
                return ReconciliationOutcome.STALE
            }
            if (slot.activeSubmissionToken != expectedToken) {
                return ReconciliationOutcome.STALE
            }
            if (committedOnServer == null) {
                slot.activeSubmissionToken = null
                slot.wasUncertain = true
                publishLocked(nowEpoch, nowElapsed)
                return ReconciliationOutcome.STALE
            }
            val wasExpired = slot.isExpired(nowEpoch, nowElapsed)
            slot.activeSubmissionToken = null
            slot.isSettledPendingFlush = true
            flushSettledPendingSlotsLocked(session)
            publishLocked(nowEpoch, nowElapsed)
            return when {
                committedOnServer -> ReconciliationOutcome.CONFIRMED_ON_SERVER
                wasExpired -> ReconciliationOutcome.EXPIRED_AND_CLEARED
                else -> ReconciliationOutcome.ABORTED_AND_CLEARED
            }
        }
    }

    fun releaseAbandonedInFlightAsync(
        expectedGeneration: Long,
        saleId: String,
        idempotencyKey: String,
        submissionToken: Long,
    ): Job = coordinatorScope.launch(NonCancellable) {
        releaseAbandonedInFlight(expectedGeneration, saleId, idempotencyKey, submissionToken)
    }

    suspend fun releaseAbandonedInFlightOffMain(
        expectedGeneration: Long,
        saleId: String,
        idempotencyKey: String,
        submissionToken: Long,
    ) = withContext(ioDispatcher + NonCancellable) {
        releaseAbandonedInFlight(expectedGeneration, saleId, idempotencyKey, submissionToken)
    }

    fun releaseAbandonedInFlight(
        expectedGeneration: Long,
        saleId: String,
        idempotencyKey: String,
        submissionToken: Long,
    ) {
        val nowEpoch = clock.nowEpochMs()
        val nowElapsed = clock.elapsedRealtimeMs()
        synchronized(lock) {
            val (_, session) = syncSessionStateLocked(nowEpoch, nowElapsed)
            if (trackedGeneration != expectedGeneration) return
            val slot = slots[saleId]?.takeUnless { it.isSettledPendingFlush } ?: return
            if (slot.idempotencyKey != idempotencyKey || slot.activeSubmissionToken != submissionToken) return
            slot.activeSubmissionToken = null
            slot.wasUncertain = true
            persistSlotsForSessionLocked(session)
            publishLocked(nowEpoch, nowElapsed)
        }
    }

    fun discardRetry(saleId: String): DiscardPendingOutcome {
        val currentGen = sessionVault.snapshotWithGeneration().first
        val snapshot = draftsState.value
        if (snapshot.trackedGeneration != currentGen) return DiscardPendingOutcome.NOT_FOUND
        val draft = snapshot.drafts[saleId] ?: return DiscardPendingOutcome.NOT_FOUND
        return if (draft.isInFlight) DiscardPendingOutcome.IN_FLIGHT else DiscardPendingOutcome.UNRECONCILED
    }

    suspend fun markSucceededOffMain(
        expectedGeneration: Long,
        saleId: String,
        idempotencyKey: String,
        submissionToken: Long,
    ) = withContext(ioDispatcher + NonCancellable) {
        markSucceeded(expectedGeneration, saleId, idempotencyKey, submissionToken)
    }

    fun markSucceeded(
        expectedGeneration: Long,
        saleId: String,
        idempotencyKey: String,
        submissionToken: Long,
    ) {
        val nowEpoch = clock.nowEpochMs()
        val nowElapsed = clock.elapsedRealtimeMs()
        synchronized(lock) {
            val (_, session) = syncSessionStateLocked(nowEpoch, nowElapsed)
            if (trackedGeneration != expectedGeneration) return
            val slot = slots[saleId]?.takeUnless { it.isSettledPendingFlush } ?: return
            if (slot.idempotencyKey != idempotencyKey || slot.activeSubmissionToken != submissionToken) return
            slot.activeSubmissionToken = null
            slot.isSettledPendingFlush = true
            flushSettledPendingSlotsLocked(session)
            publishLocked(nowEpoch, nowElapsed)
        }
    }

    suspend fun markFailedOrUncertainOffMain(
        expectedGeneration: Long,
        saleId: String,
        idempotencyKey: String,
        submissionToken: Long,
        isDefinitivePreCommitRejection: Boolean,
    ) = withContext(ioDispatcher + NonCancellable) {
        markFailedOrUncertain(
            expectedGeneration = expectedGeneration,
            saleId = saleId,
            idempotencyKey = idempotencyKey,
            submissionToken = submissionToken,
            isDefinitivePreCommitRejection = isDefinitivePreCommitRejection,
        )
    }

    fun markFailedOrUncertain(
        expectedGeneration: Long,
        saleId: String,
        idempotencyKey: String,
        submissionToken: Long,
        isDefinitivePreCommitRejection: Boolean,
    ) {
        val nowEpoch = clock.nowEpochMs()
        val nowElapsed = clock.elapsedRealtimeMs()
        synchronized(lock) {
            val (_, session) = syncSessionStateLocked(nowEpoch, nowElapsed)
            if (trackedGeneration != expectedGeneration) return
            val slot = slots[saleId]?.takeUnless { it.isSettledPendingFlush } ?: return
            if (slot.idempotencyKey != idempotencyKey || slot.activeSubmissionToken != submissionToken) return
            if (isDefinitivePreCommitRejection && !slot.wasUncertain) {
                slot.activeSubmissionToken = null
                slot.isSettledPendingFlush = true
                flushSettledPendingSlotsLocked(session)
            } else {
                slot.activeSubmissionToken = null
                slot.wasUncertain = true
                persistSlotsForSessionLocked(session)
            }
            publishLocked(nowEpoch, nowElapsed)
        }
    }

    fun clearAll() {
        val nowEpoch = clock.nowEpochMs()
        val nowElapsed = clock.elapsedRealtimeMs()
        synchronized(lock) {
            val (_, session) = syncSessionStateLocked(nowEpoch, nowElapsed)
            if (slots.isNotEmpty()) {
                slots.values.forEach {
                    it.activeSubmissionToken = null
                    it.isSettledPendingFlush = true
                }
                flushSettledPendingSlotsLocked(session)
                publishLocked(nowEpoch, nowElapsed)
            }
        }
    }

    private fun syncSessionStateLocked(
        nowEpochMs: Long = clock.nowEpochMs(),
        nowElapsedMs: Long = clock.elapsedRealtimeMs(),
    ): Pair<Long, StoredSession?> {
        val (gen, session) = sessionVault.snapshotWithGeneration()
        val accountChanged = session != null && initializedForSession?.let {
            normalizedSessionServer(it) != normalizedSessionServer(session) ||
                it.tenantId != session.tenantId ||
                it.userId != session.userId
        } == true
        if (gen != trackedGeneration || accountChanged) {
            slots.clear()
            trackedGeneration = gen
            initializedForSession = session
            if (session != null) {
                val targetServer = normalizedSessionServer(session)
                val settledTombstones = readPersistedTombstonesLocked()
                    .filter { rec ->
                        matchesAccount(
                            rec.serverBaseUrl,
                            rec.tenantId,
                            rec.userId,
                            targetServer,
                            session.tenantId,
                            session.userId,
                        )
                    }
                    .associateBy { it.saleId to it.idempotencyKey }
                readPersistedRecordsLocked()
                    .filter { rec ->
                        matchesAccount(
                            rec.serverBaseUrl,
                            rec.tenantId,
                            rec.userId,
                            targetServer,
                            session.tenantId,
                            session.userId,
                        )
                    }
                    .forEach { rec ->
                        val parsedAmount = runCatching { BigDecimal(rec.amountText) }.getOrNull()
                        if (parsedAmount != null && parsedAmount > BigDecimal.ZERO) {
                            val isSettled = settledTombstones.containsKey(rec.saleId to rec.idempotencyKey)
                            // Keep monotonic elapsed origin across same-boot process restarts; if device rebooted
                            // (nowElapsedMs < savedElapsed), fall back cleanly to wall-clock createdAtEpochMs.
                            val restoredElapsedMs = rec.createdAtElapsedMs?.takeIf { nowElapsedMs >= it }
                            slots[rec.saleId] = PendingPaymentSlot(
                                serverBaseUrl = targetServer,
                                tenantId = rec.tenantId,
                                userId = rec.userId,
                                saleId = rec.saleId,
                                amount = parsedAmount,
                                amountText = rec.amountText,
                                paymentMode = rec.paymentMode,
                                branchId = rec.branchId,
                                idempotencyKey = rec.idempotencyKey,
                                createdAtEpochMs = rec.createdAtEpochMs,
                                createdAtElapsedMs = restoredElapsedMs,
                                submissionRevision = rec.submissionRevision.coerceAtLeast(1L),
                                activeSubmissionToken = null,
                                wasUncertain = !isSettled,
                                isSettledPendingFlush = isSettled,
                            )
                        }
                    }
            }
            publishLocked(nowEpochMs, nowElapsedMs)
        }
        return gen to session
    }

    private fun readPersistedRecordsLocked(): List<PersistedPendingPaymentRecord> {
        val raw = vault.getString(KEY_PENDING_PAYMENTS) ?: return emptyList()
        return runCatching { json.decodeFromString<List<PersistedPendingPaymentRecord>>(raw) }
            .getOrDefault(emptyList())
    }

    private fun readPersistedTombstonesLocked(): List<PersistedSettledPaymentTombstone> {
        val raw = vault.getString(KEY_SETTLED_PAYMENT_TOMBSTONES) ?: return emptyList()
        return runCatching { json.decodeFromString<List<PersistedSettledPaymentTombstone>>(raw) }
            .getOrDefault(emptyList())
    }

    private fun flushSettledPendingSlotsLocked(session: StoredSession?): Boolean {
        val settledSlots = slots.values.filter { it.isSettledPendingFlush }
        val target = session ?: initializedForSession
        if (settledSlots.isEmpty()) {
            clearSettledTombstonesForAccountLocked(target)
            return true
        }
        return if (persistSlotsAndClearTombstonesLocked(session, target)) {
            slots.entries.removeAll { it.value.isSettledPendingFlush }
            true
        } else {
            // Note: persistSettledTombstonesLocked may also fail under storage-wide write failure;
            // in-memory slots stay marked isSettledPendingFlush until recovery, and a cold restart
            // from the last durable pending record retains the original idempotencyKey for safe Verify reconciliation.
            persistSettledTombstonesLocked(target, settledSlots)
            false
        }
    }

    private fun persistSlotsAndClearTombstonesLocked(
        session: StoredSession?,
        target: StoredSession?,
    ): Boolean {
        val account = session ?: target ?: return false
        val targetServer = normalizedSessionServer(account)
        val preservedOthers = readPersistedRecordsLocked().filterNot { rec ->
            matchesAccount(rec.serverBaseUrl, rec.tenantId, rec.userId, targetServer, account.tenantId, account.userId)
        }
        val activeRecords = slots.values
            .filterNot { it.isSettledPendingFlush }
            .map { it.toPersistedRecord() }
        val combinedRecords = preservedOthers + activeRecords

        val rawTombstones = vault.getString(KEY_SETTLED_PAYMENT_TOMBSTONES)
        val existingTombstones = if (rawTombstones != null) {
            runCatching { json.decodeFromString<List<PersistedSettledPaymentTombstone>>(rawTombstones) }
                .getOrDefault(emptyList())
        } else {
            emptyList()
        }
        val remainingTombstones = existingTombstones.filterNot { rec ->
            matchesAccount(rec.serverBaseUrl, rec.tenantId, rec.userId, targetServer, account.tenantId, account.userId)
        }
        val tombstoneChanged = rawTombstones != null && remainingTombstones.size != existingTombstones.size
        val puts = buildMap {
            if (combinedRecords.isNotEmpty()) put(KEY_PENDING_PAYMENTS, json.encodeToString(combinedRecords))
            if (tombstoneChanged && remainingTombstones.isNotEmpty()) {
                put(KEY_SETTLED_PAYMENT_TOMBSTONES, json.encodeToString(remainingTombstones))
            }
        }
        val removes = buildSet {
            if (combinedRecords.isEmpty()) add(KEY_PENDING_PAYMENTS)
            if (rawTombstones != null && remainingTombstones.isEmpty()) add(KEY_SETTLED_PAYMENT_TOMBSTONES)
        }
        if (vault.commitBatch(puts = puts, removes = removes)) {
            return true
        }
        if (combinedRecords.isEmpty()) {
            val fallbackPuts = buildMap {
                put(KEY_PENDING_PAYMENTS, "[]")
                if (tombstoneChanged && remainingTombstones.isNotEmpty()) {
                    put(KEY_SETTLED_PAYMENT_TOMBSTONES, json.encodeToString(remainingTombstones))
                }
            }
            val fallbackRemoves = buildSet {
                if (rawTombstones != null && remainingTombstones.isEmpty()) add(KEY_SETTLED_PAYMENT_TOMBSTONES)
            }
            if (vault.commitBatch(puts = fallbackPuts, removes = fallbackRemoves)) {
                return true
            }
        }
        return false
    }

    private fun persistSlotsForSessionLocked(session: StoredSession?): Boolean {
        val target = session ?: initializedForSession ?: return false
        val targetServer = normalizedSessionServer(target)
        val preservedOthers = readPersistedRecordsLocked().filterNot { rec ->
            matchesAccount(rec.serverBaseUrl, rec.tenantId, rec.userId, targetServer, target.tenantId, target.userId)
        }
        val activeRecords = slots.values
            .filterNot { it.isSettledPendingFlush }
            .map { it.toPersistedRecord() }
        val combined = preservedOthers + activeRecords
        return if (combined.isEmpty()) {
            vault.remove(KEY_PENDING_PAYMENTS) || vault.putStringSync(KEY_PENDING_PAYMENTS, "[]")
        } else {
            vault.putStringSync(KEY_PENDING_PAYMENTS, json.encodeToString(combined))
        }
    }

    private fun persistSettledTombstonesLocked(
        target: StoredSession?,
        settledSlots: List<PendingPaymentSlot>,
    ): Boolean {
        if (target == null) return false
        val targetServer = normalizedSessionServer(target)
        val preservedOthers = readPersistedTombstonesLocked().filterNot { rec ->
            matchesAccount(rec.serverBaseUrl, rec.tenantId, rec.userId, targetServer, target.tenantId, target.userId)
        }
        val combined = preservedOthers + settledSlots.map { it.toTombstone() }
        return vault.putStringSync(KEY_SETTLED_PAYMENT_TOMBSTONES, json.encodeToString(combined))
    }

    private fun clearSettledTombstonesForAccountLocked(target: StoredSession?) {
        if (target == null) return
        val raw = vault.getString(KEY_SETTLED_PAYMENT_TOMBSTONES) ?: return
        val existing = runCatching { json.decodeFromString<List<PersistedSettledPaymentTombstone>>(raw) }
            .getOrDefault(emptyList())
        val targetServer = normalizedSessionServer(target)
        val remaining = existing.filterNot { rec ->
            matchesAccount(rec.serverBaseUrl, rec.tenantId, rec.userId, targetServer, target.tenantId, target.userId)
        }
        if (existing.isNotEmpty() && remaining.size == existing.size) return
        if (remaining.isEmpty()) {
            vault.remove(KEY_SETTLED_PAYMENT_TOMBSTONES) ||
                vault.putStringSync(KEY_SETTLED_PAYMENT_TOMBSTONES, "[]")
        } else {
            vault.putStringSync(KEY_SETTLED_PAYMENT_TOMBSTONES, json.encodeToString(remaining))
        }
    }

    private fun matchesAccount(
        recordServer: String,
        recordTenantId: String,
        recordUserId: String,
        targetCanonicalServer: String,
        targetTenantId: String,
        targetUserId: String,
    ): Boolean =
        recordTenantId == targetTenantId &&
            recordUserId == targetUserId &&
            SessionVault.canonicalEndpointKey(recordServer) == targetCanonicalServer

    private fun normalizedSessionServer(session: StoredSession): String =
        SessionVault.canonicalEndpointKey(session.serverBaseUrl.ifBlank { sessionVault.getServerBaseUrl() })

    private fun publishLocked(
        nowEpochMs: Long = clock.nowEpochMs(),
        nowElapsedMs: Long = clock.elapsedRealtimeMs(),
    ) {
        draftsState.value = DraftSnapshot(
            trackedGeneration = trackedGeneration,
            drafts = slots.filterValues { !it.isSettledPendingFlush }
                .mapValues { (_, slot) -> slot.toDraft(nowEpochMs, nowElapsedMs) },
        )
    }

    companion object {
        private const val KEY_PENDING_PAYMENTS = "pending_payments_v1"
        private const val KEY_SETTLED_PAYMENT_TOMBSTONES = "pending_settled_payment_tombstones_v1"

        /**
         * Strictly shorter than backend IdempotencyKeyPurgeJob's 7-day retention window so Android
         * stops offering exact retries before the server can purge the replay key.
         */
        const val SAFE_IDEMPOTENCY_WINDOW_MS: Long = 6L * 24L * 60L * 60L * 1000L
    }
}
