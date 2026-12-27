package com.muhaasib.app.ocr

import android.content.Context
import com.muhaasib.ocr.CatalogueCandidate
import com.muhaasib.ocr.MlKitInvoiceOcrEngine

/**
 * Active binding compiled ONLY when `muhaasib.enableInvoiceOcr=true` (default).
 * Delegates all image/PDF text extraction, template parsing, optional NPU AI fallback,
 * and catalogue matching to `:feature-invoice-ocr` strictly on-device.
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
            allowAiFallback: Boolean,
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
            val result = engine.extractInvoice(fileBytes, mimeType, candidates, allowAiFallback = allowAiFallback)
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
                documentClassification = result.header.documentClassification,
                freight = result.header.freight,
                purchaseDiscount = result.header.purchaseDiscount,
                otherAdjustments = result.header.otherAdjustments,
                printedBillTotal = result.header.printedBillTotal,
                templateId = result.header.templateId,
                mathVerified = result.header.mathVerified,
                mathDiscrepancy = result.header.mathDiscrepancy,
                usedAiFallback = result.header.usedAiFallback,
                aiFallbackNote = result.header.aiFallbackNote,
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
                        mrp = m.extracted.mrp,
                        isTaxCreditable = m.extracted.isTaxCreditable,
                    )
                },
            )
        }

        override suspend fun checkAiEligibility(): OcrAiEligibilityInfo {
            val status = engine.checkAiStatus()
            return OcrAiEligibilityInfo(
                moduleCompiledIn = true,
                ramEligible = status.availability != com.muhaasib.ocr.OnDeviceAiAvailability.LOW_RAM,
                availability = status.availability.name,
                totalRamGbDisplay = status.totalRamGbDisplay,
                message = status.message,
            )
        }
    }
}
