# Keep kotlinx.serialization & Retrofit generated models
-keepattributes *Annotation*, InnerClasses
-dontnote kotlinx.serialization.SerializationKt
-keep,includedescriptorclasses class com.muhaasib.app.api.generated.** { *; }
-keepclassmembers class * {
    @kotlinx.serialization.SerialName <fields>;
}

# Keep Retrofit offline sync interface and serialized local/update models
-keep interface com.muhaasib.app.core.network.OfflineSyncWriteApi { *; }
-keep,includedescriptorclasses class com.muhaasib.app.core.security.StoredSession { *; }
-keep,includedescriptorclasses class com.muhaasib.app.core.security.StoredSession$** { *; }
-keep,includedescriptorclasses class com.muhaasib.app.data.offline.Offline*Payload { *; }
-keep,includedescriptorclasses class com.muhaasib.app.data.offline.Offline*Payload$** { *; }
-keep,includedescriptorclasses class com.muhaasib.app.core.update.AppUpdateManifest { *; }
-keep,includedescriptorclasses class com.muhaasib.app.core.update.AppUpdateManifest$** { *; }
