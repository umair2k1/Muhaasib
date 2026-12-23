package com.muhaasib.app.ui.session

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.core.i18n.AppLocale
import com.muhaasib.app.core.i18n.LocalePreferences
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.AuthRepository
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import javax.inject.Inject

data class AppShellState(
    val session: StoredSession? = null,
    val sessionGeneration: Long = 0L,
    val branches: List<BranchEntity> = emptyList(),
    val activeBranch: BranchEntity? = null,
    val isOnline: Boolean = true,
    val activeLocale: AppLocale = AppLocale.ENGLISH,
    val branchLoadError: ApiError? = null,
    val signedOutCleanupError: ApiError? = null,
)

@HiltViewModel
class SessionViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    networkMonitor: NetworkMonitor,
    sessionEventBus: SessionEventBus,
    private val localePreferences: LocalePreferences,
) : ViewModel() {

    private val _effects = Channel<String>(Channel.BUFFERED)
    val snackbarMessages = _effects.receiveAsFlow()
    private val _branchLoadError = MutableStateFlow<ApiError?>(null)

    @androidx.annotation.VisibleForTesting
    internal var onExpiredEventHandledForTest: (() -> Unit)? = null

    val state: StateFlow<AppShellState> = combine(
        authRepository.session,
        authRepository.sessionGeneration,
        authRepository.observeBranches(),
        networkMonitor.isOnline,
        _branchLoadError,
        authRepository.pendingCleanupError,
        localePreferences.activeLocale,
    ) { values ->
        @Suppress("UNCHECKED_CAST")
        val session = values[0] as StoredSession?
        val sessionGen = values[1] as Long
        @Suppress("UNCHECKED_CAST")
        val branches = values[2] as List<BranchEntity>
        val isOnline = values[3] as Boolean
        val branchError = values[4] as ApiError?
        val cleanupError = values[5] as ApiError?
        val activeLocale = values[6] as AppLocale
        val activeBranch = AuthRepository.resolveDisplayedActiveBranch(session, branches)
        AppShellState(
            session = session,
            sessionGeneration = sessionGen,
            branches = branches,
            activeBranch = activeBranch,
            isOnline = isOnline,
            activeLocale = activeLocale,
            branchLoadError = branchError,
            signedOutCleanupError = cleanupError,
        )
    }.stateIn(
        scope = viewModelScope,
        started = SharingStarted.Eagerly,
        initialValue = AppShellState(
            session = authRepository.session.value,
            sessionGeneration = authRepository.sessionGeneration.value,
            isOnline = networkMonitor.isOnline.value,
            activeLocale = localePreferences.activateUser(authRepository.session.value?.userId),
            signedOutCleanupError = authRepository.pendingCleanupError.value,
        ),
    )

    init {
        viewModelScope.launch {
            authRepository.session
                .map { it?.userId }
                .distinctUntilChanged()
                .collect { userId ->
                    localePreferences.activateUser(userId)
                }
        }
        viewModelScope.launch {
            if (authRepository.session.value == null) {
                when (val purge = authRepository.purgeCacheIfSignedOut()) {
                    is AppResult.Success -> Unit
                    is AppResult.Failure -> _effects.trySend(purge.error.message)
                }
            } else {
                refreshProfileAndBranchesInternal()
            }
        }
        viewModelScope.launch {
            sessionEventBus.sessionExpiredEvents.collect { event ->
                try {
                    val expectedGen = event.generation.takeIf { it > 0L }
                    val cleanup = authRepository.clearLocalState(expectedGeneration = expectedGen)
                    val (currentGen, currentSession) = authRepository.sessionSnapshotWithGeneration()
                    val staleAfterReplacement =
                        (currentSession != null && (expectedGen == null || currentGen != expectedGen)) ||
                            (expectedGen != null && currentGen > expectedGen + 1L)
                    if (staleAfterReplacement) {
                        return@collect
                    }
                    _branchLoadError.value = null
                    _effects.trySend(event.reason)
                    if (cleanup is AppResult.Failure) {
                        _effects.trySend(cleanup.error.message)
                    }
                } finally {
                    onExpiredEventHandledForTest?.invoke()
                }
            }
        }
    }

    fun selectBranch(branchId: String) {
        authRepository.selectBranch(branchId)
    }

    fun selectLocale(locale: AppLocale) {
        localePreferences.setLocale(locale, authRepository.session.value?.userId)
    }

    fun refreshProfileAndBranches() {
        viewModelScope.launch {
            refreshProfileAndBranchesInternal()
        }
    }

    private suspend fun refreshProfileAndBranchesInternal() {
        _branchLoadError.value = null
        authRepository.refreshSessionFromServer()
        when (val res = authRepository.syncBranches()) {
            is AppResult.Success -> _branchLoadError.value = null
            is AppResult.Failure -> _branchLoadError.value = res.error
        }
    }

    fun signOut() {
        viewModelScope.launch {
            _branchLoadError.value = null
            when (val res = authRepository.logout()) {
                is AppResult.Success -> Unit
                is AppResult.Failure -> _effects.trySend(res.error.message)
            }
        }
    }

    fun retryPendingCleanup() {
        viewModelScope.launch {
            when (val res = authRepository.purgeCacheIfSignedOut()) {
                is AppResult.Success -> _effects.trySend("Device cleanup completed.")
                is AppResult.Failure -> _effects.trySend(res.error.message)
            }
        }
    }
}
