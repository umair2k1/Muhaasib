package com.muhaasib.app.data.realtime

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

/**
 * Lifecycle-aware coordinator connecting authenticated foreground devices to the server SSE
 * refresh stream, integrating with §17.4 foreground sync on connectivity return, enforcing
 * authoritative re-fetch on reconnect (invariant 22), and falling back to periodic polling
 * when push is unavailable.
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

    private val _refreshSignals = MutableSharedFlow<Set<String>>(extraBufferCapacity = 16)
    val refreshSignals: SharedFlow<Set<String>> = _refreshSignals.asSharedFlow()

    val connectionState: StateFlow<RealtimeConnectionState> = realtimeClient.connectionState

    internal var debounceWindowMs: Long = DEFAULT_DEBOUNCE_MS
    internal var pollIntervalMs: Long = DEFAULT_POLL_INTERVAL_MS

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

    internal fun enqueueRefresh(scopes: Set<String>) {
        if (scopes.isEmpty()) return
        val scope = coordinatorScope ?: return
        synchronized(pendingLock) {
            pendingScopes.addAll(scopes)
            if (debounceJob?.isActive == true) return
            debounceJob = scope.launch {
                try {
                    while (isActive) {
                        delay(debounceWindowMs)
                        val batch = synchronized(pendingLock) {
                            if (pendingScopes.isEmpty()) {
                                debounceJob = null
                                return@launch
                            }
                            val copy = pendingScopes.toSet()
                            pendingScopes.clear()
                            copy
                        }
                        executeAuthoritativeRefresh(batch)
                        synchronized(pendingLock) {
                            if (pendingScopes.isEmpty()) {
                                debounceJob = null
                                return@launch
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

    internal suspend fun executeAuthoritativeRefresh(scopes: Set<String>) {
        refreshMutex.withLock {
            val (expectedGen, session) = authRepository.sessionSnapshotWithGeneration()
            if (session == null || !networkMonitor.isOnline.value) return

            val refreshAll = SCOPE_ALL in scopes
            val shouldBranches = refreshAll || "branches" in scopes || "settings" in scopes || "devices" in scopes
            val shouldCatalog = refreshAll || "catalog" in scopes
            val shouldInventory = refreshAll || "inventory" in scopes || "sales" in scopes || "sync" in scopes
            val shouldCustomers = refreshAll || "customers" in scopes || "sales" in scopes || "sync" in scopes
            val shouldSales = refreshAll || "sales" in scopes || "sync" in scopes

            if (shouldBranches) {
                authRepository.syncBranches()
            }
            val (postBranchGen, postBranchSession) = authRepository.sessionSnapshotWithGeneration()
            if (postBranchGen != expectedGen) return
            // Re-read activeBranchId after branch reconciliation so deactivated/reassigned branches aren't queried.
            val activeBranchId = postBranchSession?.activeBranchId

            if (shouldCatalog) {
                catalogueRepository.syncProducts()
            }
            if (authRepository.sessionSnapshotWithGeneration().first != expectedGen) return

            if (shouldInventory && !activeBranchId.isNullOrBlank()) {
                catalogueRepository.syncBranchInventory(activeBranchId)
            }
            if (authRepository.sessionSnapshotWithGeneration().first != expectedGen) return

            if (shouldCustomers) {
                customerRepository.syncCustomers()
            }
            if (authRepository.sessionSnapshotWithGeneration().first != expectedGen) return

            if (shouldSales && !activeBranchId.isNullOrBlank()) {
                posAndSalesRepository.syncSalesForBranch(activeBranchId)
            }

            if (authRepository.sessionSnapshotWithGeneration().first == expectedGen) {
                _refreshSignals.tryEmit(scopes)
            }
        }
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
        const val DEFAULT_POLL_INTERVAL_MS = 60_000L
    }
}
