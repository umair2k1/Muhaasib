package com.muhaasib.app.core.network

import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.BufferedReader
import java.io.IOException
import java.util.concurrent.TimeUnit
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.coroutines.coroutineContext
import kotlin.math.min
import kotlin.random.Random

/**
 * Display-trigger-only SSE payload emitted by GET /api/realtime/events.
 * Contains zero stock quantities, balances, prices, or PII (invariant 22).
 */
@Serializable
data class RealtimeRefreshPayload(
    val eventId: String = "",
    val type: String = "",
    val scopes: List<String> = emptyList(),
    val branchId: String? = null,
    val sourceDeviceId: String? = null,
    val occurredAt: String? = null,
    val resyncRequired: Boolean = false,
)

enum class RealtimeConnectionState {
    DISCONNECTED,
    CONNECTING,
    CONNECTED,
    POLLING_FALLBACK,
}

sealed interface RealtimeStreamEvent {
    data class Connected(val eventId: String?, val resyncRequired: Boolean) : RealtimeStreamEvent
    data class Refresh(val eventId: String?, val scopes: Set<String>, val branchId: String?) : RealtimeStreamEvent
    data class Resync(val eventId: String?) : RealtimeStreamEvent
}

data class SseFrame(
    val id: String? = null,
    val event: String? = null,
    val data: String = "",
)

/**
 * Minimal WHATWG Server-Sent Events frame parser.
 * Ignores comment lines (keepalives) and joins multi-line data fields with '\n'.
 */
object SseEventParser {
    fun parseFrames(reader: BufferedReader, onFrame: (SseFrame) -> Unit) {
        var currentId: String? = null
        var currentEvent: String? = null
        val dataLines = mutableListOf<String>()

        while (true) {
            val rawLine = reader.readLine() ?: break
            if (rawLine.isEmpty()) {
                if (dataLines.isNotEmpty() || currentEvent != null) {
                    onFrame(
                        SseFrame(
                            id = currentId,
                            event = currentEvent,
                            data = dataLines.joinToString("\n"),
                        ),
                    )
                }
                currentEvent = null
                dataLines.clear()
                continue
            }

            if (rawLine.startsWith(":")) {
                continue
            }

            val colonIdx = rawLine.indexOf(':')
            val field = if (colonIdx == -1) rawLine else rawLine.substring(0, colonIdx)
            val rawValue = if (colonIdx == -1) "" else rawLine.substring(colonIdx + 1)
            val value = if (rawValue.startsWith(" ")) rawValue.substring(1) else rawValue

            when (field) {
                "id" -> if (!value.contains('\u0000')) currentId = value
                "event" -> currentEvent = value
                "data" -> dataLines.add(value)
            }
        }
    }

    fun decodeStreamEvent(frame: SseFrame): RealtimeStreamEvent? {
        if (frame.data.isBlank()) return null
        val payload = runCatching {
            MuhaasibJson.instance.decodeFromString<RealtimeRefreshPayload>(frame.data)
        }.getOrNull() ?: return null

        val effectiveId = payload.eventId.takeIf { it.isNotBlank() } ?: frame.id?.takeIf { it.isNotBlank() }
        val effectiveType = (frame.event?.takeIf { it.isNotBlank() } ?: payload.type).lowercase()

        return when (effectiveType) {
            "connected" -> RealtimeStreamEvent.Connected(
                eventId = effectiveId,
                resyncRequired = payload.resyncRequired,
            )
            "resync" -> RealtimeStreamEvent.Resync(eventId = effectiveId)
            "refresh" -> {
                val scopes = payload.scopes
                    .map { it.trim().lowercase() }
                    .filter { it.isNotEmpty() }
                    .toSet()
                if (scopes.isEmpty()) return null
                RealtimeStreamEvent.Refresh(
                    eventId = effectiveId,
                    scopes = scopes,
                    branchId = payload.branchId?.takeIf { it.isNotBlank() },
                )
            }
            else -> null
        }
    }
}

/**
 * Authenticated OkHttp SSE streaming client with Last-Event-ID recovery, session-generation
 * fencing, bounded exponential backoff with jitter, and graceful polling fallback.
 */
@Singleton
class RealtimeRefreshClient @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    private val streamingClient: OkHttpClient by lazy {
        apiProvider.okHttpClient.newBuilder()
            .readTimeout(0, TimeUnit.MILLISECONDS)
            .retryOnConnectionFailure(false)
            .build()
    }

    private val _connectionState = MutableStateFlow(RealtimeConnectionState.DISCONNECTED)
    val connectionState: StateFlow<RealtimeConnectionState> = _connectionState.asStateFlow()

    private val _events = MutableSharedFlow<RealtimeStreamEvent>(extraBufferCapacity = 32)
    val events: SharedFlow<RealtimeStreamEvent> = _events.asSharedFlow()

    @Volatile
    private var activeCall: okhttp3.Call? = null

    @Volatile
    private var lastEventId: String? = null

    @Volatile
    private var lastCursorGeneration: Long = -1L

    /**
     * Runs the SSE subscription loop for [expectedGeneration] until cancelled, session changes,
     * or an unrecoverable auth failure occurs. Transitions to [RealtimeConnectionState.POLLING_FALLBACK]
     * whenever push is unavailable or fails repeatedly.
     */
    suspend fun runSubscriptionLoop(expectedGeneration: Long) = withContext(ioDispatcher) {
        var attempt = 0
        var serverUnavailable = false

        try {
            while (coroutineContext.isActive) {
                val (currentGen, session) = apiProvider.sessionVault.snapshotWithGeneration()
                if (currentGen != expectedGeneration || session == null) {
                    resetCursorIfChanged(currentGen)
                    _connectionState.value = RealtimeConnectionState.DISCONNECTED
                    return@withContext
                }

                resetCursorIfChanged(currentGen)
                _connectionState.value = if (serverUnavailable || attempt >= MAX_FAILURES_BEFORE_POLLING) {
                    RealtimeConnectionState.POLLING_FALLBACK
                } else {
                    RealtimeConnectionState.CONNECTING
                }

                val streamUrl = session.serverBaseUrl.ifBlank { apiProvider.sessionVault.getServerBaseUrl() }
                    .trimEnd('/') + "/api/realtime/events"
                val requestBuilder = Request.Builder()
                    .url(streamUrl)
                    .header("Accept", "text/event-stream")
                    .header("Cache-Control", "no-cache")
                    .tag(SessionGenerationTag::class.java, SessionGenerationTag(expectedGeneration))

                val cursor = lastEventId
                if (!cursor.isNullOrBlank()) {
                    requestBuilder.header("Last-Event-ID", cursor)
                }

                val outcome = try {
                    executeStreamRequest(requestBuilder.build(), expectedGeneration) { connected ->
                        if (connected) {
                            attempt = 0
                            serverUnavailable = false
                        }
                    }
                } catch (ce: CancellationException) {
                    throw ce
                } catch (_: SessionGenerationMismatchException) {
                    _connectionState.value = RealtimeConnectionState.DISCONNECTED
                    return@withContext
                } catch (_: IOException) {
                    StreamOutcome.TRANSIENT_FAILURE
                }

                if (apiProvider.sessionVault.currentGeneration() != expectedGeneration) {
                    _connectionState.value = RealtimeConnectionState.DISCONNECTED
                    return@withContext
                }

                when (outcome) {
                    StreamOutcome.STOP_AUTH -> {
                        _connectionState.value = RealtimeConnectionState.DISCONNECTED
                        return@withContext
                    }
                    StreamOutcome.FALLBACK_POLLING -> {
                        serverUnavailable = true
                        attempt += 1
                        _connectionState.value = RealtimeConnectionState.POLLING_FALLBACK
                        delay(POLLING_PROBE_DELAY_MS)
                    }
                    StreamOutcome.TRANSIENT_FAILURE -> {
                        attempt += 1
                        _connectionState.value = if (attempt >= MAX_FAILURES_BEFORE_POLLING) {
                            RealtimeConnectionState.POLLING_FALLBACK
                        } else {
                            RealtimeConnectionState.DISCONNECTED
                        }
                        delay(computeBackoffMs(attempt))
                    }
                    StreamOutcome.CLEAN_CLOSE -> {
                        delay(computeBackoffMs(1))
                    }
                }
            }
        } finally {
            cancelActiveCall()
            _connectionState.value = RealtimeConnectionState.DISCONNECTED
        }
    }

    fun cancelActiveCall() {
        activeCall?.cancel()
        activeCall = null
    }

    fun clearCursor() {
        lastEventId = null
        lastCursorGeneration = -1L
    }

    private fun resetCursorIfChanged(currentGen: Long) {
        if (lastCursorGeneration != currentGen) {
            lastEventId = null
            lastCursorGeneration = currentGen
        }
    }

    private suspend fun executeStreamRequest(
        request: Request,
        expectedGeneration: Long,
        onConnected: (Boolean) -> Unit,
    ): StreamOutcome {
        val call = streamingClient.newCall(request)
        activeCall = call
        return try {
            call.execute().use { response ->
                if (!response.isSuccessful) {
                    return when (response.code) {
                        401 -> StreamOutcome.STOP_AUTH
                        403, 404, 405, 501 -> StreamOutcome.FALLBACK_POLLING
                        else -> StreamOutcome.TRANSIENT_FAILURE
                    }
                }

                val contentType = response.header("Content-Type").orEmpty()
                if (!contentType.contains("text/event-stream", ignoreCase = true)) {
                    return StreamOutcome.FALLBACK_POLLING
                }

                val body = response.body ?: return StreamOutcome.TRANSIENT_FAILURE
                body.charStream().buffered().use { reader ->
                    SseEventParser.parseFrames(reader) { frame ->
                        if (apiProvider.sessionVault.currentGeneration() != expectedGeneration) {
                            call.cancel()
                            return@parseFrames
                        }
                        val streamEvent = SseEventParser.decodeStreamEvent(frame) ?: return@parseFrames
                        when (streamEvent) {
                            is RealtimeStreamEvent.Connected -> {
                                onConnected(true)
                                _connectionState.value = RealtimeConnectionState.CONNECTED
                                if (!streamEvent.eventId.isNullOrBlank()) {
                                    lastEventId = streamEvent.eventId
                                }
                                _events.tryEmit(streamEvent)
                            }
                            is RealtimeStreamEvent.Refresh -> {
                                if (!streamEvent.eventId.isNullOrBlank()) {
                                    lastEventId = streamEvent.eventId
                                }
                                _events.tryEmit(streamEvent)
                            }
                            is RealtimeStreamEvent.Resync -> {
                                if (!streamEvent.eventId.isNullOrBlank()) {
                                    lastEventId = streamEvent.eventId
                                }
                                _events.tryEmit(streamEvent)
                            }
                        }
                    }
                }
                StreamOutcome.CLEAN_CLOSE
            }
        } finally {
            if (activeCall === call) {
                activeCall = null
            }
        }
    }

    private enum class StreamOutcome {
        CLEAN_CLOSE,
        TRANSIENT_FAILURE,
        FALLBACK_POLLING,
        STOP_AUTH,
    }

    companion object {
        const val BASE_BACKOFF_MS = 1_000L
        const val MAX_BACKOFF_MS = 30_000L
        const val MAX_FAILURES_BEFORE_POLLING = 3
        const val POLLING_PROBE_DELAY_MS = 60_000L

        fun computeBackoffMs(attempt: Int, jitterProvider: (Long) -> Long = { bound ->
            if (bound <= 1L) 0L else Random.nextLong(0L, bound)
        }): Long {
            val exp = min(attempt.coerceAtLeast(1) - 1, 5)
            val base = min(MAX_BACKOFF_MS, BASE_BACKOFF_MS * (1L shl exp))
            val jitter = jitterProvider((base / 4L).coerceAtLeast(1L) + 1L)
            return min(MAX_BACKOFF_MS, base + jitter)
        }
    }
}
