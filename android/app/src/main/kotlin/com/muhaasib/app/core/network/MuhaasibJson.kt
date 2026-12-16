package com.muhaasib.app.core.network

import com.muhaasib.app.api.generated.infrastructure.LocalDateAdapter
import com.muhaasib.app.api.generated.infrastructure.OffsetDateTimeAdapter
import com.muhaasib.app.api.generated.infrastructure.UUIDAdapter
import kotlinx.serialization.ExperimentalSerializationApi
import kotlinx.serialization.KSerializer
import kotlinx.serialization.descriptors.PrimitiveKind
import kotlinx.serialization.descriptors.PrimitiveSerialDescriptor
import kotlinx.serialization.descriptors.SerialDescriptor
import kotlinx.serialization.encoding.Decoder
import kotlinx.serialization.encoding.Encoder
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonDecoder
import kotlinx.serialization.json.JsonEncoder
import kotlinx.serialization.json.JsonUnquotedLiteral
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.modules.SerializersModule
import java.math.BigDecimal
import java.time.LocalDate
import java.time.OffsetDateTime
import java.util.UUID

/**
 * Serializes BigDecimal as unquoted JSON decimal numbers for ASP.NET Core System.Text.Json compatibility
 * while deserializing both JSON numbers and quoted numeric strings without Double/Float rounding.
 */
object BigDecimalNumberSerializer : KSerializer<BigDecimal> {
    override val descriptor: SerialDescriptor = PrimitiveSerialDescriptor("BigDecimalNumber", PrimitiveKind.STRING)

    @OptIn(ExperimentalSerializationApi::class)
    override fun serialize(encoder: Encoder, value: BigDecimal) {
        if (encoder is JsonEncoder) {
            encoder.encodeJsonElement(JsonUnquotedLiteral(value.toPlainString()))
        } else {
            encoder.encodeString(value.toPlainString())
        }
    }

    override fun deserialize(decoder: Decoder): BigDecimal {
        if (decoder is JsonDecoder) {
            val raw = decoder.decodeJsonElement().jsonPrimitive.content
            return BigDecimal(raw)
        }
        return BigDecimal(decoder.decodeString())
    }
}

object MuhaasibJson {
    val serializersModule: SerializersModule = SerializersModule {
        contextual(BigDecimal::class, BigDecimalNumberSerializer)
        contextual(OffsetDateTime::class, OffsetDateTimeAdapter)
        contextual(LocalDate::class, LocalDateAdapter)
        contextual(UUID::class, UUIDAdapter)
    }

    @OptIn(ExperimentalSerializationApi::class)
    val instance: Json by lazy {
        Json {
            serializersModule = this@MuhaasibJson.serializersModule
            ignoreUnknownKeys = true
            explicitNulls = false
            encodeDefaults = false
            isLenient = true
        }
    }
}
