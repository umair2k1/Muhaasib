package com.muhaasib.app.core.update

import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Shared admission boundary coordinating local transactional writes (POS checkout, quick customer
 * creation), offline outbox sync batches, and in-app updater installer handoff.
 *
 * State is owned by the work itself rather than route composition, so navigating away from POS
 * never drops an active checkout guard, and [tryRunIfIdle] executes the final idle check
 * and installer handoff under the same [admissionMutex] used when sync and checkout enter.
 */
@Singleton
class ActiveWriteCoordinator @Inject constructor() {
    private val admissionMutex = Mutex()
    private var activeLocalWrites: Int = 0
    private var activeSyncRuns: Int = 0

    private val _hasActiveWork = MutableStateFlow(false)
    val hasActiveWork: StateFlow<Boolean> = _hasActiveWork.asStateFlow()

    suspend fun <T> withLocalWrite(block: suspend () -> T): T {
        admissionMutex.withLock {
            activeLocalWrites += 1
            publishState()
        }
        return try {
            block()
        } finally {
            withContext(NonCancellable) {
                admissionMutex.withLock {
                    activeLocalWrites = (activeLocalWrites - 1).coerceAtLeast(0)
                    publishState()
                }
            }
        }
    }

    suspend fun <T> withSyncRun(block: suspend () -> T): T {
        admissionMutex.withLock {
            activeSyncRuns += 1
            publishState()
        }
        return try {
            block()
        } finally {
            withContext(NonCancellable) {
                admissionMutex.withLock {
                    activeSyncRuns = (activeSyncRuns - 1).coerceAtLeast(0)
                    publishState()
                }
            }
        }
    }

    suspend fun isBusy(additionalBusyCheck: suspend () -> Boolean = { false }): Boolean {
        return admissionMutex.withLock {
            activeLocalWrites > 0 || activeSyncRuns > 0
        } || runCatching { additionalBusyCheck() }.getOrDefault(true)
    }

    /**
     * Atomically verifies no local write, active sync run, or [additionalBusyCheck] (fail-closed
     * if it throws) is active, and runs [action] while holding [admissionMutex] so neither sync
     * nor checkout can enter between the final check and launching Android's package installer.
     */
    suspend fun <T> tryRunIfIdle(
        additionalBusyCheck: suspend () -> Boolean = { false },
        onBusy: suspend () -> T,
        action: suspend () -> T,
    ): T = admissionMutex.withLock {
        if (activeLocalWrites > 0 || activeSyncRuns > 0) {
            return@withLock onBusy()
        }
        val extraBusy = runCatching { additionalBusyCheck() }.getOrDefault(true)
        if (extraBusy) {
            return@withLock onBusy()
        }
        action()
    }

    private fun publishState() {
        _hasActiveWork.value = activeLocalWrites > 0 || activeSyncRuns > 0
    }

    internal suspend fun <T> withAdmissionLockForTesting(block: suspend () -> T): T =
        admissionMutex.withLock { block() }
}
