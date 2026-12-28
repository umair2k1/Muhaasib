package com.muhaasib.app.core.network

import android.os.Build
import com.muhaasib.app.BuildConfig
import com.muhaasib.app.core.security.SessionVault
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.Interceptor
import okhttp3.Response
import java.io.IOException
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

internal class SessionGenerationMismatchException(message: String) : IOException(message)

@Singleton
class DeviceIdentityProvider @Inject constructor(
    private val sessionVault: SessionVault,
) {
    fun deviceId(): String = sessionVault.getOrCreateDeviceId()

    fun friendlyName(): String {
        val manufacturer = Build.MANUFACTURER?.trim().orEmpty()
        val model = Build.MODEL?.trim().orEmpty()
        val combined = listOf(manufacturer, model).filter { it.isNotEmpty() }.joinToString(" ")
        return combined.ifEmpty { "Android POS Device" }.take(64)
    }

    fun platform(): String = "Android"
}

data class SessionGenerationTag(val generation: Long)

/**
 * Pins the exact `X-Branch-Id` header value (including explicit omission when [branchId] is null)
 * so idempotent retries never drift when the session's active branch changes.
 */
data class ExplicitBranchHeaderTag(val branchId: String?)

internal fun apiRelativePath(requestUrl: HttpUrl, baseUrl: String?): String {
    val path = requestUrl.encodedPath
    val parsedBase = baseUrl?.trim()?.takeIf { it.isNotEmpty() }
        ?.let { SessionVault.normalizeBaseUrl(it).toHttpUrlOrNull() }
    val basePath = parsedBase?.encodedPath?.trimEnd('/').orEmpty()
    if (basePath.isNotEmpty() && (path == basePath || path.startsWith("$basePath/"))) {
        val stripped = path.removePrefix(basePath)
        return if (stripped.startsWith("/")) stripped else "/$stripped"
    }
    return path
}

internal fun matchesApiPrefix(relativePath: String, prefix: String): Boolean =
    relativePath == prefix || relativePath.startsWith("$prefix/")

/**
 * Attaches required correlation, device, client-platform, operation-id, branch, and bearer headers.
 */
@Singleton
class MuhaasibHeadersInterceptor @Inject constructor(
    private val sessionVault: SessionVault,
    private val deviceIdentityProvider: DeviceIdentityProvider,
) : Interceptor {

    override fun intercept(chain: Interceptor.Chain): Response {
        val original = chain.request()
        val requiredGeneration = original.tag(SessionGenerationTag::class.java)?.generation
        val (generation, session) = sessionVault.snapshotWithGeneration()
        if (requiredGeneration != null && generation != requiredGeneration) {
            throw SessionGenerationMismatchException(
                "Session changed before request dispatch (expected generation $requiredGeneration, current $generation).",
            )
        }
        val effectiveBaseUrl = session?.serverBaseUrl?.takeIf { it.isNotBlank() } ?: sessionVault.getServerBaseUrl()
        val path = apiRelativePath(original.url, effectiveBaseUrl)

        val builder = original.newBuilder()
            .header("X-Device-Id", deviceIdentityProvider.deviceId())
            .header("X-Client-Platform", "android")
            .header("X-App-Version", BuildConfig.VERSION_NAME)

        if (original.header("X-Correlation-ID").isNullOrBlank()) {
            builder.header("X-Correlation-ID", UUID.randomUUID().toString())
        }

        val idempotencyKey = original.header("Idempotency-Key")
        if (!idempotencyKey.isNullOrBlank() && original.header("X-Operation-Id").isNullOrBlank()) {
            builder.header("X-Operation-Id", idempotencyKey)
        }

        val isAnonymousEndpoint = matchesApiPrefix(path, "/api/auth/login")
            || matchesApiPrefix(path, "/api/auth/refresh")
            || matchesApiPrefix(path, "/api/auth/logout")
            || matchesApiPrefix(path, "/api/devices/enroll")
            || matchesApiPrefix(path, "/api/tenant/public-profile")

        val matchesPinnedOrigin = session == null || SessionVault.matchesSessionOrigin(original.url, session.serverBaseUrl)

        if (!isAnonymousEndpoint && session != null && matchesPinnedOrigin) {
            if (original.tag(SessionGenerationTag::class.java) == null) {
                builder.tag(SessionGenerationTag::class.java, SessionGenerationTag(generation))
            }
            if (original.header("Authorization").isNullOrBlank()) {
                builder.header("Authorization", "Bearer ${session.accessToken}")
            }
        }

        val explicitBranchTag = original.tag(ExplicitBranchHeaderTag::class.java)
        if (explicitBranchTag != null) {
            val pinned = explicitBranchTag.branchId?.trim()?.takeIf { it.isNotEmpty() }
            if (pinned != null) {
                builder.header("X-Branch-Id", pinned)
            } else {
                builder.removeHeader("X-Branch-Id")
            }
        } else if (!path.startsWith("/api/auth/") && session?.activeBranchId != null && matchesPinnedOrigin && original.header("X-Branch-Id").isNullOrBlank()) {
            builder.header("X-Branch-Id", session.activeBranchId)
        }

        return chain.proceed(builder.build())
    }
}
