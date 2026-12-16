package com.muhaasib.app.ui.login

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.data.repository.AuthRepository
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import javax.inject.Inject

data class LoginUiState(
    val serverUrl: String = "",
    val businessName: String? = null,
    val email: String = "",
    val password: String = "",
    val deviceId: String = "",
    val deviceFriendlyName: String = "",
    val isSubmitting: Boolean = false,
    val deviceStatusBanner: String? = null,
    val error: ApiError? = null,
)

@HiltViewModel
class LoginViewModel @Inject constructor(
    private val authRepository: AuthRepository,
) : ViewModel() {

    private val _uiState = MutableStateFlow(
        LoginUiState(
            serverUrl = authRepository.currentServerUrl(),
            deviceId = authRepository.deviceId(),
            deviceFriendlyName = authRepository.deviceFriendlyName(),
        ),
    )
    val uiState: StateFlow<LoginUiState> = _uiState.asStateFlow()

    init {
        fetchBusinessProfile()
    }

    fun onServerUrlChanged(value: String) {
        if (_uiState.value.isSubmitting) return
        _uiState.update { it.copy(serverUrl = value, error = null) }
    }

    fun applyServerUrl() {
        if (_uiState.value.isSubmitting) {
            _uiState.update {
                it.copy(
                    error = ApiError(
                        code = "request_in_progress",
                        message = "Wait for the active request to finish before changing server URL.",
                    ),
                )
            }
            return
        }
        val current = _uiState.value.serverUrl
        val res = authRepository.updateServerUrl(current)
        if (res.isFailure) {
            _uiState.update {
                it.copy(
                    error = ApiError(
                        code = "invalid_server_url",
                        message = res.exceptionOrNull()?.message ?: "Invalid server URL.",
                    ),
                )
            }
            return
        }
        _uiState.update { it.copy(serverUrl = res.getOrThrow(), error = null) }
        fetchBusinessProfile()
    }

    fun onEmailChanged(value: String) {
        _uiState.update { it.copy(email = value, error = null) }
    }

    fun onPasswordChanged(value: String) {
        _uiState.update { it.copy(password = value, error = null) }
    }

    fun fetchBusinessProfile() {
        val targetUrl = authRepository.currentServerUrl()
        viewModelScope.launch {
            when (val res = authRepository.fetchPublicProfile()) {
                is AppResult.Success -> {
                    if (authRepository.currentServerUrl() == targetUrl) {
                        _uiState.update { it.copy(businessName = res.value.name) }
                    }
                }
                is AppResult.Failure -> Unit
            }
        }
    }

    fun signIn() {
        val state = _uiState.value
        if (state.isSubmitting) return
        val urlResult = authRepository.updateServerUrl(state.serverUrl)
        if (urlResult.isFailure) {
            _uiState.update {
                it.copy(
                    error = ApiError(
                        code = "invalid_server_url",
                        message = urlResult.exceptionOrNull()?.message ?: "Invalid server URL.",
                    ),
                )
            }
            return
        }
        val targetServerUrl = urlResult.getOrThrow()
        if (state.email.isBlank() || state.password.isBlank()) {
            _uiState.update {
                it.copy(error = ApiError(code = "validation_error", message = "Email and password are required."))
            }
            return
        }

        viewModelScope.launch {
            _uiState.update {
                it.copy(serverUrl = targetServerUrl, isSubmitting = true, error = null, deviceStatusBanner = null)
            }
            val res = authRepository.login(state.email, state.password)
            if (authRepository.currentServerUrl() != targetServerUrl) {
                _uiState.update { it.copy(isSubmitting = false) }
                return@launch
            }
            when (res) {
                is AppResult.Success -> {
                    _uiState.update { it.copy(isSubmitting = false, password = "", error = null) }
                }
                is AppResult.Failure -> {
                    val status = res.error.enrollmentStatus
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            error = res.error,
                            deviceStatusBanner = status,
                        )
                    }
                }
            }
        }
    }

    fun requestEnrollment() {
        val state = _uiState.value
        if (state.isSubmitting) return
        val urlResult = authRepository.updateServerUrl(state.serverUrl)
        if (urlResult.isFailure) {
            _uiState.update {
                it.copy(
                    error = ApiError(
                        code = "invalid_server_url",
                        message = urlResult.exceptionOrNull()?.message ?: "Invalid server URL.",
                    ),
                )
            }
            return
        }
        val targetServerUrl = urlResult.getOrThrow()
        if (state.email.isBlank() || state.password.isBlank()) {
            _uiState.update {
                it.copy(error = ApiError(code = "validation_error", message = "Enter your credentials to request device enrollment."))
            }
            return
        }

        viewModelScope.launch {
            _uiState.update { it.copy(serverUrl = targetServerUrl, isSubmitting = true, error = null) }
            val res = authRepository.enrollDevice(state.email, state.password)
            if (authRepository.currentServerUrl() != targetServerUrl) {
                _uiState.update { it.copy(isSubmitting = false) }
                return@launch
            }
            when (res) {
                is AppResult.Success -> {
                    _uiState.update {
                        it.copy(
                            isSubmitting = false,
                            deviceStatusBanner = res.value.status,
                            error = null,
                        )
                    }
                    if (res.value.status.equals("Approved", ignoreCase = true)) {
                        signIn()
                    }
                }
                is AppResult.Failure -> {
                    _uiState.update { it.copy(isSubmitting = false, error = res.error) }
                }
            }
        }
    }
}
