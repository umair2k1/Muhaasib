package com.muhaasib.app.data.offline

import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId

/**
 * Mirrors backend `InvoiceNumberFormatter` (CGST Rule 46(b) FY-consecutive format,
 * max 16 chars: `<BRANCH>/<FY>/<NNNNNN>`) for offline bills drawn from pre-allocated ranges.
 */
object InvoiceNumberFormatter {
    private val INDIA_ZONE: ZoneId = ZoneId.of("Asia/Kolkata")

    fun financialYearLabel(epochMs: Long, zoneId: ZoneId = INDIA_ZONE): String =
        financialYearLabel(Instant.ofEpochMilli(epochMs).atZone(zoneId).toLocalDate())

    fun financialYearLabel(businessDate: LocalDate): String {
        val fyStartYear = if (businessDate.monthValue >= 4) businessDate.year else businessDate.year - 1
        val fyStartShort = fyStartYear % 100
        val fyEndShort = (fyStartYear + 1) % 100
        return "${fyStartShort.toString().padStart(2, '0')}-${fyEndShort.toString().padStart(2, '0')}"
    }

    fun seriesKeyFor(fyLabel: String): String = "FY$fyLabel"

    fun formatFyConsecutive(branchCode: String, fyLabel: String, sequence: Int): String {
        require(branchCode.isNotBlank()) { "Branch code is required." }
        require(sequence > 0) { "Invoice sequence must be positive." }
        val formatted = "${branchCode.trim().uppercase(java.util.Locale.ROOT)}/${fyLabel.trim()}/${sequence.toString().padStart(6, '0')}"
        require(formatted.length <= 16) {
            "Invoice number '$formatted' exceeds the 16-character Rule 46(b) limit."
        }
        return formatted
    }
}
