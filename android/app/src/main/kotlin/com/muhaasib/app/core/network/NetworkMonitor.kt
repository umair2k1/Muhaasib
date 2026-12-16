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
    private val onlineNetworks = mutableSetOf<Network>()
    private val _isOnline = MutableStateFlow(checkCurrentConnectivity())
    val isOnline: StateFlow<Boolean> = _isOnline.asStateFlow()

    init {
        val callback = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) {
                synchronized(lock) {
                    onlineNetworks.add(network)
                    _isOnline.value = true
                }
            }

            override fun onLost(network: Network) {
                synchronized(lock) {
                    onlineNetworks.remove(network)
                    _isOnline.value = onlineNetworks.isNotEmpty()
                }
            }

            override fun onCapabilitiesChanged(network: Network, networkCapabilities: NetworkCapabilities) {
                val hasInternet = networkCapabilities.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                synchronized(lock) {
                    if (hasInternet) {
                        onlineNetworks.add(network)
                    } else {
                        onlineNetworks.remove(network)
                    }
                    _isOnline.value = onlineNetworks.isNotEmpty()
                }
            }

            override fun onUnavailable() {
                synchronized(lock) {
                    onlineNetworks.clear()
                    _isOnline.value = false
                }
            }
        }
        runCatching { connectivityManager?.registerDefaultNetworkCallback(callback) }
    }

    private fun checkCurrentConnectivity(): Boolean {
        val cm = connectivityManager ?: return true
        val activeNetwork = cm.activeNetwork ?: return false
        val capabilities = cm.getNetworkCapabilities(activeNetwork) ?: return false
        return capabilities.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
    }
}
