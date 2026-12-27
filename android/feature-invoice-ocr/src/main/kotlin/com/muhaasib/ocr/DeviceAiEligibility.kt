package com.muhaasib.ocr

import android.app.ActivityManager
import android.content.Context
import java.math.BigDecimal
import java.math.RoundingMode

enum class OnDeviceAiAvailability {
    AVAILABLE,
    DOWNLOADABLE,
    DOWNLOADING,
    LOW_RAM,
    UNAVAILABLE,
}

data class OnDeviceAiStatus(
    val eligible: Boolean,
    val availability: OnDeviceAiAvailability,
    val totalRamBytes: Long,
    val totalRamGbDisplay: String,
    val message: String,
)

/**
 * Hardware eligibility gate for strictly on-device NPU AI fallback (Gemini Nano via AICore).
 *
 * Per product decision:
 * - Target devices: OnePlus 13s (Snapdragon 8 Elite, 12 GB RAM) & OnePlus 15 (Snapdragon 8 Elite Gen 5, 12 GB RAM).
 * - Devices with **< 10 GiB** reported physical RAM are strictly excluded (`LOW_RAM`).
 *   (A 12 GB Android device typically reports ~11.1–11.6 GiB in `ActivityManager.MemoryInfo.totalMem`.)
 */
object DeviceAiEligibility {

    const val MIN_RAM_BYTES: Long = 10L * 1024L * 1024L * 1024L
    private const val BYTES_PER_GIB: Long = 1024L * 1024L * 1024L

    fun isRamEligibleBytes(totalMemBytes: Long): Boolean = totalMemBytes >= MIN_RAM_BYTES

    fun formatRamGb(totalMemBytes: Long): String {
        if (totalMemBytes <= 0L) return "0.0 GB"
        return BigDecimal.valueOf(totalMemBytes)
            .divide(BigDecimal.valueOf(BYTES_PER_GIB), 1, RoundingMode.HALF_UP)
            .toPlainString() + " GB"
    }

    fun evaluateRamBytes(totalMemBytes: Long): OnDeviceAiStatus {
        val ramLabel = formatRamGb(totalMemBytes)
        return if (isRamEligibleBytes(totalMemBytes)) {
            OnDeviceAiStatus(
                eligible = true,
                availability = OnDeviceAiAvailability.AVAILABLE,
                totalRamBytes = totalMemBytes,
                totalRamGbDisplay = ramLabel,
                message = "RAM $ramLabel meets ≥10 GB NPU AI requirement.",
            )
        } else {
            OnDeviceAiStatus(
                eligible = false,
                availability = OnDeviceAiAvailability.LOW_RAM,
                totalRamBytes = totalMemBytes,
                totalRamGbDisplay = ramLabel,
                message = "Disabled: requires ≥10 GB RAM (detected $ramLabel).",
            )
        }
    }

    fun readTotalRamBytes(context: Context): Long {
        val activityManager = context.getSystemService(Context.ACTIVITY_SERVICE) as? ActivityManager
            ?: return 0L
        val info = ActivityManager.MemoryInfo()
        activityManager.getMemoryInfo(info)
        return info.totalMem
    }

    fun isRamEligible(context: Context): Boolean = isRamEligibleBytes(readTotalRamBytes(context))
}
