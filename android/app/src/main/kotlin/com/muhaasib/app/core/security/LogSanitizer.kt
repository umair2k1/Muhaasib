package com.muhaasib.app.core.security

/**
 * Redacts Bearer tokens, JWTs, refresh tokens, passwords, and raw encryption keys before logging.
 */
object LogSanitizer {
    private val bearerRegex = Regex("""(?i)\bBearer\s+[A-Za-z0-9\-._~+/]+=*""")
    private val jwtRegex = Regex("""\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b""")
    private val secretKeyValueRegex = Regex(
        """(?i)(["']?)(accessToken|refreshToken|access_token|refresh_token|password|passphrase|pin|dek|masterKey|signingKey|apiKey|api_key|secret|authorization|cookie|cvv|cvc|cardNumber|card_number)\1\s*([:=])\s*("(?:[^"\\]|\\.)*"|'(?:[^'\\]|\\.)*'|[^\s,;}]+)""",
    )
    private val cardDigitsRegex = Regex("""\b(?:\d[ -]*?){13,19}\b""")

    fun redact(input: String?, redactCards: Boolean = true): String {
        if (input.isNullOrEmpty()) return ""
        var out = bearerRegex.replace(input, "Bearer [REDACTED]")
        out = jwtRegex.replace(out, "[REDACTED_JWT]")
        if (redactCards) {
            out = cardDigitsRegex.replace(out) { match ->
                val digitCount = match.value.count { it.isDigit() }
                if (digitCount in 13..19) "[REDACTED_CARD]" else match.value
            }
        }
        out = secretKeyValueRegex.replace(out) { match ->
            "${match.groupValues[1]}${match.groupValues[2]}${match.groupValues[1]}${match.groupValues[3]}[REDACTED]"
        }
        return out
    }
}
