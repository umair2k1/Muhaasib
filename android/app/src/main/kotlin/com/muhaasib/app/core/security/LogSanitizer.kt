package com.muhaasib.app.core.security

/**
 * Redacts Bearer tokens, JWTs, refresh tokens, passwords, and raw encryption keys before logging.
 */
object LogSanitizer {
    private val bearerRegex = Regex("""(?i)\bBearer\s+[A-Za-z0-9\-._~+/]+=*""")
    private val jwtRegex = Regex("""\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b""")
    private val secretKeyValueRegex = Regex(
        """(?i)(accessToken|refreshToken|password|passphrase|dek|masterKey|signingKey|cookie)\s*([:=])\s*("[^"]*"|'[^']*'|[^\s,;]+)""",
    )

    fun redact(input: String?): String {
        if (input.isNullOrEmpty()) return ""
        var out = bearerRegex.replace(input, "Bearer [REDACTED]")
        out = jwtRegex.replace(out, "[REDACTED_JWT]")
        out = secretKeyValueRegex.replace(out) { match ->
            "${match.groupValues[1]}${match.groupValues[2]}[REDACTED]"
        }
        return out
    }
}
