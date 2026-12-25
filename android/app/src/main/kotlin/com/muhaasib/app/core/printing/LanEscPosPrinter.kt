package com.muhaasib.app.core.printing

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.job
import kotlinx.coroutines.withContext
import java.io.IOException
import java.net.InetSocketAddress
import java.net.Socket
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Direct TCP/IP Wi-Fi LAN ESC/POS printer transport (default port 9100).
 * Operates completely on local shop Wi-Fi/LAN without internet connectivity.
 */
object LanEscPosPrinter {
    private const val CONNECT_TIMEOUT_MS = 4_000
    private const val SO_TIMEOUT_MS = 5_000
    private const val WRITE_TIMEOUT_MS = 8_000L
    private val watchdog = Executors.newSingleThreadScheduledExecutor { r ->
        Thread(r, "lan-escpos-timeout").apply { isDaemon = true }
    }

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
        val socket = Socket()
        val timedOut = AtomicBoolean(false)
        val cancelHandle = currentCoroutineContext().job.invokeOnCompletion {
            runCatching { socket.close() }
        }
        val timeoutTask = watchdog.schedule({
            timedOut.set(true)
            runCatching { socket.close() }
        }, WRITE_TIMEOUT_MS, TimeUnit.MILLISECONDS)
        try {
            socket.use {
                it.soTimeout = SO_TIMEOUT_MS
                it.connect(InetSocketAddress(trimmedHost, port), CONNECT_TIMEOUT_MS)
                val out = it.getOutputStream()
                out.write(payload)
                out.flush()
            }
            Result.success(Unit)
        } catch (ex: IOException) {
            if (timedOut.get()) {
                Result.failure(IOException("Timed out writing receipt to Wi-Fi printer ($trimmedHost:$port).", ex))
            } else {
                Result.failure(ex)
            }
        } catch (ex: Exception) {
            Result.failure(ex)
        } finally {
            timeoutTask.cancel(false)
            cancelHandle.dispose()
            runCatching { socket.close() }
        }
    }
}
