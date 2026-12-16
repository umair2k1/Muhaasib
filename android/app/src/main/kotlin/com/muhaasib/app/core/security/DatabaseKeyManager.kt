package com.muhaasib.app.core.security

import java.security.SecureRandom
import java.util.Arrays
import javax.inject.Inject
import javax.inject.Singleton

data class LocalEncryptionStatus(
    val protectionLevel: KeyProtectionLevel,
    val databaseDekWrapped: Boolean,
    val localBackupDekWrapped: Boolean,
)

/**
 * Manages CSPRNG 256-bit DEKs for SQLCipher and local offline backups, wrapped by Android Keystore.
 * Callers must clear returned raw byte arrays immediately after opening SQLCipher/crypto handles.
 */
@Singleton
class DatabaseKeyManager @Inject constructor(
    private val vault: KeyValueVault,
    private val wrappingCipher: KeyWrappingCipher,
) {
    private val random = SecureRandom()

    @Synchronized
    fun getOrCreateDatabaseDek(): ByteArray = getOrCreateDek(KEY_DB_DEK)

    @Synchronized
    fun getOrCreateLocalBackupDek(): ByteArray = getOrCreateDek(KEY_BACKUP_DEK)

    @Synchronized
    fun rotateLocalBackupDek(): ByteArray {
        val newDek = generateCsprng256BitKey()
        try {
            val wrapped = wrappingCipher.wrap(newDek)
            vault.putString(KEY_BACKUP_DEK, serializeBlob(wrapped))
            return newDek.copyOf()
        } finally {
            Arrays.fill(newDek, 0.toByte())
        }
    }

    fun status(): LocalEncryptionStatus = LocalEncryptionStatus(
        protectionLevel = wrappingCipher.protectionLevel(),
        databaseDekWrapped = vault.getString(KEY_DB_DEK) != null,
        localBackupDekWrapped = vault.getString(KEY_BACKUP_DEK) != null,
    )

    private fun getOrCreateDek(storageKey: String): ByteArray {
        val existing = vault.getString(storageKey)?.let(::deserializeBlob)
        if (existing != null) {
            return wrappingCipher.unwrap(existing)
        }

        val dek = generateCsprng256BitKey()
        try {
            val wrapped = wrappingCipher.wrap(dek)
            vault.putString(storageKey, serializeBlob(wrapped))
            return dek.copyOf()
        } finally {
            Arrays.fill(dek, 0.toByte())
        }
    }

    private fun generateCsprng256BitKey(): ByteArray {
        val bytes = ByteArray(DEK_SIZE_BYTES)
        random.nextBytes(bytes)
        return bytes
    }

    private fun serializeBlob(blob: WrappedKeyBlob): String =
        "${blob.protectionLevel.name}|${blob.ivBase64}|${blob.ciphertextBase64}"

    private fun deserializeBlob(serialized: String): WrappedKeyBlob? {
        val parts = serialized.split('|', limit = 3)
        if (parts.size != 3) return null
        val level = runCatching { KeyProtectionLevel.valueOf(parts[0]) }
            .getOrDefault(KeyProtectionLevel.TEE)
        return WrappedKeyBlob(
            ivBase64 = parts[1],
            ciphertextBase64 = parts[2],
            protectionLevel = level,
        )
    }

    companion object {
        const val DEK_SIZE_BYTES = 32
        private const val KEY_DB_DEK = "wrapped_sqlcipher_dek_v1"
        private const val KEY_BACKUP_DEK = "wrapped_local_backup_dek_v1"
    }
}
