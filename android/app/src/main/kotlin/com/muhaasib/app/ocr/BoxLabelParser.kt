package com.muhaasib.app.ocr

import java.math.BigDecimal
import java.math.RoundingMode

data class BoxLabelExtract(
    val suggestedName: String? = null,
    val suggestedMrp: BigDecimal? = null,
    val suggestedHsnCode: String? = null,
    val suggestedGstRate: BigDecimal? = null,
)

/**
 * Pure Kotlin helper extracting product name, MRP, and HSN from raw on-device OCR text
 * captured off a product box/label sticker (100% offline, BigDecimal money only).
 */
object BoxLabelParser {
    private val mrpRegex = Regex(
        """(?i)(?:m\.?\s*r\.?\s*p\.?|max\.?\s*retail\s*price)\s*(?:\([^)]*\))?\s*[:\-]?\s*(?:rs\.?|inr|₹)?\s*(\d{1,3}(?:,\d{2,3})*(?:\.\d{1,2})?|\d+(?:\.\d{1,2})?)""",
    )
    private val hsnRegex = Regex("""(?i)\bhsn\s*(?:code)?\s*[:\-]?\s*(\d{4,8})\b""")
    private val gstRegex = Regex("""(?i)\bgst\s*[:\-]?\s*(0|5|12|18|28)(?:\.0+)?\s*%""")
    private val noiseLineRegex = Regex(
        """(?i)^(?:mrp|m\.r\.p|inclusive|incl\.?|of all taxes|net\s*qty|net\s*wt|mfg|pkd|packed|marketed|manufactured|batch|lot|customer\s*care|email|www\.|http|made\s*in|\d+[\s\-./]*$).*""",
    )

    fun parse(rawText: String): BoxLabelExtract {
        if (rawText.isBlank()) return BoxLabelExtract()
        val mrp = mrpRegex.find(rawText)?.groupValues?.getOrNull(1)
            ?.replace(",", "")
            ?.let { runCatching { BigDecimal(it).setScale(2, RoundingMode.HALF_UP) }.getOrNull() }
            ?.takeIf { it > BigDecimal.ZERO }
        val hsn = hsnRegex.find(rawText)?.groupValues?.getOrNull(1)
        val gst = gstRegex.find(rawText)?.groupValues?.getOrNull(1)
            ?.let { runCatching { BigDecimal(it) }.getOrNull() }
        val suggestedName = rawText.lineSequence()
            .map { it.trim().replace(Regex("\\s+"), " ") }
            .filter { it.length in 3..120 && it.any(Char::isLetter) && !noiseLineRegex.matches(it) }
            .firstOrNull()

        return BoxLabelExtract(
            suggestedName = suggestedName,
            suggestedMrp = mrp,
            suggestedHsnCode = hsn,
            suggestedGstRate = gst,
        )
    }
}
