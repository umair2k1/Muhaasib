package com.muhaasib.app

import com.muhaasib.app.core.diagnostics.ErrorDiagnosticContext
import com.muhaasib.app.core.diagnostics.ErrorDiagnosticFormatter
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ApiProblemParser
import com.muhaasib.app.core.security.LogSanitizer
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ErrorDiagnosticFormatterTest {

    @Test
    fun formatMarkdown_includesAllDiagnosticFields() {
        val error = ApiError(
            code = "internal_error",
            message = "An unexpected error occurred.",
            httpStatus = 500,
            correlationId = "corr-1234",
            traceId = "trace-5678",
            title = "Internal Server Error",
            requestMethod = "POST",
            requestPath = "/api/pos/checkout",
            exceptionSummary = "HttpException: 500",
            occurredAtUtc = "2026-12-19T01:20:00Z",
        )
        val context = ErrorDiagnosticContext(
            screenContext = "POS",
            appVersion = "1.0.0 (1)",
            serverBaseUrl = "https://muhaasib.example.com",
            deviceName = "OnePlus CPH2723",
            deviceId = "android-abc123",
            activeBranchId = "branch-uuid-1",
            activeBranchCode = "S01",
            userRole = "Owner",
        )

        val output = ErrorDiagnosticFormatter.formatMarkdown(error = error, context = context)

        assertTrue(output.contains("### Muhaasib Android Error Report"))
        assertTrue(output.contains("2026-12-19T01:20:00Z"))
        assertTrue(output.contains("POS"))
        assertTrue(output.contains("1.0.0 (1)"))
        assertTrue(output.contains("https://muhaasib.example.com"))
        assertTrue(output.contains("OnePlus CPH2723 (android-abc123)"))
        assertTrue(output.contains("S01 (branch-uuid-1)"))
        assertTrue(output.contains("Owner"))
        assertTrue(output.contains("`internal_error`"))
        assertTrue(output.contains("500"))
        assertTrue(output.contains("Internal Server Error"))
        assertTrue(output.contains("`corr-1234`"))
        assertTrue(output.contains("`trace-5678`"))
        assertTrue(output.contains("`POST /api/pos/checkout`"))
        assertTrue(output.contains("`HttpException: 500`"))
    }

    @Test
    fun formatMarkdown_redactsTokensPasswordsPinsAndCardNumbers() {
        val secretJwt = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.abcDEF1234567890"
        val error = ApiError(
            code = "auth_failure",
            message = "Failed with Bearer my-secret-token password=SuperSecret123 pin=4829 cardNumber=4111 1111 1111 1234",
            exceptionSummary = "accessToken=$secretJwt refreshToken=rt_xyz999 cvv=123 card 4532-0151-1283-0366",
        )

        val output = ErrorDiagnosticFormatter.formatMarkdown(error = error)

        assertFalse(output.contains("my-secret-token"))
        assertFalse(output.contains("SuperSecret123"))
        assertFalse(output.contains("4829"))
        assertFalse(output.contains("4111 1111 1111 1234"))
        assertFalse(output.contains("1234"))
        assertFalse(output.contains("0366"))
        assertFalse(output.contains(secretJwt))
        assertFalse(output.contains("rt_xyz999"))
        assertTrue(output.contains("[REDACTED]"))
        assertTrue(output.contains("[REDACTED_CARD]"))
    }

    @Test
    fun parseHttpError_populatesTraceMethodPathAndTimestamp() {
        val parsed = ApiProblemParser.parseHttpError(
            statusCode = 422,
            rawBody = """{"code":"invalid_amount","title":"Invalid Amount","correlationId":"c-1","traceId":"t-2"}""",
            requestMethod = "POST",
            requestPath = "/api/sales/checkout",
        )

        assertTrue(parsed.code == "invalid_amount")
        assertTrue(parsed.title == "Invalid Amount")
        assertTrue(parsed.correlationId == "c-1")
        assertTrue(parsed.traceId == "t-2")
        assertTrue(parsed.requestMethod == "POST")
        assertTrue(parsed.requestPath == "/api/sales/checkout")
        assertTrue(!parsed.occurredAtUtc.isNullOrBlank())
    }

    @Test
    fun logSanitizer_redactsSensitiveKeyValuesAndCards() {
        val raw = "apiKey: sk_live_123456, secret=topsecret, card 4532-0151-1283-0366"
        val redacted = LogSanitizer.redact(raw)

        assertFalse(redacted.contains("sk_live_123456"))
        assertFalse(redacted.contains("topsecret"))
        assertFalse(redacted.contains("4532-0151-1283-0366"))
        assertTrue(redacted.contains("[REDACTED]"))
        assertTrue(redacted.contains("[REDACTED_CARD]"))
    }

    @Test
    fun formatMarkdown_stripsCredentialsQueryAndFragmentFromServerUrl() {
        val error = ApiError(code = "bad_url", message = "Connection failed")
        val context = ErrorDiagnosticContext(
            screenContext = "Login",
            serverBaseUrl = "https://operator:secretpass@muhaasib.example.com:8443/api/?session=opaque#frag",
        )

        val output = ErrorDiagnosticFormatter.formatMarkdown(error = error, context = context)

        assertTrue(output.contains("https://muhaasib.example.com:8443/api"))
        assertFalse(output.contains("operator"))
        assertFalse(output.contains("secretpass"))
        assertFalse(output.contains("session=opaque"))
        assertFalse(output.contains("#frag"))
    }

    @Test
    fun formatMarkdown_omitsMalformedServerUrl() {
        val error = ApiError(code = "bad_url", message = "Connection failed")
        val context = ErrorDiagnosticContext(
            screenContext = "Login",
            serverBaseUrl = "not a valid url with secret=123",
        )

        val output = ErrorDiagnosticFormatter.formatMarkdown(error = error, context = context)

        assertFalse(output.contains("Server URL"))
        assertFalse(output.contains("secret=123"))
    }

    @Test
    fun logSanitizer_redactsQuotedJsonSecretKeys() {
        val raw = """Rejected payload: {"pin":"4829","password":"my-password","signingKey":"key-xyz"}"""
        val redacted = LogSanitizer.redact(raw)

        assertFalse(redacted.contains("4829"))
        assertFalse(redacted.contains("my-password"))
        assertFalse(redacted.contains("key-xyz"))
        assertTrue(redacted.contains("[REDACTED]"))
    }

    @Test
    fun fromException_redactsFullMessageBeforeTruncating() {
        val padding = "x".repeat(295)
        val ex = RuntimeException("""$padding password="correct horse battery staple"""")
        val err = ApiProblemParser.fromException(ex)

        assertFalse(err.exceptionSummary.orEmpty().contains("correct"))
        assertFalse(err.exceptionSummary.orEmpty().contains("horse"))
    }

    @Test
    fun formatMarkdown_redactsSecretsInServerUrlPath() {
        val error = ApiError(code = "bad_url", message = "Connection failed")
        val context = ErrorDiagnosticContext(
            screenContext = "Login",
            serverBaseUrl = "https://muhaasib.example.com/apiKey=operator-secret/",
        )

        val output = ErrorDiagnosticFormatter.formatMarkdown(error = error, context = context)

        assertFalse(output.contains("operator-secret"))
        assertTrue(output.contains("apiKey=[REDACTED]"))
    }

    @Test
    fun logSanitizer_redactsEscapedQuotesInsideQuotedSecretValues() {
        val raw = """{"password":"a\"b c"}"""
        val redacted = LogSanitizer.redact(raw)

        assertFalse(redacted.contains("b c"))
        assertTrue(redacted.contains("[REDACTED]"))

        val httpErr = ApiProblemParser.parseHttpError(
            statusCode = 400,
            rawBody = """{"code":"bad_request","title":"Bad input: {\"password\":\"a\\\"b c\"}"}""",
        )
        assertFalse(httpErr.message.contains("b c"))
        assertTrue(httpErr.message.contains("[REDACTED]"))
    }

    @Test
    fun formatMarkdown_preservesGuidCorrelationAndTraceIdsWithManyDigits() {
        val guid = "12345678-1234-5678-9abc-def012345678"
        val error = ApiError(
            code = "internal_error",
            message = "Failure",
            correlationId = guid,
            traceId = guid,
            deviceId = "dev-$guid",
        )

        val output = ErrorDiagnosticFormatter.formatMarkdown(error = error)

        assertTrue(output.contains("`$guid`"))
        assertFalse(output.contains("[REDACTED_CARD]"))
    }
}
