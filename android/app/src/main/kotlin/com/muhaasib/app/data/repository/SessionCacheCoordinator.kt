package com.muhaasib.app.data.repository

import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.security.SessionVault
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import javax.inject.Inject
import javax.inject.Singleton

enum class ScopeCommitResult {
    COMMITTED,
    SUPERSEDED,
    SESSION_RETIRED,
}

/**
 * Serializes local Room cache replacements with logout / session-change cleanups,
 * fences every write by the active session generation, and orders commits per scope
 * so delayed older fetches cannot overwrite newer committed results while still
 * allowing an older fetch to commit if no newer refresh succeeded.
 */
@Singleton
class SessionCacheCoordinator @Inject constructor() {
    private val mutex = Mutex()
    private val seqLock = Any()
    private val scopeNextSeq = mutableMapOf<String, Long>()
    private val scopeCommittedSeq = mutableMapOf<String, Long>()

    fun beginScopeFetch(scopeKey: String): Long = synchronized(seqLock) {
        val next = (scopeNextSeq[scopeKey] ?: 0L) + 1L
        scopeNextSeq[scopeKey] = next
        next
    }

    suspend fun <T> withCacheLock(block: suspend () -> T): T = mutex.withLock { block() }

    suspend fun commitIfGenerationActive(
        sessionVault: SessionVault,
        capturedGeneration: Long,
        block: suspend () -> Unit,
    ): Boolean {
        if (capturedGeneration <= 0L) return false
        return mutex.withLock {
            val (currentGen, currentSession) = sessionVault.snapshotWithGeneration()
            if (currentSession == null || currentGen != capturedGeneration) {
                false
            } else {
                block()
                true
            }
        }
    }

    suspend fun commitScopeIfLatest(
        sessionVault: SessionVault,
        capturedGeneration: Long,
        scopeKey: String,
        fetchSequence: Long,
        block: suspend () -> Unit,
    ): ScopeCommitResult {
        if (capturedGeneration <= 0L) return ScopeCommitResult.SESSION_RETIRED
        return mutex.withLock {
            val (currentGen, currentSession) = sessionVault.snapshotWithGeneration()
            if (currentSession == null || currentGen != capturedGeneration) {
                return@withLock ScopeCommitResult.SESSION_RETIRED
            }
            val latestCommitted = scopeCommittedSeq[scopeKey] ?: 0L
            if (fetchSequence < latestCommitted) {
                return@withLock ScopeCommitResult.SUPERSEDED
            }
            block()
            scopeCommittedSeq[scopeKey] = fetchSequence
            ScopeCommitResult.COMMITTED
        }
    }
}

internal data class OffsetPage<Dto>(
    val items: List<Dto>,
    val totalCount: Int?,
)

/**
 * Collects all offset pages while verifying identity disjointness and stable total count
 * across page boundaries. If concurrent edits shift page boundaries (repeating an ID, changing
 * totalCount, or ending early), retries once from page 1 before failing without mutating cache.
 */
internal suspend fun <Dto, Key, Entity> fetchAllDisjointPages(
    pageSize: Int = 100,
    fetchPage: suspend (page: Int, pageSize: Int) -> AppResult<OffsetPage<Dto>>,
    idOf: (Dto) -> Key?,
    map: (Dto) -> Entity?,
): AppResult<List<Entity>> {
    for (attempt in 0 until 2) {
        val collected = mutableListOf<Entity>()
        val seenIds = HashSet<Key>()
        var page = 1
        var expectedTotal: Int? = null
        var conflict = false
        while (true) {
            when (val res = fetchPage(page, pageSize)) {
                is AppResult.Failure -> return res
                is AppResult.Success -> {
                    val paged = res.value
                    val pageTotal = paged.totalCount
                    if (pageTotal != null) {
                        if (expectedTotal == null) {
                            expectedTotal = pageTotal
                        } else if (expectedTotal != pageTotal) {
                            conflict = true
                            break
                        }
                    }
                    val rawItems = paged.items
                    for (dto in rawItems) {
                        val id = idOf(dto) ?: continue
                        if (!seenIds.add(id)) {
                            conflict = true
                            break
                        }
                        map(dto)?.let { collected.add(it) }
                    }
                    if (conflict) break
                    val total = expectedTotal ?: collected.size
                    if (rawItems.isEmpty() && expectedTotal != null && collected.size < expectedTotal) {
                        conflict = true
                        break
                    }
                    if (collected.size >= total || rawItems.isEmpty()) {
                        return AppResult.Success(collected)
                    }
                    page++
                }
            }
        }
        if (!conflict) break
    }
    return AppResult.Failure(
        ApiError(
            code = "sync_pagination_conflict",
            message = "Remote list changed while syncing pages. Please refresh.",
        ),
    )
}
