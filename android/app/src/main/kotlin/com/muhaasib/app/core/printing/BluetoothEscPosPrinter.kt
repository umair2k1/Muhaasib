package com.muhaasib.app.core.printing

import android.Manifest
import android.annotation.SuppressLint
import android.bluetooth.BluetoothAdapter
import android.bluetooth.BluetoothDevice
import android.bluetooth.BluetoothManager
import android.content.Context
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.content.ContextCompat
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.job
import kotlinx.coroutines.withContext
import java.io.IOException
import java.util.Locale
import java.util.UUID
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

data class PairedPrinterDevice(
    val name: String,
    val address: String,
)

/**
 * Direct Bluetooth Classic SPP (RFCOMM) ESC/POS thermal printer transport.
 * Works completely offline once paired with the printer in Android Bluetooth settings.
 */
object BluetoothEscPosPrinter {
    private val SPP_UUID: UUID = UUID.fromString("00001101-0000-1000-8000-00805F9B34FB")
    private const val CONNECT_WRITE_TIMEOUT_MS = 10_000L
    private val watchdog = Executors.newSingleThreadScheduledExecutor { r ->
        Thread(r, "bt-escpos-timeout").apply { isDaemon = true }
    }

    fun hasConnectPermission(context: Context): Boolean {
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            ContextCompat.checkSelfPermission(
                context,
                Manifest.permission.BLUETOOTH_CONNECT,
            ) == PackageManager.PERMISSION_GRANTED
        } else {
            ContextCompat.checkSelfPermission(
                context,
                Manifest.permission.BLUETOOTH,
            ) == PackageManager.PERMISSION_GRANTED
        }
    }

    @SuppressLint("MissingPermission")
    fun listPairedDevices(context: Context): Result<List<PairedPrinterDevice>> {
        if (!hasConnectPermission(context)) {
            return Result.failure(SecurityException("Bluetooth permission is required to list paired printers."))
        }
        val adapter = resolveAdapter(context)
            ?: return Result.failure(IllegalStateException("Bluetooth is not supported on this device."))
        if (!adapter.isEnabled) {
            return Result.failure(IllegalStateException("Turn on Bluetooth to select a printer."))
        }
        val devices = adapter.bondedDevices
            .orEmpty()
            .map { PairedPrinterDevice(name = it.name ?: it.address, address = it.address) }
            .sortedBy { it.name.lowercase(Locale.ROOT) }
        return Result.success(devices)
    }

    private fun hasScanPermission(context: Context): Boolean {
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            ContextCompat.checkSelfPermission(
                context,
                Manifest.permission.BLUETOOTH_SCAN,
            ) == PackageManager.PERMISSION_GRANTED
        } else {
            true
        }
    }

    @SuppressLint("MissingPermission")
    suspend fun send(
        context: Context,
        deviceAddress: String,
        payload: ByteArray,
    ): Result<Unit> = withContext(Dispatchers.IO) {
        val mac = deviceAddress.trim()
        if (mac.isEmpty()) {
            return@withContext Result.failure(IllegalArgumentException("Select a paired Bluetooth printer first."))
        }
        if (!hasConnectPermission(context)) {
            return@withContext Result.failure(SecurityException("Bluetooth permission is required to print."))
        }
        val adapter = resolveAdapter(context)
            ?: return@withContext Result.failure(IllegalStateException("Bluetooth is not supported on this device."))
        if (!adapter.isEnabled) {
            return@withContext Result.failure(IllegalStateException("Turn on Bluetooth to print."))
        }
        val socket = try {
            val device: BluetoothDevice = adapter.getRemoteDevice(mac)
            if (hasScanPermission(context)) {
                adapter.cancelDiscovery()
            }
            device.createRfcommSocketToServiceRecord(SPP_UUID)
        } catch (ex: Exception) {
            return@withContext Result.failure(ex)
        }
        val timedOut = AtomicBoolean(false)
        val cancelHandle = currentCoroutineContext().job.invokeOnCompletion {
            runCatching { socket.close() }
        }
        val timeoutTask = watchdog.schedule({
            timedOut.set(true)
            runCatching { socket.close() }
        }, CONNECT_WRITE_TIMEOUT_MS, TimeUnit.MILLISECONDS)
        try {
            socket.use {
                it.connect()
                val out = it.getOutputStream()
                out.write(payload)
                out.flush()
            }
            Result.success(Unit)
        } catch (ex: IOException) {
            if (timedOut.get()) {
                Result.failure(IOException("Timed out connecting or writing to Bluetooth printer ($mac).", ex))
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

    private fun resolveAdapter(context: Context): BluetoothAdapter? {
        val manager = context.getSystemService(Context.BLUETOOTH_SERVICE) as? BluetoothManager
        return manager?.adapter
    }
}
