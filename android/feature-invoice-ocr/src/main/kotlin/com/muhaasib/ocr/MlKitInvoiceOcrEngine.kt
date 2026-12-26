package com.muhaasib.ocr

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.pdf.PdfRenderer
import android.net.Uri
import android.os.ParcelFileDescriptor
import com.google.android.gms.tasks.Task
import com.google.mlkit.vision.common.InputImage
import com.google.mlkit.vision.text.TextRecognition
import com.google.mlkit.vision.text.latin.TextRecognizerOptions
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import java.io.File
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/**
 * 100% on-device invoice OCR engine backed by bundled ML Kit Latin Text Recognition
 * (`com.google.mlkit:text-recognition:16.0.1`) and Android's built-in [PdfRenderer].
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
    ): ExtractedInvoiceResult = withContext(Dispatchers.IO) {
        require(fileBytes.isNotEmpty()) { "Source invoice file cannot be empty." }

        val canonicalMime = mimeType.substringBefore(';').trim().lowercase()
        val recognizer = TextRecognition.getClient(TextRecognizerOptions.DEFAULT_OPTIONS)
        try {
            val (rawText, pageCount) = when (canonicalMime) {
                "application/pdf" -> recognizePdf(fileBytes, recognizer)
                "image/jpeg", "image/png", "image/webp" -> recognizeImage(fileBytes, canonicalMime, recognizer)
                else -> throw IllegalArgumentException("Unsupported invoice MIME type: $canonicalMime")
            }
            val parsed = InvoiceTextParser.parse(rawText)
            val matched = InvoiceCatalogueMatcher.matchLines(parsed.lines, candidates)
            ExtractedInvoiceResult(
                engineName = engineName,
                engineVersion = engineVersion,
                onDeviceProcessed = true,
                rawOcrText = rawText.take(MAX_RAW_TEXT_CHARS),
                pageCount = pageCount,
                header = parsed,
                matchedLines = matched,
            )
        } finally {
            recognizer.close()
        }
    }

    private suspend fun recognizeImage(
        bytes: ByteArray,
        mimeType: String,
        recognizer: com.google.mlkit.vision.text.TextRecognizer,
    ): Pair<String, Int> {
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
            return result.text to 1
        } finally {
            tempFile.delete()
        }
    }

    private suspend fun recognizePdf(
        bytes: ByteArray,
        recognizer: com.google.mlkit.vision.text.TextRecognizer,
    ): Pair<String, Int> {
        val tempFile = File.createTempFile("ocr_pdf_", ".pdf", context.cacheDir)
        try {
            tempFile.writeBytes(bytes)
            ParcelFileDescriptor.open(tempFile, ParcelFileDescriptor.MODE_READ_ONLY).use { pfd ->
                PdfRenderer(pfd).use { renderer ->
                    val pagesToProcess = renderer.pageCount.coerceAtMost(MAX_PDF_PAGES)
                    val combined = StringBuilder()
                    for (index in 0 until pagesToProcess) {
                        renderer.openPage(index).use { page ->
                            val scale = (TARGET_PDF_WIDTH_PX.toDouble() / page.width.coerceAtLeast(1))
                                .coerceIn(1.0, MAX_PDF_SCALE)
                            val width = (page.width * scale).toInt().coerceIn(1, MAX_BITMAP_DIM_PX)
                            val height = (page.height * scale).toInt().coerceIn(1, MAX_BITMAP_DIM_PX)
                            val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
                            try {
                                Canvas(bitmap).drawColor(Color.WHITE)
                                page.render(bitmap, null, null, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY)
                                val input = InputImage.fromBitmap(bitmap, 0)
                                val text = recognizer.process(input).awaitResult().text
                                if (text.isNotBlank()) {
                                    if (combined.isNotEmpty()) combined.append("\n\n")
                                    combined.append(text)
                                }
                            } finally {
                                bitmap.recycle()
                            }
                        }
                    }
                    return combined.toString() to pagesToProcess
                }
            }
        } finally {
            tempFile.delete()
        }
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
        private const val MAX_RAW_TEXT_CHARS = 65_536
    }
}
