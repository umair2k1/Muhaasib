package com.muhaasib.ocr

import android.content.Context
import android.graphics.Bitmap
import com.google.mlkit.genai.common.FeatureStatus
import com.google.mlkit.genai.prompt.Generation
import com.google.mlkit.genai.prompt.ImagePart
import com.google.mlkit.genai.prompt.TextPart
import com.google.mlkit.genai.prompt.generateContentRequest
import kotlinx.coroutines.CancellationException
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.jsonObject
import java.math.BigDecimal
import java.math.RoundingMode
import java.util.Locale

/**
 * Stage 2 strictly on-device NPU fallback backed by Gemini Nano via Android AICore
 * (`com.google.mlkit:genai-prompt`).
 *
 * Target hardware: OnePlus 13s (Snapdragon 8 Elite, 12 GB RAM) & OnePlus 15 (Snapdragon 8 Elite Gen 5, 12 GB RAM).
 * Enforces the hard `< 10 GiB` RAM gate before ever contacting AICore.
 * Zero network/cloud AI calls; raw bills never leave the device.
 */
object OnDeviceGenAiInvoiceExtractor {

    private const val MAX_IMAGE_DIM_PX = 1280
    private val jsonParser = Json { ignoreUnknownKeys = true; isLenient = true }

    suspend fun checkAvailability(context: Context): OnDeviceAiStatus {
        val totalRam = DeviceAiEligibility.readTotalRamBytes(context)
        val ramStatus = DeviceAiEligibility.evaluateRamBytes(totalRam)
        if (!ramStatus.eligible) return ramStatus

        return try {
            val model = Generation.getClient()
            when (model.checkStatus()) {
                FeatureStatus.AVAILABLE -> ramStatus.copy(
                    availability = OnDeviceAiAvailability.AVAILABLE,
                    message = "Gemini Nano (AICore NPU) ready • ${ramStatus.totalRamGbDisplay} RAM.",
                )
                FeatureStatus.DOWNLOADABLE -> ramStatus.copy(
                    eligible = true,
                    availability = OnDeviceAiAvailability.DOWNLOADABLE,
                    message = "Gemini Nano model can be downloaded via AICore • ${ramStatus.totalRamGbDisplay} RAM.",
                )
                FeatureStatus.DOWNLOADING -> ramStatus.copy(
                    eligible = false,
                    availability = OnDeviceAiAvailability.DOWNLOADING,
                    message = "Gemini Nano model download in progress • ${ramStatus.totalRamGbDisplay} RAM.",
                )
                else -> ramStatus.copy(
                    eligible = false,
                    availability = OnDeviceAiAvailability.UNAVAILABLE,
                    message = "AICore / Gemini Nano unavailable on this device • ${ramStatus.totalRamGbDisplay} RAM.",
                )
            }
        } catch (ce: CancellationException) {
            throw ce
        } catch (t: Throwable) {
            ramStatus.copy(
                eligible = false,
                availability = OnDeviceAiAvailability.UNAVAILABLE,
                message = "AICore unavailable (${t.javaClass.simpleName}) • ${ramStatus.totalRamGbDisplay} RAM.",
            )
        }
    }

    suspend fun extract(
        context: Context,
        bitmap: Bitmap?,
        rawOcrText: String,
    ): Pair<ParsedInvoiceHeader?, String?> {
        val totalRam = DeviceAiEligibility.readTotalRamBytes(context)
        if (!DeviceAiEligibility.isRamEligibleBytes(totalRam)) {
            return null to "Skipped on-device AI (<10 GB RAM)."
        }

        val scaledBitmap = bitmap?.let(::scaleDownForNpu)
        return try {
            val model = Generation.getClient()
            val status = model.checkStatus()
            if (status != FeatureStatus.AVAILABLE) {
                val label = when (status) {
                    FeatureStatus.DOWNLOADABLE -> "Gemini Nano model not yet downloaded via AICore."
                    FeatureStatus.DOWNLOADING -> "Gemini Nano model is still downloading."
                    else -> "AICore / Gemini Nano unavailable on this device."
                }
                return null to label
            }

            val prompt = buildExtractionPrompt(rawOcrText)
            val request = if (scaledBitmap != null) {
                generateContentRequest(ImagePart(scaledBitmap), TextPart(prompt)) {
                    temperature = 0.0f
                    maxOutputTokens = 2048
                }
            } else {
                generateContentRequest(TextPart(prompt)) {
                    temperature = 0.0f
                    maxOutputTokens = 2048
                }
            }

            val response = model.generateContent(request)
            val responseText = response.candidates.firstOrNull()?.text.orEmpty()
            val parsed = parseAiJson(responseText)
                ?: return null to "On-device AI returned unreadable JSON."

            val isInterState = InvoiceTemplates.detectInterStateFromText(rawOcrText)
            val verification = InvoiceMathVerifier.verify(
                lines = parsed.lines,
                freight = parsed.freight,
                purchaseDiscount = parsed.purchaseDiscount,
                otherAdjustments = parsed.otherAdjustments,
                printedBillTotal = parsed.printedBillTotal,
                isInterState = isInterState,
            )
            parsed.copy(
                templateId = "on_device_ai_npu",
                mathVerified = verification.verified,
                mathDiscrepancy = verification.discrepancy,
                usedAiFallback = true,
                aiFallbackNote = if (verification.verified) {
                    "Extracted on-device via Gemini Nano (NPU) and verified to footer total."
                } else {
                    "Extracted on-device via Gemini Nano (NPU); verify math manually."
                },
            ) to null
        } catch (ce: CancellationException) {
            throw ce
        } catch (t: Throwable) {
            null to "On-device AI fallback failed (${t.javaClass.simpleName})."
        } finally {
            if (scaledBitmap != null && scaledBitmap !== bitmap && !scaledBitmap.isRecycled) {
                scaledBitmap.recycle()
            }
        }
    }

    internal fun parseAiJson(rawOutput: String): ParsedInvoiceHeader? {
        val jsonSlice = extractJsonObjectSlice(rawOutput) ?: return null
        val root = runCatching { jsonParser.parseToJsonElement(jsonSlice).jsonObject }.getOrNull()
            ?: return null

        val supplierName = root.stringOrNull("supplierName")
        val supplierGstin = root.stringOrNull("supplierGstin")
        val supplierPhone = root.stringOrNull("supplierPhone")
        val supplierInvoiceNo = root.stringOrNull("supplierInvoiceNo")
        val purchaseDateIso = root.stringOrNull("purchaseDateIso")
            ?.let { InvoiceTemplates.extractDateIso(it) ?: it.takeIf { s -> s.matches(Regex("""20\d{2}-\d{2}-\d{2}""")) } }
        val classification = root.stringOrNull("documentClassification")?.uppercase(Locale.ROOT)
            ?.takeIf { it in setOf("INVOICED", "UNBILLED", "NO_FORMAL_INVOICE") }
            ?: if (!supplierInvoiceNo.isNullOrBlank()) "INVOICED" else "UNBILLED"
        val freight = root.decimalOrNull("freight")?.let(InvoiceMathVerifier::round2)
        val purchaseDiscount = root.decimalOrNull("purchaseDiscount")?.let(InvoiceMathVerifier::round2)
        val otherAdjustments = root.decimalOrNull("otherAdjustments")?.let(InvoiceMathVerifier::round2)
        val printedBillTotal = root.decimalOrNull("printedBillTotal")?.let(InvoiceMathVerifier::round2)

        val linesArray = root["lines"] as? JsonArray ?: JsonArray(emptyList())
        val lines = linesArray.mapIndexedNotNull { idx, elem ->
            val obj = elem as? JsonObject ?: return@mapIndexedNotNull null
            val desc = obj.stringOrNull("rawDescription")?.trim()?.takeIf { it.length >= 2 }
                ?: return@mapIndexedNotNull null
            val qty = obj.decimalUpToScaleOrNull("qty", maxScale = 3)?.takeIf { it > BigDecimal.ZERO }
                ?: return@mapIndexedNotNull null
            val rate = obj.decimalOrNull("purchaseRate")?.takeIf { it >= BigDecimal.ZERO } ?: return@mapIndexedNotNull null
            val disc = obj.decimalOrNull("lineDiscount")?.max(BigDecimal.ZERO) ?: BigDecimal.ZERO
            val gst = obj.decimalOrNull("gstRate")?.coerceIn(BigDecimal.ZERO, BigDecimal("100")) ?: BigDecimal.ZERO
            val mrp = obj.decimalOrNull("mrp")?.takeIf { it > BigDecimal.ZERO }
            val lineTotal = obj.decimalOrNull("lineTotal")
            val isCreditable = classification == "INVOICED" && gst > BigDecimal.ZERO

            ExtractedInvoiceLine(
                lineNumber = idx + 1,
                rawDescription = desc,
                qty = qty,
                purchaseRate = InvoiceMathVerifier.round2(rate),
                lineDiscount = InvoiceMathVerifier.round2(disc),
                hsnCode = obj.stringOrNull("hsnCode"),
                gstRate = InvoiceMathVerifier.round2(gst),
                lineTotal = lineTotal?.let(InvoiceMathVerifier::round2),
                unit = obj.stringOrNull("unit")?.lowercase(Locale.ROOT),
                mrp = mrp?.let(InvoiceMathVerifier::round2),
                isTaxCreditable = isCreditable,
            )
        }

        if (lines.isEmpty()) return null
        return ParsedInvoiceHeader(
            supplierName = supplierName,
            supplierGstin = supplierGstin,
            supplierPhone = supplierPhone,
            supplierInvoiceNo = supplierInvoiceNo,
            purchaseDateIso = purchaseDateIso,
            documentClassification = classification,
            freight = freight,
            purchaseDiscount = purchaseDiscount,
            otherAdjustments = otherAdjustments,
            printedBillTotal = printedBillTotal,
            lines = lines,
            usedAiFallback = true,
        )
    }

    private fun extractJsonObjectSlice(text: String): String? {
        val start = text.indexOf('{')
        val end = text.lastIndexOf('}')
        if (start < 0 || end <= start) return null
        return text.substring(start, end + 1)
    }

    private fun scaleDownForNpu(source: Bitmap): Bitmap {
        val maxSide = maxOf(source.width, source.height)
        if (maxSide <= MAX_IMAGE_DIM_PX) return source
        val ratio = MAX_IMAGE_DIM_PX.toDouble() / maxSide.toDouble()
        val targetW = (source.width * ratio).toInt().coerceAtLeast(1)
        val targetH = (source.height * ratio).toInt().coerceAtLeast(1)
        return Bitmap.createScaledBitmap(source, targetW, targetH, true)
    }

    private fun buildExtractionPrompt(rawOcrText: String): String = buildString {
        appendLine("Extract this Indian supplier invoice/estimate into ONE strict JSON object. No markdown, no prose.")
        appendLine("Rules:")
        appendLine("- Return all numbers as decimal strings (e.g. \"317.80\").")
        appendLine("- Option A pricing: purchaseRate is tax-exclusive Rate (or MRP if bill prints MRP as Rate and backs out tax via discount). lineDiscount is total discount rupee amount for that line.")
        appendLine("- Leave mrp as null when the bill only prints a dealer price (D.P., Rate w Gst, or tax-inclusive dealer Rate). Only set mrp when retail MRP or Rate (Incl. of Tax) is explicitly printed.")
        appendLine("- For non-GST cash/credit memos or estimates, set documentClassification=\"UNBILLED\" and gstRate=\"0\".")
        appendLine("- Put round-off and packing charges in otherAdjustments (negative if subtracted). Put freight in freight.")
        appendLine("- If buyer name appears at top with no supplier header, set supplierName to null.")
        appendLine("JSON schema:")
        appendLine("""{"supplierName":string|null,"supplierGstin":string|null,"supplierPhone":string|null,"supplierInvoiceNo":string|null,"purchaseDateIso":"YYYY-MM-DD"|null,"documentClassification":"INVOICED"|"UNBILLED","freight":string|null,"purchaseDiscount":string|null,"otherAdjustments":string|null,"printedBillTotal":string|null,"lines":[{"rawDescription":string,"qty":string,"unit":string|null,"purchaseRate":string,"lineDiscount":string|null,"hsnCode":string|null,"gstRate":string,"mrp":string|null,"lineTotal":string|null}]}""")
        if (rawOcrText.isNotBlank()) {
            appendLine("OCR text hint:")
            appendLine(rawOcrText.take(4000))
        }
    }

    private fun JsonObject.stringOrNull(key: String): String? {
        val el: JsonElement = this[key] ?: return null
        if (el is JsonNull) return null
        val prim = el as? JsonPrimitive ?: return null
        return prim.content.trim().takeIf { it.isNotEmpty() && !it.equals("null", ignoreCase = true) }
    }

    private fun JsonObject.decimalOrNull(key: String): BigDecimal? {
        val raw = stringOrNull(key)?.replace(",", "")?.replace("₹", "")?.trim() ?: return null
        return runCatching { BigDecimal(raw).setScale(2, RoundingMode.HALF_UP) }.getOrNull()
    }

    private fun JsonObject.decimalUpToScaleOrNull(key: String, maxScale: Int): BigDecimal? {
        val raw = stringOrNull(key)?.replace(",", "")?.replace("₹", "")?.trim() ?: return null
        return runCatching {
            val parsed = BigDecimal(raw)
            if (parsed.scale() > maxScale) parsed.setScale(maxScale, RoundingMode.HALF_UP) else parsed
        }.getOrNull()
    }

    private fun BigDecimal.coerceIn(min: BigDecimal, max: BigDecimal): BigDecimal =
        this.max(min).min(max)
}
