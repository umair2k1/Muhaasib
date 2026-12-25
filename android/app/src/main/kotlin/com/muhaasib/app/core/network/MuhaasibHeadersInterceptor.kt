package com.muhaasib.app.core.network

import android.os.Build
import com.muhaasib.app.BuildConfig
import com.muhaasib.app.core.security.SessionVault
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
        val path = original.url.encodedPath
        val requiredGeneration = original.tag(SessionGenerationTag::class.java)?.generation
        val (generation, session) = sessionVault.snapshotWithGeneration()
        if (requiredGeneration != null && generation != requiredGeneration) {
            throw SessionGenerationMismatchException(
                "Session changed before request dispatch (expected generation $requiredGeneration, current $generation).",
            )
        }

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

        val isAnonymousEndpoint = path.startsWith("/api/auth/login")
            || path.startsWith("/api/auth/refresh")
            || path.startsWith("/api/auth/logout")
            || path.startsWith("/api/devices/enroll")
            || path.startsWith("/api/tenant/public-profile")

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
