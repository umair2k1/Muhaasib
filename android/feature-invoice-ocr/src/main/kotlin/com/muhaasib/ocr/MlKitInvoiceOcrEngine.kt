package com.muhaasib.ocr

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Matrix
import android.graphics.pdf.PdfRenderer
import android.media.ExifInterface
import android.net.Uri
import android.os.ParcelFileDescriptor
import com.google.android.gms.tasks.Task
import com.google.mlkit.vision.common.InputImage
import com.google.mlkit.vision.text.Text
import com.google.mlkit.vision.text.TextRecognition
import com.google.mlkit.vision.text.latin.TextRecognizerOptions
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import java.io.ByteArrayInputStream
import java.io.File
import java.util.Locale
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/**
 * 100% on-device invoice OCR engine backed by:
 * - Stage 1: Bundled ML Kit Latin Text Recognition (`16.0.1`) with geometry-preserving
 *   bounding-box reconstruction across 6 printed supplier bill template families + Option A math verifier.
 * - Stage 2 (opt-in, gated by `>= 10 GiB` RAM & AICore availability): Gemini Nano on Hexagon NPU
 *   via `com.google.mlkit:genai-prompt` ONLY when deterministic extraction fails to match a template,
 *   fails footer math verification, or yields zero lines.
 *
 * Raw financial documents are processed strictly in local memory / app-private cache
 * (deleted immediately in `finally`) and are never uploaded to any third-party cloud service.
 */
class MlKitInvoiceOcrEngine(
    private val context: Context,
) : InvoiceOcrEngine {

    override val engineName: String = InvoiceOcrEngine.ON_DEVICE_ENGINE_NAME
    override val engineVersion: String = InvoiceOcrEngine.ON_DEVICE_ENGINE_VERSION

    override suspend fun extractInvoice(
        fileBytes: ByteArray,
        mimeType: String,
        candidates: List<CatalogueCandidate>,
    ): ExtractedInvoiceResult = extractInvoice(fileBytes, mimeType, candidates, allowAiFallback = false)

    override suspend fun extractInvoice(
        fileBytes: ByteArray,
        mimeType: String,
        candidates: List<CatalogueCandidate>,
        allowAiFallback: Boolean,
    ): ExtractedInvoiceResult = withContext(Dispatchers.IO) {
        require(fileBytes.isNotEmpty()) { "Source invoice file cannot be empty." }

        val canonicalMime = mimeType.substringBefore(';').trim().lowercase(Locale.ROOT)
        val recognizer = TextRecognition.getClient(TextRecognizerOptions.DEFAULT_OPTIONS)
        var previewBitmapForAi: Bitmap? = null
        try {
            val (ocrDoc, pageCount, aiBitmap) = when (canonicalMime) {
                "application/pdf" -> recognizePdf(fileBytes, recognizer, captureFirstPageBitmap = allowAiFallback)
                "image/jpeg", "image/png", "image/webp" -> recognizeImage(fileBytes, canonicalMime, recognizer, captureBitmap = allowAiFallback)
                else -> throw IllegalArgumentException("Unsupported invoice MIME type: $canonicalMime")
            }
            previewBitmapForAi = aiBitmap

            var parsed = InvoiceTemplates.parse(ocrDoc)
            var activeEngine = engineName

            val needsAiFallback = allowAiFallback && (
                parsed.templateId == null ||
                    !parsed.mathVerified ||
                    parsed.lines.isEmpty()
                )
            if (needsAiFallback) {
                val (aiHeader, aiNote) = OnDeviceGenAiInvoiceExtractor.extract(
                    context = context,
                    bitmap = previewBitmapForAi,
                    rawOcrText = ocrDoc.rawText,
                )
                if (aiHeader != null && (aiHeader.mathVerified || parsed.lines.isEmpty() || aiHeader.lines.size > parsed.lines.size)) {
                    parsed = aiHeader
                    activeEngine = InvoiceOcrEngine.ON_DEVICE_AI_ENGINE_NAME
                } else if (!aiNote.isNullOrBlank()) {
                    parsed = parsed.copy(aiFallbackNote = aiNote)
                }
            }

            val matched = InvoiceCatalogueMatcher.matchLines(parsed.lines, candidates)
            ExtractedInvoiceResult(
                engineName = activeEngine,
                engineVersion = engineVersion,
                onDeviceProcessed = true,
                rawOcrText = ocrDoc.rawText.take(MAX_RAW_TEXT_CHARS),
                pageCount = pageCount,
                header = parsed,
                matchedLines = matched,
            )
        } finally {
            if (previewBitmapForAi != null && !previewBitmapForAi.isRecycled) {
                previewBitmapForAi.recycle()
            }
            recognizer.close()
        }
    }

    suspend fun checkAiStatus(): OnDeviceAiStatus = OnDeviceGenAiInvoiceExtractor.checkAvailability(context)

    private suspend fun recognizeImage(
        bytes: ByteArray,
        mimeType: String,
        recognizer: com.google.mlkit.vision.text.TextRecognizer,
        captureBitmap: Boolean,
    ): Triple<OcrDocument, Int, Bitmap?> {
        val ext = when (mimeType) {
            "image/png" -> ".png"
            "image/webp" -> ".webp"
            else -> ".jpg"
        }
        val tempFile = File.createTempFile("ocr_img_", ext, context.cacheDir)
        try {
            tempFile.writeBytes(bytes)
            // InputImage.fromFilePath applies EXIF orientation automatically on-device.
            val input = InputImage.fromFilePath(context, Uri.fromFile(tempFile))
            val result = recognizer.process(input).awaitResult()
            val page = result.toOcrPage(input.width, input.height)
            val bitmapForAi = if (captureBitmap) {
                runCatching { decodeSampledOrientedBitmap(bytes, MAX_AI_BITMAP_DIM_PX) }.getOrNull()
            } else {
                null
            }
            return Triple(OcrDocument(pages = listOf(page), rawText = result.text), 1, bitmapForAi)
        } finally {
            tempFile.delete()
        }
    }

    private suspend fun recognizePdf(
        bytes: ByteArray,
        recognizer: com.google.mlkit.vision.text.TextRecognizer,
        captureFirstPageBitmap: Boolean,
    ): Triple<OcrDocument, Int, Bitmap?> {
        val tempFile = File.createTempFile("ocr_pdf_", ".pdf", context.cacheDir)
        try {
            tempFile.writeBytes(bytes)
            ParcelFileDescriptor.open(tempFile, ParcelFileDescriptor.MODE_READ_ONLY).use { pfd ->
                PdfRenderer(pfd).use { renderer ->
                    val pagesToProcess = renderer.pageCount.coerceAtMost(MAX_PDF_PAGES)
                    val combinedText = StringBuilder()
                    val pages = mutableListOf<OcrPage>()
                    var firstPageBitmap: Bitmap? = null
                    for (index in 0 until pagesToProcess) {
                        renderer.openPage(index).use { page ->
                            val scale = (TARGET_PDF_WIDTH_PX.toDouble() / page.width.coerceAtLeast(1))
                                .coerceIn(1.0, MAX_PDF_SCALE)
                            val width = (page.width * scale).toInt().coerceIn(1, MAX_BITMAP_DIM_PX)
                            val height = (page.height * scale).toInt().coerceIn(1, MAX_BITMAP_DIM_PX)
                            val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
                            var keepBitmap = false
                            try {
                                Canvas(bitmap).drawColor(Color.WHITE)
                                page.render(bitmap, null, null, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY)
                                val input = InputImage.fromBitmap(bitmap, 0)
                                val mlResult = recognizer.process(input).awaitResult()
                                pages.add(mlResult.toOcrPage(width, height))
                                if (mlResult.text.isNotBlank()) {
                                    if (combinedText.isNotEmpty()) combinedText.append("\n\n")
                                    combinedText.append(mlResult.text)
                                }
                                if (index == 0 && captureFirstPageBitmap) {
                                    firstPageBitmap = bitmap
                                    keepBitmap = true
                                }
                            } finally {
                                if (!keepBitmap) bitmap.recycle()
                            }
                        }
                    }
                    return Triple(
                        OcrDocument(pages = pages, rawText = combinedText.toString()),
                        pagesToProcess,
                        firstPageBitmap,
                    )
                }
            }
        } finally {
            tempFile.delete()
        }
    }

    private fun Text.toOcrPage(pageWidth: Int, pageHeight: Int): OcrPage {
        val spans = mutableListOf<OcrSpan>()
        for (block in textBlocks) {
            for (line in block.lines) {
                val elements = line.elements
                if (elements.isEmpty()) {
                    val box = line.boundingBox ?: continue
                    spans.add(OcrSpan(line.text, OcrBox(box.left, box.top, box.right, box.bottom)))
                } else {
                    for (el in elements) {
                        val box = el.boundingBox ?: line.boundingBox ?: continue
                        spans.add(OcrSpan(el.text, OcrBox(box.left, box.top, box.right, box.bottom)))
                    }
                }
            }
        }
        return OcrPage(width = pageWidth, height = pageHeight, spans = spans)
    }

    private fun decodeSampledOrientedBitmap(bytes: ByteArray, maxDimPx: Int): Bitmap? {
        val boundsOpts = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size, boundsOpts)
        if (boundsOpts.outWidth <= 0 || boundsOpts.outHeight <= 0) return null

        val decodeOpts = BitmapFactory.Options().apply {
            inSampleSize = calculateInSampleSize(boundsOpts.outWidth, boundsOpts.outHeight, maxDimPx)
        }
        val decoded = BitmapFactory.decodeByteArray(bytes, 0, bytes.size, decodeOpts) ?: return null
        val orientation = runCatching {
            ExifInterface(ByteArrayInputStream(bytes))
                .getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL)
        }.getOrDefault(ExifInterface.ORIENTATION_NORMAL)

        val matrix = Matrix()
        when (orientation) {
            ExifInterface.ORIENTATION_ROTATE_90 -> matrix.setRotate(90f)
            ExifInterface.ORIENTATION_ROTATE_180 -> matrix.setRotate(180f)
            ExifInterface.ORIENTATION_ROTATE_270 -> matrix.setRotate(270f)
            ExifInterface.ORIENTATION_FLIP_HORIZONTAL -> matrix.setScale(-1f, 1f)
            ExifInterface.ORIENTATION_FLIP_VERTICAL -> matrix.setScale(1f, -1f)
            ExifInterface.ORIENTATION_TRANSPOSE -> {
                matrix.setRotate(90f)
                matrix.postScale(-1f, 1f)
            }
            ExifInterface.ORIENTATION_TRANSVERSE -> {
                matrix.setRotate(270f)
                matrix.postScale(-1f, 1f)
            }
            else -> return decoded
        }

        val oriented = Bitmap.createBitmap(decoded, 0, 0, decoded.width, decoded.height, matrix, true)
        if (oriented !== decoded && !decoded.isRecycled) {
            decoded.recycle()
        }
        return oriented
    }

    private fun calculateInSampleSize(width: Int, height: Int, maxDimPx: Int): Int {
        var sampleSize = 1
        val longest = maxOf(width, height)
        while (longest / sampleSize > maxDimPx) {
            sampleSize *= 2
        }
        return sampleSize
    }

    private suspend fun <T> Task<T>.awaitResult(): T = suspendCancellableCoroutine { cont ->
        addOnSuccessListener { result ->
            if (cont.isActive) cont.resume(result)
        }
        addOnFailureListener { error ->
            if (cont.isActive) cont.resumeWithException(error)
        }
        addOnCanceledListener {
            if (cont.isActive) cont.cancel()
        }
    }

    companion object {
        private const val MAX_PDF_PAGES = 10
        private const val TARGET_PDF_WIDTH_PX = 1600
        private const val MAX_PDF_SCALE = 3.0
        private const val MAX_BITMAP_DIM_PX = 2400
        private const val MAX_AI_BITMAP_DIM_PX = 2048
        private const val MAX_RAW_TEXT_CHARS = 65_536
    }
}
