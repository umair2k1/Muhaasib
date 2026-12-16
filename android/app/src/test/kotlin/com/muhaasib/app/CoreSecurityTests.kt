package com.muhaasib.app

import com.muhaasib.app.core.security.DatabaseKeyManager
import com.muhaasib.app.core.security.KeyProtectionLevel
import com.muhaasib.app.core.security.KeyValueVault
import com.muhaasib.app.core.security.LogSanitizer
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.MuhaasibDatabase
import net.zetetic.database.sqlcipher.SupportOpenHelperFactory
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Arrays
import java.util.Base64

class CoreSecurityTests {

    @Test
    fun databaseKeyManager_wraps256BitDek_neverStoresPlaintext_andUnwrapsIdentically() {
        val vault = InMemoryKeyValueVault()
        val cipher = JceAesGcmWrappingCipher(KeyProtectionLevel.STRONGBOX)
        val manager = DatabaseKeyManager(vault, cipher)

        val dek1 = manager.getOrCreateDatabaseDek()
        assertEquals(32, dek1.size)

        val storedEntry = vault.snapshot().values.single()
        val rawB64 = Base64.getEncoder().encodeToString(dek1)
        assertFalse("Plaintext DEK must never appear in vault", storedEntry.contains(rawB64))
        assertTrue(storedEntry.startsWith("STRONGBOX|"))

        val dek2 = manager.getOrCreateDatabaseDek()
        assertArrayEquals(dek1, dek2)

        val backup1 = manager.getOrCreateLocalBackupDek()
        val backup2 = manager.rotateLocalBackupDek()
        assertEquals(32, backup1.size)
        assertEquals(32, backup2.size)
        assertFalse(backup1.contentEquals(backup2))

        val status = manager.status()
        assertEquals(KeyProtectionLevel.STRONGBOX, status.protectionLevel)
        assertTrue(status.databaseDekWrapped)
        assertTrue(status.localBackupDekWrapped)
    }

    @Test
    fun sessionVault_persistsDeviceIdAcrossLogout_andManagesActiveBranch() {
        val vault = InMemoryKeyValueVault()
        val sessionVault = SessionVault(vault)

        val deviceId1 = sessionVault.getOrCreateDeviceId()
        assertTrue(deviceId1.startsWith("android-"))
        assertEquals(deviceId1, sessionVault.getOrCreateDeviceId())

        sessionVault.setServerBaseUrl("https://shop.muhaasib.io/")
        assertEquals("https://shop.muhaasib.io", sessionVault.getServerBaseUrl())

        val session = StoredSession(
            accessToken = "jwt-access-1",
            refreshToken = "tenant.refresh-1",
            expiresAt = "2026-12-16T12:00:00Z",
            userId = "u-1",
            displayName = "Owner",
            tenantId = "t-1",
            allBranches = false,
            branchIds = listOf("b-1", "b-2"),
            permissions = listOf("pos:checkout"),
            isOwner = true,
            deviceId = deviceId1,
        )
        sessionVault.saveSession(session)
        assertEquals("b-1", sessionVault.getSession()?.activeBranchId)

        sessionVault.updateActiveBranch("b-2")
        assertEquals("b-2", sessionVault.getSession()?.activeBranchId)

        sessionVault.clearSession()
        assertNull(sessionVault.getSession())
        assertEquals(deviceId1, sessionVault.getOrCreateDeviceId())
        assertEquals("https://shop.muhaasib.io", sessionVault.getServerBaseUrl())
    }

    @Test
    fun logSanitizer_redactsTokensAndCredentials() {
        val raw = "Authorization: Bearer abc.def.ghi refreshToken=t1.secret password=\"Pass123!\" jwt=eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NSJ9.signature123 ok=yes"
        val cleaned = LogSanitizer.redact(raw)

        assertFalse(cleaned.contains("abc.def.ghi"))
        assertFalse(cleaned.contains("t1.secret"))
        assertFalse(cleaned.contains("Pass123!"))
        assertFalse(cleaned.contains("eyJhbGciOiJIUzI1NiJ9"))
        assertTrue(cleaned.contains("ok=yes"))
        assertNotEquals(raw, cleaned)
    }

    @Test
    fun sessionVault_reconcilesActiveBranchOnAccessChange_andFencesGenerations() {
        val vault = InMemoryKeyValueVault()
        val sessionVault = SessionVault(vault)

        val gen1 = sessionVault.saveNewSession(
            StoredSession(
                accessToken = "a1",
                refreshToken = "t1.r1",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-1",
                displayName = "Worker",
                tenantId = "t-1",
                allBranches = false,
                branchIds = listOf("b-1", "b-2"),
                permissions = listOf("pos:checkout"),
                isOwner = false,
                deviceId = "dev-1",
                activeBranchId = "b-1",
            ),
        )!!
        assertEquals("b-1", sessionVault.getSession()?.activeBranchId)

        // Restricted user loses access to b-1 -> reconciles to b-2
        val updatedAllowed = StoredSession(
            accessToken = "a2",
            refreshToken = "t1.r2",
            expiresAt = "2026-12-16T13:00:00Z",
            userId = "u-1",
            displayName = "Worker",
            tenantId = "t-1",
            allBranches = false,
            branchIds = listOf("b-2"),
            permissions = listOf("pos:checkout"),
            isOwner = false,
            deviceId = "dev-1",
            activeBranchId = null,
        )
        assertTrue(sessionVault.saveRefreshedSessionIfGeneration(gen1, updatedAllowed))
        assertEquals("b-2", sessionVault.getSession()?.activeBranchId)

        // Restricted user updateActiveBranch ignores unauthorized branch
        sessionVault.updateActiveBranch("b-unauthorized")
        assertEquals("b-2", sessionVault.getSession()?.activeBranchId)

        // Unrestricted user preserves valid selected branch even outside listed branchIds,
        // and refresh keeps the latest stored activeBranchId if user switched while refresh was in flight
        assertTrue(
            sessionVault.saveRefreshedSessionIfGeneration(
                gen1,
                updatedAllowed.copy(allBranches = true, branchIds = listOf("b-2"), activeBranchId = "b-3"),
            ),
        )
        assertEquals("b-2", sessionVault.getSession()?.activeBranchId)
        sessionVault.updateActiveBranch("b-3")
        assertEquals("b-3", sessionVault.getSession()?.activeBranchId)
        assertTrue(
            sessionVault.saveRefreshedSessionIfGeneration(
                gen1,
                updatedAllowed.copy(allBranches = true, branchIds = listOf("b-2"), activeBranchId = "b-2"),
            ),
        )
        assertEquals("b-3", sessionVault.getSession()?.activeBranchId)

        // Restricted sync branch reconciliation must recheck current session permissions inside synchronized block
        val genRestricted = sessionVault.saveNewSession(
            StoredSession(
                accessToken = "a-r",
                refreshToken = "t1.rr",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-r",
                displayName = "Worker",
                tenantId = "t-1",
                allBranches = false,
                branchIds = listOf("b-2"),
                permissions = listOf("pos:checkout"),
                isOwner = false,
                deviceId = "dev-1",
                activeBranchId = "b-2",
            ),
        )!!
        sessionVault.reconcileActiveBranchFromSync(
            expectedGeneration = genRestricted,
            activeAllowedBranchIds = listOf("b-1"), // stale list from before refresh removed b-1
            preferredBranchId = "b-1",
        )
        assertNull(sessionVault.getSession()?.activeBranchId)

        // Restore gen1 for clear failure & retry checks
        val gen1Again = sessionVault.saveNewSession(
            updatedAllowed.copy(allBranches = true, branchIds = listOf("b-2"), activeBranchId = "b-3"),
        )!!

        // Durable removal failure must keep getSession(), sessionFlow, and pendingDurableClear consistent and retryable
        // even when SharedPreferences drops the key from memory before commit() returns false.
        vault.failRemoves = true
        assertFalse(sessionVault.clearSessionIfGeneration(gen1Again))
        assertEquals("b-3", sessionVault.getSession()?.activeBranchId)
        assertEquals("b-3", sessionVault.sessionFlow.value?.activeBranchId)
        assertFalse(sessionVault.clearSession())
        assertEquals("b-3", sessionVault.getSession()?.activeBranchId)
        vault.failRemoves = false

        // Retrying clear succeeds after disk failure clears, retiring gen1Again even though map key was already removed
        assertTrue(sessionVault.clearSessionIfGeneration(gen1Again))
        assertFalse(sessionVault.saveRefreshedSessionIfGeneration(gen1Again, updatedAllowed))
        assertNull(sessionVault.getSession())
        assertNull(sessionVault.sessionFlow.value)

        val gen2 = sessionVault.saveNewSession(updatedAllowed.copy(userId = "u-2", accessToken = "b-user"))!!
        assertNotEquals(gen1Again, gen2)
        assertFalse(sessionVault.saveRefreshedSessionIfGeneration(gen1Again, updatedAllowed))
        assertFalse(sessionVault.clearSessionIfGeneration(gen1Again))
        assertEquals("u-2", sessionVault.getSession()?.userId)

        // expireSessionIfGeneration clears in-memory session immediately and prevents stale restore across restart
        // even when session_v1 stays intact on disk (mutateMemoryBeforeFailedRemove=false), leaving
        // pending_durable_clear_v1 durably fenced and retryable once disk recovers.
        vault.mutateMemoryBeforeFailedRemove = false
        vault.failRemoves = true
        val expiryResult = sessionVault.expireSessionIfGeneration(gen2)
        assertTrue(expiryResult.generationMatched)
        assertFalse(expiryResult.durableRemoved)
        assertTrue(expiryResult.isDurablyFenced)
        assertNotNull("Original session_v1 must remain in disk map in this restart fixture", vault.snapshot()["session_v1"])
        assertNull(sessionVault.getSession())
        assertNull(sessionVault.sessionFlow.value)
        assertTrue(sessionVault.currentGeneration() > gen2)
        assertTrue(vault.snapshot()["pending_durable_clear_v1"]?.startsWith("v2:") == true)

        val restartedVault = SessionVault(vault)
        assertNull("Pending durable clear flag must keep restarted SessionVault signed out even while session_v1 exists on disk", restartedVault.getSession())

        vault.failRemoves = false
        assertTrue(restartedVault.retryPendingDurableClear())
        assertNull(vault.snapshot()["session_v1"])
        assertNull(vault.snapshot()["pending_durable_clear_v1"])

        // When BOTH remove AND marker write fail (failRemoves=true, failWrites=true), in-memory session still clears
        // immediately while isDurablyFenced=false distinguishes unfenced expiry.
        val gen3 = restartedVault.saveNewSession(updatedAllowed.copy(userId = "u-3", accessToken = "c-user"))!!
        vault.failRemoves = true
        vault.failWrites = true
        try {
            val unfencedExpiry = restartedVault.expireSessionIfGeneration(gen3)
            assertTrue(unfencedExpiry.generationMatched)
            assertFalse(unfencedExpiry.durableRemoved)
            assertFalse(unfencedExpiry.isDurablyFenced)
            assertNull(restartedVault.getSession())
        } finally {
            vault.failRemoves = false
            vault.failWrites = false
            vault.mutateMemoryBeforeFailedRemove = true
        }
        assertTrue(restartedVault.retryPendingDurableClear())
        assertNull(vault.snapshot()["session_v1"])

        // Canonical endpoint key folds default port / trailing slash / host case while preserving scheme, port, and path
        assertEquals(
            SessionVault.canonicalEndpointKey("https://shop.example/"),
            SessionVault.canonicalEndpointKey("HTTPS://SHOP.EXAMPLE:443"),
        )
        assertNotEquals(
            SessionVault.canonicalEndpointKey("https://shop.example/"),
            SessionVault.canonicalEndpointKey("https://shop.example:8443/"),
        )
        assertNotEquals(
            SessionVault.canonicalEndpointKey("https://shop.example/store-a/"),
            SessionVault.canonicalEndpointKey("https://shop.example/store-b/"),
        )

        // saveRefreshedSessionWithOutcomeIfGeneration writes synchronously via putStringSync, and if write fails,
        // clears/fences the session rather than keeping a rotated old refresh token alive across restarts.
        val gen4 = restartedVault.saveNewSession(updatedAllowed.copy(userId = "u-4", accessToken = "d-user", refreshToken = "t1.r-old"))!!
        val syncWritesBeforeRefresh = vault.syncWriteCount
        assertEquals(
            SessionVault.RefreshSaveOutcome.SAVED,
            restartedVault.saveRefreshedSessionWithOutcomeIfGeneration(gen4, updatedAllowed.copy(userId = "u-4", accessToken = "d-user-2", refreshToken = "t1.r-new")),
        )
        assertTrue("Refresh save must persist synchronously via putStringSync", vault.syncWriteCount > syncWritesBeforeRefresh)
        assertEquals("t1.r-new", SessionVault(vault).getSession()?.refreshToken)

        vault.mutateMemoryBeforeFailedRemove = false
        vault.failWrites = true
        vault.failRemoves = true
        try {
            assertEquals(
                SessionVault.RefreshSaveOutcome.PERSISTENCE_FAILED,
                restartedVault.saveRefreshedSessionWithOutcomeIfGeneration(gen4, updatedAllowed.copy(userId = "u-4", accessToken = "d-user-3", refreshToken = "t1.r-lost")),
            )
            assertNull(restartedVault.getSession())
            assertTrue(restartedVault.currentGeneration() > gen4)
        } finally {
            vault.failWrites = false
            vault.failRemoves = false
            vault.mutateMemoryBeforeFailedRemove = true
        }
    }

    @Test
    fun sqlCipherFactory_retainsCopyOfDekAfterTemporaryDekIsWiped() {
        val originalDek = ByteArray(32) { idx -> (idx + 7).toByte() }
        val expectedCopy = originalDek.copyOf()

        val factory = MuhaasibDatabase.createSqlCipherFactory(originalDek)
        Arrays.fill(originalDek, 0.toByte())

        val field = SupportOpenHelperFactory::class.java.getDeclaredField("password")
        field.isAccessible = true
        val storedPassword = field.get(factory) as ByteArray

        assertArrayEquals(expectedCopy, storedPassword)
        assertFalse(storedPassword.all { it == 0.toByte() })
    }

    @Test
    fun android14StagingVault_rollsBackFailedSessionWrite_isolatesPredecessorMarkers_andReportsBranchPersistFailure() {
        val staging = StagingKeyValueVault()
        val vault = SessionVault(staging)
        val baseSession = StoredSession(
            accessToken = "acc-a",
            refreshToken = "t1.ra",
            expiresAt = "2026-12-16T12:00:00Z",
            userId = "u-a",
            displayName = "Alice",
            tenantId = "t-1",
            allBranches = true,
            branchIds = listOf("b-1", "b-2"),
            permissions = listOf("pos:checkout"),
            isOwner = true,
            deviceId = "dev-a",
            activeBranchId = "b-1",
            serverBaseUrl = "https://shop.example",
        )

        // 1. Failed initial sign-in must roll back staged credentials so a subsequent succeeding pref write does NOT leak them to disk.
        staging.failSessionWrites = true
        assertNull(vault.saveNewSession(baseSession))
        assertNull(vault.getSession())
        staging.failSessionWrites = false
        vault.setServerBaseUrl("https://other.example")
        assertNull(
            "Subsequent successful write must not flush rolled-back failed sign-in credentials",
            SessionVault(staging.diskSnapshot()).getSession(),
        )

        // 2. Failed replacement sign-in preserves active session A across subsequent preferences writes.
        val genA = vault.saveNewSession(baseSession)!!
        assertEquals("u-a", SessionVault(staging.diskSnapshot()).getSession()?.userId)
        val replacementB = baseSession.copy(userId = "u-b", accessToken = "acc-b", refreshToken = "t1.rb")
        staging.failSessionWrites = true
        assertNull(vault.saveNewSession(replacementB))
        assertEquals("u-a", vault.getSession()?.userId)
        assertEquals(genA, vault.currentGeneration())
        staging.failSessionWrites = false
        vault.setServerBaseUrl("https://shop.example")
        assertEquals("u-a", SessionVault(staging.diskSnapshot()).getSession()?.userId)

        // 3. Atomic commitBatch keeps predecessor A's clear marker if replacement removal fails, and session-bound v2 marker never deletes B.
        staging.failRemoves = true
        val expiry = vault.expireSessionIfGeneration(genA)
        assertFalse(expiry.durableRemoved)
        assertTrue(expiry.isDurablyFenced)
        assertNull("Replacement write must fail atomically when predecessor marker removal fails", vault.saveNewSession(replacementB))
        vault.setServerBaseUrl("https://other.example")
        assertNull("Disk must not flush replacement B after failed replacement rollback", staging.diskSnapshot().getString("session_v1"))
        assertTrue("Disk must still hold predecessor A clear marker after unrelated pref write", staging.diskSnapshot().getString("pending_durable_clear_v1")?.startsWith("v2:") == true)
        assertNull("Restart must stay signed out while A clear marker stands and removal failed", SessionVault(staging.diskSnapshot()).getSession())

        staging.failRemoves = false
        val genB = vault.saveNewSession(replacementB)!!
        assertNull(staging.getString("pending_durable_clear_v1"))
        assertEquals("u-b", SessionVault(staging.diskSnapshot()).getSession()?.userId)

        // Even if an old v2:<hash(A)> marker is injected next to committed B, startup preserves B and clears stale A marker.
        val memVault = InMemoryKeyValueVault()
        val svMem = SessionVault(memVault)
        val memGenA = svMem.saveNewSession(baseSession)!!
        memVault.mutateMemoryBeforeFailedRemove = false
        memVault.failRemoves = true
        assertTrue(svMem.expireSessionIfGeneration(memGenA).isDurablyFenced)
        val markerForA = memVault.snapshot()["pending_durable_clear_v1"]!!
        assertTrue(markerForA.startsWith("v2:"))
        memVault.failRemoves = false
        svMem.saveNewSession(replacementB)!!
        memVault.putStringSync("pending_durable_clear_v1", markerForA)
        val restartedWithOldMarker = SessionVault(memVault)
        assertEquals("u-b", restartedWithOldMarker.getSession()?.userId)
        assertNull("Stale v2 marker belonging to predecessor A must be dropped rather than wiping B", memVault.snapshot()["pending_durable_clear_v1"])

        // 4. reconcileActiveBranchFromSyncWithOutcome returns PersistenceFailed when saving updated branch fails, and Reconciled once writable.
        memVault.failWrites = true
        val failOutcome = restartedWithOldMarker.reconcileActiveBranchFromSyncWithOutcome(
            expectedGeneration = restartedWithOldMarker.currentGeneration(),
            activeAllowedBranchIds = listOf("b-2"),
            preferredBranchId = "b-2",
        )
        assertTrue(failOutcome is SessionVault.BranchReconcileOutcome.PersistenceFailed)
        assertEquals("b-1", restartedWithOldMarker.getSession()?.activeBranchId)
        assertEquals("b-1", SessionVault(memVault).getSession()?.activeBranchId)
        memVault.failWrites = false
        val okOutcome = restartedWithOldMarker.reconcileActiveBranchFromSyncWithOutcome(
            expectedGeneration = restartedWithOldMarker.currentGeneration(),
            activeAllowedBranchIds = listOf("b-2"),
            preferredBranchId = "b-2",
        )
        assertTrue(okOutcome is SessionVault.BranchReconcileOutcome.Reconciled)
        assertEquals("b-2", (okOutcome as SessionVault.BranchReconcileOutcome.Reconciled).session.activeBranchId)
        assertEquals("b-2", SessionVault(memVault).getSession()?.activeBranchId)

        // Ordered active candidates (cash shops P, B before warehouse W) pick permitted cash shop B when A is inactive and P is revoked under lock.
        val restrictedSession = baseSession.copy(allBranches = false, branchIds = listOf("a-1", "w-1", "b-2"), activeBranchId = "a-1")
        val restrictedGen = restartedWithOldMarker.saveNewSession(restrictedSession)!!
        val cashFallbackOutcome = restartedWithOldMarker.reconcileActiveBranchFromSyncWithOutcome(
            expectedGeneration = restrictedGen,
            activeAllowedBranchIds = listOf("p-1", "b-2", "w-1"),
            preferredBranchId = null,
        )
        assertTrue(cashFallbackOutcome is SessionVault.BranchReconcileOutcome.Reconciled)
        assertEquals("b-2", (cashFallbackOutcome as SessionVault.BranchReconcileOutcome.Reconciled).session.activeBranchId)
    }

    private class StagingKeyValueVault : KeyValueVault {
        private val stagedMap = linkedMapOf<String, String>()
        private val diskMap = linkedMapOf<String, String>()
        var failSessionWrites: Boolean = false
        var failRemoves: Boolean = false

        override fun getString(key: String): String? = stagedMap[key]

        override fun putString(key: String, value: String) {
            stagedMap[key] = value
            if (!failSessionWrites) {
                flushAllToDisk()
            }
        }

        override fun putStringSync(key: String, value: String): Boolean {
            stagedMap[key] = value
            if (failSessionWrites && (key == "session_v1" || key == "pending_durable_clear_v1")) {
                return false
            }
            flushAllToDisk()
            return true
        }

        override fun remove(key: String): Boolean {
            stagedMap.remove(key)
            if (failRemoves) {
                return false
            }
            flushAllToDisk()
            return true
        }

        override fun commitBatch(puts: Map<String, String>, removes: Set<String>): Boolean {
            puts.forEach { (k, v) -> stagedMap[k] = v }
            removes.forEach { stagedMap.remove(it) }
            val writeBlocked = failSessionWrites && puts.keys.any { it == "session_v1" || it == "pending_durable_clear_v1" }
            val removeBlocked = failRemoves && removes.isNotEmpty()
            if (writeBlocked || removeBlocked) {
                return false
            }
            flushAllToDisk()
            return true
        }

        override fun clear(): Boolean {
            stagedMap.clear()
            if (failRemoves) {
                return false
            }
            flushAllToDisk()
            return true
        }

        private fun flushAllToDisk() {
            diskMap.clear()
            diskMap.putAll(stagedMap)
        }

        fun diskSnapshot(): KeyValueVault {
            val copy = diskMap.toMap()
            return object : KeyValueVault {
                override fun getString(key: String): String? = copy[key]
                override fun putString(key: String, value: String) = Unit
                override fun putStringSync(key: String, value: String): Boolean = false
                override fun remove(key: String): Boolean = false
                override fun commitBatch(puts: Map<String, String>, removes: Set<String>): Boolean = false
                override fun clear(): Boolean = false
            }
        }
    }
}
