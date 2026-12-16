package com.muhaasib.app.data.repository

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
    val branchId: String?,
    val idempotencyKey: String,
    val sessionGeneration: Long,
    val originalBranchUnavailable: Boolean = false,
)

private data class PendingPaymentSlot(
    val saleId: String,
    val amount: BigDecimal,
    val amountText: String,
    val paymentMode: String,
    val branchId: String?,
    val idempotencyKey: String,
) {
    fun toDraft(): PendingPaymentDraft = PendingPaymentDraft(
        saleId = saleId,
        amountText = amountText,
        paymentMode = paymentMode,
    )
}

/**
 * Session-scoped coordinator shared across Customers and Sales tabs so unresolved bill payment
 * intents (keyed per saleId) preserve their Idempotency-Key, canonical amount, mode, and original
 * request branch across uncertain failures and tab/branch switches, without cross-session leakage.
 */
@Singleton
class PendingPaymentCoordinator @Inject constructor(
    private val sessionVault: SessionVault,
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

    fun acquireAttempt(
        saleId: String,
        canonicalAmount: BigDecimal,
        paymentMode: String,
    ): TrackedSalePaymentAttempt {
        val (gen, session) = sessionVault.snapshotWithGeneration()
        val canonicalText = canonicalAmount.toPlainString()
        synchronized(lock) {
            if (gen != trackedGeneration) {
                slots.clear()
                trackedGeneration = gen
            }
            val existing = slots[saleId]
            val slot = if (existing != null
                && existing.amount.compareTo(canonicalAmount) == 0
                && existing.paymentMode == paymentMode
            ) {
                existing
            } else {
                PendingPaymentSlot(
                    saleId = saleId,
                    amount = canonicalAmount,
                    amountText = canonicalText,
                    paymentMode = paymentMode,
                    branchId = session?.activeBranchId?.takeIf { it.isNotBlank() },
                    idempotencyKey = UUID.randomUUID().toString(),
                ).also { slots[saleId] = it }
            }
            publishLocked()
            val branchUnavailable = session != null
                && !session.allBranches
                && slot.branchId != null
                && slot.branchId !in session.branchIds
            return TrackedSalePaymentAttempt(
                draft = slot.toDraft(),
                branchId = slot.branchId,
                idempotencyKey = slot.idempotencyKey,
                sessionGeneration = gen,
                originalBranchUnavailable = branchUnavailable,
            )
        }
    }

    fun discardRetry(saleId: String) {
        synchronized(lock) {
            if (slots.remove(saleId) != null) {
                publishLocked()
            }
        }
    }

    fun markSucceeded(expectedGeneration: Long, saleId: String) {
        synchronized(lock) {
            if (trackedGeneration != expectedGeneration) return
            if (slots.remove(saleId) != null) {
                publishLocked()
            }
        }
    }

    fun clearAll() {
        synchronized(lock) {
            if (slots.isNotEmpty()) {
                slots.clear()
                publishLocked()
            }
        }
    }

    private fun publishLocked() {
        draftsState.value = slots.mapValues { (_, slot) -> slot.toDraft() }
    }
}
