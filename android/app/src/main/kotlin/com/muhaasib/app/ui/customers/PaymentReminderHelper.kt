package com.muhaasib.app.ui.customers

import android.content.ActivityNotFoundException
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.net.Uri
import java.net.URLEncoder
import java.nio.charset.StandardCharsets
import java.time.LocalDate
import java.time.format.DateTimeParseException

object PaymentReminderChannels {
    const val WHATSAPP = "WHATSAPP"
    const val SMS = "SMS"
}

object PaymentReminderHelper {
    /**
     * Normalizes phone digits to match backend GetWhatsAppBillShareHandler.NormalizeWhatsAppPhone.
     * 10-digit numbers without explicit country code default to India (+91).
     */
    fun normalizePhone(rawPhone: String?): String? {
        if (rawPhone.isNullOrBlank()) return null
        val trimmed = rawPhone.trim()
        val hasExplicitCountryCode = trimmed.startsWith("+") || trimmed.startsWith("00")
        val digits = trimmed.filter { it.isDigit() }.trimStart('0')
        if (digits.isEmpty()) return null
        return if (!hasExplicitCountryCode && digits.length == 10) "91$digits" else digits
    }

    fun buildWhatsAppUrl(rawPhone: String?, message: String): String {
        val phone = normalizePhone(rawPhone)
        val encoded = encodeQueryComponent(message)
        return if (phone != null) {
            "https://wa.me/$phone?text=$encoded"
        } else {
            "https://wa.me/?text=$encoded"
        }
    }

    fun buildSmsUrl(rawPhone: String?, message: String): String {
        val phone = normalizePhone(rawPhone)
        val encoded = encodeQueryComponent(message)
        return if (phone != null) {
            "sms:$phone?body=$encoded"
        } else {
            "sms:?body=$encoded"
        }
    }

    /**
     * Launches WhatsApp or SMS with the edited reminder message.
     * Returns true if an external app handled the intent, or false if fallback copy was used.
     */
    fun launchReminder(
        context: Context,
        channel: String,
        rawPhone: String?,
        message: String,
    ): Boolean {
        val normalizedChannel = channel.trim().uppercase()
        val intent = if (normalizedChannel == PaymentReminderChannels.SMS) {
            val uri = Uri.parse(buildSmsUrl(rawPhone, message))
            Intent(Intent.ACTION_SENDTO, uri).apply {
                putExtra("sms_body", message)
            }
        } else {
            val uri = Uri.parse(buildWhatsAppUrl(rawPhone, message))
            Intent(Intent.ACTION_VIEW, uri)
        }
        intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)

        return try {
            context.startActivity(intent)
            true
        } catch (_: ActivityNotFoundException) {
            copyToClipboard(context, "Payment Reminder", message)
            false
        }
    }

    fun copyToClipboard(context: Context, label: String, text: String) {
        val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
        clipboard?.setPrimaryClip(ClipData.newPlainText(label, text))
    }

    fun isValidIsoDate(raw: String): Boolean {
        if (!ISO_DATE_REGEX.matches(raw)) return false
        return try {
            LocalDate.parse(raw)
            true
        } catch (_: DateTimeParseException) {
            false
        }
    }

    private val ISO_DATE_REGEX = Regex("^\\d{4}-\\d{2}-\\d{2}$")

    private fun encodeQueryComponent(value: String): String =
        URLEncoder.encode(value, StandardCharsets.UTF_8.name()).replace("+", "%20")
}
