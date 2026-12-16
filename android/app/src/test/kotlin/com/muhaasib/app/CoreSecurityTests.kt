package com.muhaasib.app

import com.muhaasib.app.core.security.DatabaseKeyManager
import com.muhaasib.app.core.security.KeyProtectionLevel
import com.muhaasib.app.core.security.LogSanitizer
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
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
}
