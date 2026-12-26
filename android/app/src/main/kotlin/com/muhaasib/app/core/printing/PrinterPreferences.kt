package com.muhaasib.app.core.printing

import android.content.Context
import android.content.SharedPreferences
import dagger.hilt.android.qualifiers.ApplicationContext
import javax.inject.Inject
import javax.inject.Singleton

enum class PrinterMode {
    SYSTEM_PDF,
    WIFI_LAN,
    BLUETOOTH,
}

data class PrinterConfig(
    val mode: PrinterMode = PrinterMode.SYSTEM_PDF,
    val wifiHost: String = "",
    val wifiPort: Int = DEFAULT_ESC_POS_PORT,
    val bluetoothAddress: String = "",
    val bluetoothName: String = "",
    val paperWidthMm: Int = PAPER_58MM,
) {
    val charsPerLine: Int
        get() = if (paperWidthMm >= PAPER_80MM) 48 else 32

    companion object {
        const val DEFAULT_ESC_POS_PORT = 9100
        const val PAPER_58MM = 58
        const val PAPER_80MM = 80
    }
}

@Singleton
class PrinterPreferences @Inject constructor(
    @ApplicationContext context: Context,
) {
    private val prefs: SharedPreferences =
        context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)

    fun load(): PrinterConfig {
        val rawMode = prefs.getString(KEY_MODE, PrinterMode.SYSTEM_PDF.name)
        val mode = PrinterMode.entries.firstOrNull { it.name == rawMode } ?: PrinterMode.SYSTEM_PDF
        val port = prefs.getInt(KEY_WIFI_PORT, PrinterConfig.DEFAULT_ESC_POS_PORT)
            .takeIf { it in 1..65535 } ?: PrinterConfig.DEFAULT_ESC_POS_PORT
        val paperWidth = if (prefs.getInt(KEY_PAPER_WIDTH, PrinterConfig.PAPER_58MM) >= PrinterConfig.PAPER_80MM) {
            PrinterConfig.PAPER_80MM
        } else {
            PrinterConfig.PAPER_58MM
        }
        return PrinterConfig(
            mode = mode,
            wifiHost = prefs.getString(KEY_WIFI_HOST, "").orEmpty(),
            wifiPort = port,
            bluetoothAddress = prefs.getString(KEY_BT_ADDRESS, "").orEmpty(),
            bluetoothName = prefs.getString(KEY_BT_NAME, "").orEmpty(),
            paperWidthMm = paperWidth,
        )
    }

    fun save(config: PrinterConfig) {
        val sanitizedPort = config.wifiPort.takeIf { it in 1..65535 } ?: PrinterConfig.DEFAULT_ESC_POS_PORT
        val sanitizedWidth = if (config.paperWidthMm >= PrinterConfig.PAPER_80MM) {
            PrinterConfig.PAPER_80MM
        } else {
            PrinterConfig.PAPER_58MM
        }
        prefs.edit()
            .putString(KEY_MODE, config.mode.name)
            .putString(KEY_WIFI_HOST, config.wifiHost.trim())
            .putInt(KEY_WIFI_PORT, sanitizedPort)
            .putString(KEY_BT_ADDRESS, config.bluetoothAddress.trim())
            .putString(KEY_BT_NAME, config.bluetoothName.trim())
            .putInt(KEY_PAPER_WIDTH, sanitizedWidth)
            .apply()
    }

    companion object {
        private const val PREFS_NAME = "muhaasib_printer_prefs"
        private const val KEY_MODE = "mode"
        private const val KEY_WIFI_HOST = "wifi_host"
        private const val KEY_WIFI_PORT = "wifi_port"
        private const val KEY_BT_ADDRESS = "bt_address"
        private const val KEY_BT_NAME = "bt_name"
        private const val KEY_PAPER_WIDTH = "paper_width_mm"
    }
}
