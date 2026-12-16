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
    private val _isOnline = MutableStateFlow(checkCurrentConnectivity())
    val isOnline: StateFlow<Boolean> = _isOnline.asStateFlow()

    internal val networkCallback = object : ConnectivityManager.NetworkCallback() {
        override fun onAvailable(network: Network) {
            synchronized(lock) {
                currentDefaultNetwork = network
                _isOnline.value = true
            }
        }

        override fun onLost(network: Network) {
            synchronized(lock) {
                if (currentDefaultNetwork == network) {
                    currentDefaultNetwork = null
                    _isOnline.value = false
                }
            }
        }

        override fun onCapabilitiesChanged(network: Network, networkCapabilities: NetworkCapabilities) {
            val hasInternet = networkCapabilities.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
            synchronized(lock) {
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
                currentDefaultNetwork = null
                _isOnline.value = false
            }
        }
    }

    init {
        runCatching { connectivityManager?.registerDefaultNetworkCallback(networkCallback) }
    }

    private fun checkCurrentConnectivity(): Boolean {
        val cm = connectivityManager ?: return true
        val activeNetwork = cm.activeNetwork ?: return false
        val capabilities = cm.getNetworkCapabilities(activeNetwork) ?: return false
        return capabilities.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
    }
}
