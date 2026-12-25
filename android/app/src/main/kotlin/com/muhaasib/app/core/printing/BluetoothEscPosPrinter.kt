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
import kotlinx.coroutines.withContext
import java.util.UUID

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
            .sortedBy { it.name.lowercase() }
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
        runCatching {
            val device: BluetoothDevice = adapter.getRemoteDevice(mac)
            if (hasScanPermission(context)) {
                adapter.cancelDiscovery()
            }
            device.createRfcommSocketToServiceRecord(SPP_UUID).use { socket ->
                socket.connect()
                val out = socket.getOutputStream()
                out.write(payload)
                out.flush()
            }
        }
    }

    private fun resolveAdapter(context: Context): BluetoothAdapter? {
        val manager = context.getSystemService(Context.BLUETOOTH_SERVICE) as? BluetoothManager
        return manager?.adapter
    }
}
