package com.muhaasib.app.data.realtime

import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.RealtimeConnectionState
import com.muhaasib.app.core.network.RealtimeRefreshClient
import com.muhaasib.app.core.network.RealtimeStreamEvent
import com.muhaasib.app.data.offline.OfflineSyncScheduler
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.PosAndSalesRepository
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.math.min

/**
 * Lifecycle-aware coordinator connecting authenticated foreground devices to the server SSE
 * refresh stream, integrating with §17.4 foreground sync on connectivity return, enforcing
 * authoritative re-fetch on reconnect (invariant 22), retrying only failed scopes with backoff,
 * and falling back to periodic polling when push is unavailable.
 */
@Singleton
class RealtimeSyncCoordinator @Inject constructor(
    private val authRepository: AuthRepository,
    private val catalogueRepository: CatalogueAndInventoryRepository,
    private val customerRepository: CustomerRepository,
    private val posAndSalesRepository: PosAndSalesRepository,
    private val networkMonitor: NetworkMonitor,
    private val offlineSyncScheduler: OfflineSyncScheduler,
    private val realtimeClient: RealtimeRefreshClient,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    private val isForeground = MutableStateFlow(false)
    private val pendingLock = Any()
    private val pendingScopes = mutableSetOf<String>()
    private val refreshMutex = Mutex()

    private var coordinatorScope: CoroutineScope? = null
    private var sessionWatchJob: Job? = null
    private var eventCollectJob: Job? = null
    private var streamJob: Job? = null
    private var pollJob: Job? = null
    private var debounceJob: Job? = null
    private var activeGeneration: Long = -1L
    private var wasOnline: Boolean = false
    private var failedRetryAttempt: Int = 0

    private val _refreshSignals = MutableSharedFlow<Set<String>>(extraBufferCapacity = 16)
    val refreshSignals: SharedFlow<Set<String>> = _refreshSignals.asSharedFlow()

    val connectionState: StateFlow<RealtimeConnectionState> = realtimeClient.connectionState

    internal var debounceWindowMs: Long = DEFAULT_DEBOUNCE_MS
    internal var pollIntervalMs: Long = DEFAULT_POLL_INTERVAL_MS
    internal var retryBaseBackoffMs: Long = DEFAULT_RETRY_BASE_MS

    fun onAppForeground() {
        isForeground.value = true
        ensureStarted()
    }

    fun onAppBackground() {
        isForeground.value = false
        stopStreamingJobs()
    }

    internal fun startWithScope(scope: CoroutineScope) {
        isForeground.value = true
        if (coordinatorScope !== scope) {
            sessionWatchJob?.cancel()
            eventCollectJob?.cancel()
            stopStreamingJobs()
            coordinatorScope = scope
        }
        ensureStarted()
    }

    private fun ensureStarted() {
        val scope = coordinatorScope ?: CoroutineScope(SupervisorJob() + ioDispatcher).also {
            coordinatorScope = it
        }

        if (eventCollectJob?.isActive != true) {
            eventCollectJob = scope.launch {
                realtimeClient.events.collect { event ->
                    when (event) {
                        // Invariant 22: always re-fetch authoritative state after initial connect or reconnect.
                        is RealtimeStreamEvent.Connected -> enqueueRefresh(setOf(SCOPE_ALL))
                        is RealtimeStreamEvent.Resync -> enqueueRefresh(setOf(SCOPE_ALL))
                        is RealtimeStreamEvent.Refresh -> enqueueRefresh(event.scopes)
                    }
                }
            }
        }

        if (sessionWatchJob?.isActive != true) {
            sessionWatchJob = scope.launch {
                val activeSessionFlow = combine(
                    authRepository.session.map { it != null }.distinctUntilChanged(),
                    authRepository.sessionGeneration,
                    networkMonitor.isOnline,
                    isForeground,
                ) { signedIn, generation, online, foreground ->
                    ActiveKey(signedIn = signedIn, generation = generation, online = online, foreground = foreground)
                }.distinctUntilChanged()

                activeSessionFlow.collect { key ->
                    val connectivityReturned = key.online && !wasOnline
                    wasOnline = key.online

                    if (!key.signedIn) {
                        activeGeneration = -1L
                        failedRetryAttempt = 0
                        realtimeClient.clearCursor()
                        stopStreamingJobs()
                        return@collect
                    }

                    if (!key.foreground || !key.online) {
                        stopStreamingJobs()
                        return@collect
                    }

                    if (activeGeneration != key.generation) {
                        val hadPreviousSession = activeGeneration != -1L
                        activeGeneration = key.generation
                        failedRetryAttempt = 0
                        realtimeClient.clearCursor()
                        stopStreamingJobs(clearPendingRefresh = hadPreviousSession)
                    }

                    if (connectivityReturned || streamJob?.isActive != true) {
                        // §17.4: trigger foreground outbox sync when connectivity returns or foregrounding.
                        scope.launch {
                            offlineSyncScheduler.syncNow()
                        }
                        startStreamAndFallbackPolling(scope, key.generation)
                    }
                }
            }
        }
    }

    private fun startStreamAndFallbackPolling(scope: CoroutineScope, generation: Long) {
        if (streamJob?.isActive != true) {
            streamJob = scope.launch {
                realtimeClient.runSubscriptionLoop(generation)
            }
        }

        if (pollJob?.isActive != true) {
            pollJob = scope.launch {
                realtimeClient.connectionState.collect { state ->
                    if (state != RealtimeConnectionState.POLLING_FALLBACK) {
                        return@collect
                    }
                    while (isActive &&
                        realtimeClient.connectionState.value == RealtimeConnectionState.POLLING_FALLBACK &&
                        isForeground.value &&
                        networkMonitor.isOnline.value &&
                        authRepository.sessionSnapshotWithGeneration().first == generation
                    ) {
                        delay(pollIntervalMs)
                        if (isActive &&
                            realtimeClient.connectionState.value == RealtimeConnectionState.POLLING_FALLBACK &&
                            isForeground.value &&
                            networkMonitor.isOnline.value &&
                            authRepository.sessionSnapshotWithGeneration().first == generation
                        ) {
                            enqueueRefresh(setOf(SCOPE_ALL))
                        }
                    }
                }
            }
        }
    }

    private fun stopStreamingJobs(clearPendingRefresh: Boolean = true) {
        if (clearPendingRefresh) {
            synchronized(pendingLock) {
                pendingScopes.clear()
                failedRetryAttempt = 0
                debounceJob?.cancel()
                debounceJob = null
            }
        }
        streamJob?.cancel()
        streamJob = null
        pollJob?.cancel()
        pollJob = null
        realtimeClient.cancelActiveCall()
    }

    internal fun enqueueRefresh(scopes: Set<String>, delayMs: Long = debounceWindowMs) {
        if (scopes.isEmpty()) return
        val scope = coordinatorScope ?: return
        synchronized(pendingLock) {
            pendingScopes.addAll(scopes)
            if (debounceJob?.isActive == true) return
            debounceJob = scope.launch {
                var nextDelay = delayMs
                try {
                    while (isActive) {
                        delay(nextDelay)
                        val batch = synchronized(pendingLock) {
                            if (pendingScopes.isEmpty()) {
                                debounceJob = null
                                return@launch
                            }
                            val copy = pendingScopes.toSet()
                            pendingScopes.clear()
                            copy
                        }
                        val failedScopes = executeAuthoritativeRefresh(batch)
                        synchronized(pendingLock) {
                            if (failedScopes.isNotEmpty() && isForeground.value && networkMonitor.isOnline.value) {
                                pendingScopes.addAll(failedScopes)
                                failedRetryAttempt += 1
                                nextDelay = computeRetryDelayMs(failedRetryAttempt)
                            } else {
                                if (failedScopes.isEmpty()) {
                                    failedRetryAttempt = 0
                                }
                                if (pendingScopes.isEmpty()) {
                                    debounceJob = null
                                    return@launch
                                }
                                nextDelay = debounceWindowMs
                            }
                        }
                    }
                } finally {
                    synchronized(pendingLock) {
                        debounceJob = null
                    }
                }
            }
        }
    }

    /**
     * Refreshes the requested authoritative scopes and returns only those that failed
     * so callers can retry failed scopes with backoff without repeating successful fetches.
     */
    internal suspend fun executeAuthoritativeRefresh(scopes: Set<String>): Set<String> {
        return refreshMutex.withLock {
            val (expectedGen, session) = authRepository.sessionSnapshotWithGeneration()
            if (session == null || !networkMonitor.isOnline.value) return@withLock emptySet()

            val refreshAll = SCOPE_ALL in scopes
            val shouldBranches = refreshAll || "branches" in scopes || "settings" in scopes || "devices" in scopes
            val shouldCatalog = refreshAll || "catalog" in scopes
            // Product price/name/tax updates emit "catalog" without touching BranchInventory;
            // POS reads InventoryCache, so refresh branch inventory projection on catalog hints too.
            val shouldInventory = refreshAll || "catalog" in scopes || "inventory" in scopes || "sales" in scopes || "sync" in scopes
            val shouldCustomers = refreshAll || "customers" in scopes || "sales" in scopes || "sync" in scopes
            val shouldSales = refreshAll || "sales" in scopes || "sync" in scopes
            val shouldNotifyUi = refreshAll || "settings" in scopes || "devices" in scopes || "branches" in scopes || "approvals" in scopes || "wasooli" in scopes || "savings" in scopes || "advances" in scopes || "sales" in scopes || "cash" in scopes || "expenses" in scopes || "inventory" in scopes || "reports" in scopes || "opening_balances" in scopes || "suppliers" in scopes

            val failedScopes = mutableSetOf<String>()

            if (shouldBranches) {
                if (authRepository.syncBranches() is AppResult.Failure) {
                    failedScopes.add("branches")
                }
            }
            val (postBranchGen, postBranchSession) = authRepository.sessionSnapshotWithGeneration()
            if (postBranchGen != expectedGen) return@withLock emptySet()
            // Re-read activeBranchId after branch reconciliation so deactivated/reassigned branches aren't queried.
            val activeBranchId = postBranchSession?.activeBranchId

            if (shouldCatalog) {
                if (catalogueRepository.syncProducts() is AppResult.Failure) {
                    failedScopes.add("catalog")
                }
            }
            if (authRepository.sessionSnapshotWithGeneration().first != expectedGen) return@withLock emptySet()

            if (shouldInventory && !activeBranchId.isNullOrBlank()) {
                if (catalogueRepository.syncBranchInventory(activeBranchId) is AppResult.Failure) {
                    failedScopes.add("inventory")
                }
            }
            if (authRepository.sessionSnapshotWithGeneration().first != expectedGen) return@withLock emptySet()

            if (shouldCustomers) {
                if (customerRepository.syncCustomers() is AppResult.Failure) {
                    failedScopes.add("customers")
                }
            }
            if (authRepository.sessionSnapshotWithGeneration().first != expectedGen) return@withLock emptySet()

            if (shouldSales && !activeBranchId.isNullOrBlank()) {
                if (posAndSalesRepository.syncSalesForBranch(activeBranchId) is AppResult.Failure) {
                    failedScopes.add("sales")
                }
            }

            if (authRepository.sessionSnapshotWithGeneration().first == expectedGen && shouldNotifyUi) {
                _refreshSignals.tryEmit(scopes)
            }

            failedScopes
        }
    }

    private fun computeRetryDelayMs(attempt: Int): Long {
        val exp = min(attempt.coerceAtLeast(1) - 1, 5)
        return min(MAX_RETRY_BACKOFF_MS, retryBaseBackoffMs * (1L shl exp))
    }

    private data class ActiveKey(
        val signedIn: Boolean,
        val generation: Long,
        val online: Boolean,
        val foreground: Boolean,
    )

    companion object {
        const val SCOPE_ALL = "all"
        const val DEFAULT_DEBOUNCE_MS = 250L
        const val DEFAULT_RETRY_BASE_MS = 1_000L
        const val MAX_RETRY_BACKOFF_MS = 30_000L
        const val DEFAULT_POLL_INTERVAL_MS = 60_000L
    }
}
