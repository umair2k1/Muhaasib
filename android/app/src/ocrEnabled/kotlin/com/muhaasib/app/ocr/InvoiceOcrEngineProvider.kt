package com.muhaasib.app.ocr

import android.content.Context
import com.muhaasib.ocr.CatalogueCandidate
import com.muhaasib.ocr.MlKitInvoiceOcrEngine

/**
 * Active binding compiled ONLY when `muhaasib.enableInvoiceOcr=true` (default).
 * Delegates all image/PDF text extraction and catalogue matching to `:feature-invoice-ocr`
 * strictly on-device.
 */
object InvoiceOcrEngineProvider {
    fun create(context: Context): InvoiceOcrBridge = ActiveMlKitBridge(context.applicationContext)

    private class ActiveMlKitBridge(context: Context) : InvoiceOcrBridge {
        private val engine = MlKitInvoiceOcrEngine(context)

        override val isModulePresent: Boolean = true

        override suspend fun extractInvoice(
            fileBytes: ByteArray,
            mimeType: String,
            catalogue: List<OcrCatalogueItem>,
        ): OcrExtractionResult {
            val candidates = catalogue.map { item ->
                CatalogueCandidate(
                    productId = item.productId,
                    productName = item.productName,
                    productVariantId = item.productVariantId,
                    variantName = item.variantName,
                    sku = item.sku,
                    barcodes = item.barcodes,
                    hsnCode = item.hsnCode,
                    gstRate = item.gstRate,
                    purchasePrice = item.purchasePrice,
                    unitOfMeasure = item.unitOfMeasure,
                )
            }
            val result = engine.extractInvoice(fileBytes, mimeType, candidates)
            return OcrExtractionResult(
                engineName = result.engineName,
                engineVersion = result.engineVersion,
                onDeviceProcessed = result.onDeviceProcessed,
                rawOcrText = result.rawOcrText,
                pageCount = result.pageCount,
                supplierName = result.header.supplierName,
                supplierGstin = result.header.supplierGstin,
                supplierPhone = result.header.supplierPhone,
                supplierInvoiceNo = result.header.supplierInvoiceNo,
                purchaseDateIso = result.header.purchaseDateIso,
                freight = result.header.freight,
                purchaseDiscount = result.header.purchaseDiscount,
                printedBillTotal = result.header.printedBillTotal,
                lines = result.matchedLines.map { m ->
                    OcrExtractedLine(
                        lineNumber = m.extracted.lineNumber,
                        rawDescription = m.extracted.rawDescription,
                        matchedProductId = m.matchedProductId,
                        matchedProductVariantId = m.matchedProductVariantId,
                        matchedProductName = m.matchedProductName,
                        matchedVariantName = m.matchedVariantName,
                        matchStatus = m.matchStatus.name,
                        matchConfidencePercent = m.matchConfidencePercent,
                        isUncertain = m.isUncertain,
                        qty = m.extracted.qty,
                        purchaseRate = m.extracted.purchaseRate,
                        lineDiscount = m.extracted.lineDiscount,
                        hsnCode = m.extracted.hsnCode,
                        gstRate = m.extracted.gstRate,
                        unit = m.extracted.unit,
                    )
                },
            )
        }
    }
}
