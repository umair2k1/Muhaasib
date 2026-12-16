package com.muhaasib.app.data.repository

import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.security.SessionVault
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Serializes local Room cache replacements with logout / session-change cleanups
 * and fences every write by the session generation active when the sync started.
 */
@Singleton
class SessionCacheCoordinator @Inject constructor() {
    private val mutex = Mutex()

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
}

internal data class OffsetPage<Dto>(
    val items: List<Dto>,
    val totalCount: Int?,
)

/**
 * Collects all offset pages while verifying identity disjointness across page boundaries.
 * If concurrent edits shift page boundaries and repeat an identity, retries once from page 1
 * before failing without mutating the local cache.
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
        var conflict = false
        while (true) {
            when (val res = fetchPage(page, pageSize)) {
                is AppResult.Failure -> return res
                is AppResult.Success -> {
                    val paged = res.value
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
                    val total = paged.totalCount ?: collected.size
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
