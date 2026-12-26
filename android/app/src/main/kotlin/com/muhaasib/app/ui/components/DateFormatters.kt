package com.muhaasib.app.ui.components

import java.time.Instant
import java.time.LocalDate
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle
import java.time.temporal.ChronoUnit
import java.util.Locale

/**
 * Human-readable, locale-aware date and time formatters so raw ISO strings
 * (`2026-12-26`, `2026-12-01 to 2026-12-26`) never leak onto shopkeeper surfaces.
 */
object MuhaasibDateFormatters {

    fun friendlyDate(
        isoDate: String?,
        locale: Locale = Locale.getDefault(),
        zoneId: ZoneId = ZoneId.systemDefault(),
        today: LocalDate = LocalDate.now(zoneId),
        todayLabel: String = "Today",
        yesterdayLabel: String = "Yesterday",
    ): String {
        val parsed = parseLocalDate(isoDate, zoneId) ?: return isoDate.orEmpty()
        return when (ChronoUnit.DAYS.between(parsed, today)) {
            0L -> todayLabel
            1L -> yesterdayLabel
            else -> {
                val pattern = if (parsed.year == today.year) "d MMM" else "d MMM yyyy"
                DateTimeFormatter.ofPattern(pattern, locale).format(parsed)
            }
        }
    }

    fun friendlyDateRange(
        startIso: String?,
        endIso: String?,
        locale: Locale = Locale.getDefault(),
        zoneId: ZoneId = ZoneId.systemDefault(),
    ): String {
        val start = parseLocalDate(startIso, zoneId)
        val end = parseLocalDate(endIso, zoneId)
        if (start == null && end == null) return ""
        if (start == null) return DateTimeFormatter.ofPattern("d MMM yyyy", locale).format(end!!)
        if (end == null) return DateTimeFormatter.ofPattern("d MMM yyyy", locale).format(start)

        // Whole calendar month compresses cleanly to e.g. "Dec 2026".
        if (start.dayOfMonth == 1 &&
            start.year == end.year &&
            start.month == end.month &&
            end.dayOfMonth == end.lengthOfMonth()
        ) {
            return DateTimeFormatter.ofPattern("MMM yyyy", locale).format(start)
        }

        val startFmt = if (start.year == end.year) {
            DateTimeFormatter.ofPattern("d MMM", locale)
        } else {
            DateTimeFormatter.ofPattern("d MMM yyyy", locale)
        }
        val endFmt = DateTimeFormatter.ofPattern("d MMM yyyy", locale)
        return "${startFmt.format(start)} – ${endFmt.format(end)}"
    }

    fun friendlyDateTime(
        isoTimestamp: String?,
        locale: Locale = Locale.getDefault(),
        zoneId: ZoneId = ZoneId.systemDefault(),
        today: LocalDate = LocalDate.now(zoneId),
        todayLabel: String = "Today",
        yesterdayLabel: String = "Yesterday",
    ): String {
        val zoned = parseInstant(isoTimestamp)?.atZone(zoneId) ?: return isoTimestamp.orEmpty()
        val timeText = DateTimeFormatter.ofLocalizedTime(FormatStyle.SHORT)
            .withLocale(locale)
            .format(zoned.toLocalTime())
        val day = zoned.toLocalDate()
        return when (ChronoUnit.DAYS.between(day, today)) {
            0L -> "$todayLabel, $timeText"
            1L -> "$yesterdayLabel, $timeText"
            else -> {
                val pattern = if (day.year == today.year) "d MMM" else "d MMM yyyy"
                "${DateTimeFormatter.ofPattern(pattern, locale).format(day)}, $timeText"
            }
        }
    }

    fun friendlyEpochTime(
        epochMs: Long?,
        locale: Locale = Locale.getDefault(),
        zoneId: ZoneId = ZoneId.systemDefault(),
        today: LocalDate = LocalDate.now(zoneId),
        todayLabel: String = "Today",
        yesterdayLabel: String = "Yesterday",
    ): String? {
        if (epochMs == null || epochMs <= 0L) return null
        return friendlyDateTime(
            isoTimestamp = Instant.ofEpochMilli(epochMs).toString(),
            locale = locale,
            zoneId = zoneId,
            today = today,
            todayLabel = todayLabel,
            yesterdayLabel = yesterdayLabel,
        )
    }

    fun friendlyMonthYear(
        year: Int,
        month: Int,
        locale: Locale = Locale.getDefault(),
    ): String {
        val safeMonth = month.coerceIn(1, 12)
        return DateTimeFormatter.ofPattern("MMM yyyy", locale).format(LocalDate.of(year, safeMonth, 1))
    }

    private fun parseLocalDate(raw: String?, zoneId: ZoneId = ZoneId.systemDefault()): LocalDate? {
        val trimmed = raw?.trim()?.takeIf { it.isNotEmpty() } ?: return null
        if ('T' in trimmed || 't' in trimmed) {
            parseInstant(trimmed)?.atZone(zoneId)?.toLocalDate()?.let { return it }
        }
        return runCatching { LocalDate.parse(trimmed.take(10)) }.getOrNull()
    }

    private fun parseInstant(raw: String?): Instant? {
        val trimmed = raw?.trim()?.takeIf { it.isNotEmpty() } ?: return null
        return runCatching { Instant.parse(trimmed) }.getOrNull()
            ?: runCatching { OffsetDateTime.parse(trimmed).toInstant() }.getOrNull()
    }
}
