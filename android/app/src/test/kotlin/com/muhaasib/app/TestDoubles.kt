package com.muhaasib.app

import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.security.KeyProtectionLevel
import com.muhaasib.app.core.security.KeyValueVault
import com.muhaasib.app.core.security.KeyWrappingCipher
import com.muhaasib.app.core.security.WrappedKeyBlob
import java.security.SecureRandom
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

class InMemoryKeyValueVault : KeyValueVault {
    private val map = linkedMapOf<String, String>()
    var failWrites: Boolean = false
    var failRemoves: Boolean = false
    var failKeyWrites: Set<String> = emptySet()
    var mutateMemoryBeforeFailedRemove: Boolean = true
    var syncWriteCount: Int = 0
        private set

    override fun getString(key: String): String? = map[key]
    override fun putString(key: String, value: String) {
        if (!failWrites && key !in failKeyWrites) {
            map[key] = value
        }
    }

    override fun putStringSync(key: String, value: String): Boolean {
        if (failWrites || key in failKeyWrites) {
            return false
        }
        syncWriteCount += 1
        map[key] = value
        return true
    }

    override fun remove(key: String): Boolean {
        if (failRemoves) {
            // Match Android 14 SharedPreferences.commit() behavior: in-memory map mutates before disk flush fails.
            if (mutateMemoryBeforeFailedRemove) {
                map.remove(key)
            }
            return false
        }
        map.remove(key)
        return true
    }

    override fun clear(): Boolean {
        if (failRemoves) {
            if (mutateMemoryBeforeFailedRemove) {
                map.clear()
            }
            return false
        }
        map.clear()
        return true
    }

    fun snapshot(): Map<String, String> = map.toMap()
}

class JceAesGcmWrappingCipher(
    private val level: KeyProtectionLevel = KeyProtectionLevel.TEE,
) : KeyWrappingCipher {
    private val secretKey: SecretKey = KeyGenerator.getInstance("AES").apply { init(256) }.generateKey()
    private val random = SecureRandom()

    override fun wrap(plainKey: ByteArray): WrappedKeyBlob {
        val iv = ByteArray(12).also { random.nextBytes(it) }
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, secretKey, GCMParameterSpec(128, iv))
        val ciphertext = cipher.doFinal(plainKey)
        return WrappedKeyBlob(
            ivBase64 = Base64.getEncoder().encodeToString(iv),
            ciphertextBase64 = Base64.getEncoder().encodeToString(ciphertext),
            protectionLevel = level,
        )
    }

    override fun unwrap(blob: WrappedKeyBlob): ByteArray {
        val iv = Base64.getDecoder().decode(blob.ivBase64)
        val ciphertext = Base64.getDecoder().decode(blob.ciphertextBase64)
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE, secretKey, GCMParameterSpec(128, iv))
        return cipher.doFinal(ciphertext)
    }

    override fun protectionLevel(): KeyProtectionLevel = level
}

class FakeClockProvider(
    var currentEpochMs: Long = 1_765_872_000_000L,
    var currentElapsedMs: Long? = null,
) : ClockProvider {
    override fun nowEpochMs(): Long = currentEpochMs
    override fun elapsedRealtimeMs(): Long = currentElapsedMs ?: currentEpochMs
}
