package com.muhaasib.app.core.security

enum class KeyProtectionLevel {
    STRONGBOX,
    TEE,
    SOFTWARE_FALLBACK,
}

data class WrappedKeyBlob(
    val ivBase64: String,
    val ciphertextBase64: String,
    val protectionLevel: KeyProtectionLevel,
)

interface KeyWrappingCipher {
    fun wrap(plainKey: ByteArray): WrappedKeyBlob
    fun unwrap(blob: WrappedKeyBlob): ByteArray
    fun protectionLevel(): KeyProtectionLevel
}
