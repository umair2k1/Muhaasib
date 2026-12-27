package com.muhaasib.app.ocr

import android.content.Context
import android.content.SharedPreferences
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import javax.inject.Inject
import javax.inject.Singleton

data class OcrFeatureFlags(
    val enableInvoiceOcr: Boolean = true,
    val enableOnDeviceAiFallback: Boolean = true,
)

@Singleton
class OcrPreferences @Inject constructor(
    @ApplicationContext context: Context,
) {
    private val prefs: SharedPreferences =
        context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)

    private val _flags = MutableStateFlow(load())
    val flags: StateFlow<OcrFeatureFlags> = _flags.asStateFlow()

    fun load(): OcrFeatureFlags = OcrFeatureFlags(
        enableInvoiceOcr = prefs.getBoolean(KEY_ENABLE_INVOICE_OCR, true),
        enableOnDeviceAiFallback = prefs.getBoolean(KEY_ENABLE_ON_DEVICE_AI_FALLBACK, true),
    )

    fun save(updated: OcrFeatureFlags) {
        prefs.edit()
            .putBoolean(KEY_ENABLE_INVOICE_OCR, updated.enableInvoiceOcr)
            .putBoolean(KEY_ENABLE_ON_DEVICE_AI_FALLBACK, updated.enableOnDeviceAiFallback)
            .apply()
        _flags.value = updated
    }

    fun setInvoiceOcrEnabled(enabled: Boolean) {
        save(load().copy(enableInvoiceOcr = enabled))
    }

    fun setOnDeviceAiFallbackEnabled(enabled: Boolean) {
        save(load().copy(enableOnDeviceAiFallback = enabled))
    }

    companion object {
        private const val PREFS_NAME = "muhaasib_ocr_prefs"
        private const val KEY_ENABLE_INVOICE_OCR = "enable_invoice_ocr"
        private const val KEY_ENABLE_ON_DEVICE_AI_FALLBACK = "enable_on_device_ai_fallback"
    }
}
