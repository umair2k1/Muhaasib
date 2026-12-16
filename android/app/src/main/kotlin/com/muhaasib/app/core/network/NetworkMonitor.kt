package com.muhaasib.app.core.network

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import javax.inject.Inject
import javax.inject.Singleton

@Singleton
class NetworkMonitor @Inject constructor(
    @ApplicationContext context: Context,
) {
    private val connectivityManager =
        context.getSystemService(Context.CONNECTIVITY_SERVICE) as? ConnectivityManager

    private val lock = Any()
    private var currentDefaultNetwork: Network? = null
    private var callbackObserved: Boolean = false
    private val _isOnline = MutableStateFlow(false)
    val isOnline: StateFlow<Boolean> = _isOnline.asStateFlow()

    internal val networkCallback = object : ConnectivityManager.NetworkCallback() {
        override fun onAvailable(network: Network) {
            synchronized(lock) {
                callbackObserved = true
                currentDefaultNetwork = network
                _isOnline.value = true
            }
        }

        override fun onLost(network: Network) {
            synchronized(lock) {
                callbackObserved = true
                if (currentDefaultNetwork == network) {
                    currentDefaultNetwork = null
                    _isOnline.value = false
                }
            }
        }

        override fun onCapabilitiesChanged(network: Network, networkCapabilities: NetworkCapabilities) {
            val hasInternet = networkCapabilities.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
            synchronized(lock) {
                callbackObserved = true
                if (currentDefaultNetwork == null || currentDefaultNetwork == network) {
                    if (hasInternet) {
                        currentDefaultNetwork = network
                        _isOnline.value = true
                    } else if (currentDefaultNetwork == network) {
                        currentDefaultNetwork = null
                        _isOnline.value = false
                    }
                }
            }
        }

        override fun onUnavailable() {
            synchronized(lock) {
                callbackObserved = true
                currentDefaultNetwork = null
                _isOnline.value = false
            }
        }
    }

    init {
        runCatching { connectivityManager?.registerDefaultNetworkCallback(networkCallback) }
        synchronized(lock) {
            if (!callbackObserved) {
                val active = currentActiveInternetNetwork()
                currentDefaultNetwork = active
                _isOnline.value = if (connectivityManager == null) true else active != null
            }
        }
    }

    private fun currentActiveInternetNetwork(): Network? {
        val cm = connectivityManager ?: return null
        val activeNetwork = cm.activeNetwork ?: return null
        val capabilities = cm.getNetworkCapabilities(activeNetwork) ?: return null
        return if (capabilities.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)) activeNetwork else null
    }
}
