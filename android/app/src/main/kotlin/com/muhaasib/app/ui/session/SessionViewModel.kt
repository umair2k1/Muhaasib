package com.muhaasib.app.ui.session

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.repository.AuthRepository
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import javax.inject.Inject

data class AppShellState(
    val session: StoredSession? = null,
    val branches: List<BranchEntity> = emptyList(),
    val activeBranch: BranchEntity? = null,
    val isOnline: Boolean = true,
)

@HiltViewModel
class SessionViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    networkMonitor: NetworkMonitor,
    sessionEventBus: SessionEventBus,
) : ViewModel() {

    private val _effects = Channel<String>(Channel.BUFFERED)
    val snackbarMessages = _effects.receiveAsFlow()

    val state: StateFlow<AppShellState> = combine(
        authRepository.session,
        authRepository.observeBranches(),
        networkMonitor.isOnline,
    ) { session, branches, isOnline ->
        val activeBranch = branches.firstOrNull { it.id == session?.activeBranchId }
            ?: branches.firstOrNull { it.maintainsCashBalance && it.isActive }
            ?: branches.firstOrNull()
        AppShellState(
            session = session,
            branches = branches,
            activeBranch = activeBranch,
            isOnline = isOnline,
        )
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), AppShellState())

    init {
        viewModelScope.launch {
            sessionEventBus.sessionExpired.collect { reason ->
                authRepository.clearLocalState()
                _effects.trySend(reason)
            }
        }
    }

    fun selectBranch(branchId: String) {
        authRepository.selectBranch(branchId)
    }

    fun refreshProfileAndBranches() {
        viewModelScope.launch {
            authRepository.refreshSessionFromServer()
            authRepository.syncBranches()
        }
    }

    fun signOut() {
        viewModelScope.launch {
            authRepository.logout()
        }
    }
}
