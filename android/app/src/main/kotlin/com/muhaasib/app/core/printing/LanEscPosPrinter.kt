package com.muhaasib.app.core.printing

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.net.InetSocketAddress
import java.net.Socket

/**
 * Direct TCP/IP Wi-Fi LAN ESC/POS printer transport (default port 9100).
 * Operates completely on local shop Wi-Fi/LAN without internet connectivity.
 */
object LanEscPosPrinter {
    private const val CONNECT_TIMEOUT_MS = 4_000
    private const val SO_TIMEOUT_MS = 5_000

    suspend fun send(
        host: String,
        port: Int,
        payload: ByteArray,
    ): Result<Unit> = withContext(Dispatchers.IO) {
        val trimmedHost = host.trim()
        if (trimmedHost.isEmpty()) {
            return@withContext Result.failure(IllegalArgumentException("Wi-Fi printer IP / host is required."))
        }
        if (port !in 1..65535) {
            return@withContext Result.failure(IllegalArgumentException("Wi-Fi printer port must be between 1 and 65535."))
        }
        runCatching {
            Socket().use { socket ->
                socket.soTimeout = SO_TIMEOUT_MS
                socket.connect(InetSocketAddress(trimmedHost, port), CONNECT_TIMEOUT_MS)
                val out = socket.getOutputStream()
                out.write(payload)
                out.flush()
            }
        }
    }
}
