package com.muhaasib.ocr

import java.math.BigDecimal

enum class MatchKind {
    EXACT_BARCODE,
    EXACT_SKU,
    EXACT_NAME,
    FUZZY_MATCH,
    UNMATCHED,
}

data class CatalogueCandidate(
    val productId: String,
    val productName: String,
    val productVariantId: String? = null,
    val variantName: String? = null,
    val sku: String? = null,
    val barcodes: List<String> = emptyList(),
    val hsnCode: String? = null,
    val gstRate: BigDecimal = BigDecimal.ZERO,
    val purchasePrice: BigDecimal = BigDecimal.ZERO,
    val unitOfMeasure: String = "pcs",
)

data class ExtractedInvoiceLine(
    val lineNumber: Int,
    val rawDescription: String,
    val qty: BigDecimal? = null,
    val purchaseRate: BigDecimal? = null,
    val lineDiscount: BigDecimal? = null,
    val hsnCode: String? = null,
    val gstRate: BigDecimal? = null,
    val lineTotal: BigDecimal? = null,
    val unit: String? = null,
    val mrp: BigDecimal? = null,
    val isTaxCreditable: Boolean = true,
)

data class MatchedInvoiceLine(
    val extracted: ExtractedInvoiceLine,
    val matchedProductId: String? = null,
    val matchedProductVariantId: String? = null,
    val matchedProductName: String? = null,
    val matchedVariantName: String? = null,
    val matchStatus: MatchKind = MatchKind.UNMATCHED,
    val matchConfidencePercent: Int = 0,
    val isUncertain: Boolean = true,
)

data class ParsedInvoiceHeader(
    val supplierName: String? = null,
    val supplierGstin: String? = null,
    val supplierPhone: String? = null,
    val supplierInvoiceNo: String? = null,
    val purchaseDateIso: String? = null,
    val documentClassification: String? = null,
    val freight: BigDecimal? = null,
    val purchaseDiscount: BigDecimal? = null,
    val otherAdjustments: BigDecimal? = null,
    val printedBillTotal: BigDecimal? = null,
    val lines: List<ExtractedInvoiceLine> = emptyList(),
    val templateId: String? = null,
    val mathVerified: Boolean = false,
    val mathDiscrepancy: BigDecimal? = null,
    val usedAiFallback: Boolean = false,
    val aiFallbackNote: String? = null,
)

data class ExtractedInvoiceResult(
    val engineName: String,
    val engineVersion: String,
    val onDeviceProcessed: Boolean = true,
    val rawOcrText: String,
    val pageCount: Int,
    val header: ParsedInvoiceHeader,
    val matchedLines: List<MatchedInvoiceLine>,
)
