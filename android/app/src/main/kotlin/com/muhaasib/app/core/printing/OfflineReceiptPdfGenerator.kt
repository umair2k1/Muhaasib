package com.muhaasib.app.core.printing

import android.content.Context
import android.graphics.Paint
import android.graphics.Typeface
import android.graphics.pdf.PdfDocument
import com.muhaasib.app.ui.components.PdfPrintHelper
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.ByteArrayOutputStream

/**
 * Generates an offline customer-facing PDF receipt on-device using Android's PdfDocument
 * so workers can print via system print services (Wi-Fi/Mopria/PDF) with zero internet access.
 */
object OfflineReceiptPdfGenerator {
    private const val PAGE_WIDTH_PT = 300
    private const val MARGIN_PT = 14f
    private const val LINE_HEIGHT_PT = 13f

    fun renderPdfBytes(receipt: PrintableReceipt, charsPerLine: Int = 36): ByteArray {
        val lines = EscPosReceiptFormatter.formatPlainText(receipt, charsPerLine, asciiOnly = false).lines()
        val pageHeightPt = ((lines.size + 4) * LINE_HEIGHT_PT + MARGIN_PT * 2).toInt().coerceAtLeast(220)
        val doc = PdfDocument()
        try {
            val pageInfo = PdfDocument.PageInfo.Builder(PAGE_WIDTH_PT, pageHeightPt, 1).create()
            val page = doc.startPage(pageInfo)
            val canvas = page.canvas
            val paint = Paint().apply {
                typeface = Typeface.MONOSPACE
                textSize = 9.5f
                isAntiAlias = true
                color = android.graphics.Color.BLACK
            }
            var y = MARGIN_PT + LINE_HEIGHT_PT
            for (line in lines) {
                canvas.drawText(line, MARGIN_PT, y, paint)
                y += LINE_HEIGHT_PT
            }
            doc.finishPage(page)
            val out = ByteArrayOutputStream()
            doc.writeTo(out)
            return out.toByteArray()
        } finally {
            doc.close()
        }
    }

    suspend fun printReceipt(
        context: Context,
        config: PrinterConfig,
        receipt: PrintableReceipt,
        ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
        mainDispatcher: CoroutineDispatcher = Dispatchers.Main,
    ): Result<String> {
        val unicodeNote = if (config.mode != PrinterMode.SYSTEM_PDF && EscPosReceiptFormatter.containsNonAscii(receipt)) {
            " Note: Non-ASCII characters were replaced for raw ESC/POS; use System PDF to print Hindi/Urdu scripts."
        } else {
            ""
        }
        return when (config.mode) {
            PrinterMode.WIFI_LAN -> {
                val bytes = withContext(ioDispatcher) {
                    EscPosReceiptFormatter.buildEscPosBytes(receipt, config.charsPerLine)
                }
                LanEscPosPrinter.send(config.wifiHost, config.wifiPort, bytes)
                    .map { "Sent ${receipt.invoiceNumber} to Wi-Fi printer (${config.wifiHost}:${config.wifiPort}).$unicodeNote" }
            }
            PrinterMode.BLUETOOTH -> {
                val bytes = withContext(ioDispatcher) {
                    EscPosReceiptFormatter.buildEscPosBytes(receipt, config.charsPerLine)
                }
                BluetoothEscPosPrinter.send(context, config.bluetoothAddress, bytes)
                    .map { "Sent ${receipt.invoiceNumber} to Bluetooth printer (${config.bluetoothName.ifBlank { config.bluetoothAddress }}).$unicodeNote" }
            }
            PrinterMode.SYSTEM_PDF -> {
                val pdfBytes = withContext(ioDispatcher) {
                    renderPdfBytes(
                        receipt,
                        charsPerLine = if (config.paperWidthMm >= PrinterConfig.PAPER_80MM) 44 else 34,
                    )
                }
                val safeName = receipt.invoiceNumber.replace('/', '_')
                val launched = withContext(mainDispatcher) {
                    PdfPrintHelper.printPdfBytes(context, "Muhaasib_$safeName", pdfBytes)
                }
                if (launched) {
                    Result.success("Opened print dialog for ${receipt.invoiceNumber}.")
                } else {
                    Result.failure(IllegalStateException("Print service is not available on this device."))
                }
            }
        }
    }
}
