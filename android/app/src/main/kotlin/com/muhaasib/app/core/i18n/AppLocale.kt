package com.muhaasib.app.core.i18n

import android.content.Context
import android.content.ContextWrapper
import android.content.res.AssetManager
import android.content.res.Configuration
import android.content.res.Resources
import java.util.Locale

/**
 * Supported UI locales per requirements.md §15.
 * Canonical business data, numeric currency formatting, and API codes remain language-neutral;
 * only presentation strings and layout direction change.
 */
enum class AppLocale(
    val tag: String,
    val nativeName: String,
    val englishName: String,
    val isRtl: Boolean,
) {
    ENGLISH(tag = "en", nativeName = "English", englishName = "English", isRtl = false),
    HINDI(tag = "hi", nativeName = "हिन्दी", englishName = "Hindi", isRtl = false),
    HINGLISH(tag = "hi-Latn", nativeName = "Hinglish", englishName = "Hinglish", isRtl = false),
    URDU(tag = "ur", nativeName = "اردو", englishName = "Urdu", isRtl = true),
    ;

    fun toJavaLocale(): Locale = Locale.forLanguageTag(tag)

    /**
     * Returns a Context whose resources/assets resolve strings and layout direction for this locale
     * while preserving Activity delegation for services like printing, clipboard, and intents.
     */
    fun createLocalizedContext(base: Context): Context {
        val locale = toJavaLocale()
        val config = Configuration(base.resources.configuration)
        config.setLocale(locale)
        config.setLayoutDirection(locale)
        val configContext = base.createConfigurationContext(config)
        return LocalizedContextWrapper(base = base, localizedResourcesContext = configContext)
    }

    private class LocalizedContextWrapper(
        base: Context,
        private val localizedResourcesContext: Context,
    ) : ContextWrapper(base) {
        override fun getResources(): Resources = localizedResourcesContext.resources

        override fun getAssets(): AssetManager = localizedResourcesContext.assets

        override fun createConfigurationContext(overrideConfiguration: Configuration): Context =
            localizedResourcesContext.createConfigurationContext(overrideConfiguration)
    }

    companion object {
        fun fromTag(raw: String?): AppLocale {
            val normalized = raw?.trim()?.replace('_', '-')?.lowercase(Locale.ROOT) ?: return ENGLISH
            return when (normalized) {
                "en", "en-in", "en-us", "en-gb" -> ENGLISH
                "hi", "hi-in", "hi-deva" -> HINDI
                "hi-latn", "hi-latn-in", "hinglish" -> HINGLISH
                "ur", "ur-in", "ur-pk" -> URDU
                else -> entries.firstOrNull { it.tag.equals(normalized, ignoreCase = true) } ?: ENGLISH
            }
        }
    }
}
