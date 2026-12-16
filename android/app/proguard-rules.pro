# Keep kotlinx.serialization & Retrofit generated models
-keepattributes *Annotation*, InnerClasses
-dontnote kotlinx.serialization.SerializationKt
-keep,includedescriptorclasses class com.muhaasib.app.api.generated.** { *; }
-keepclassmembers class * {
    @kotlinx.serialization.SerialName <fields>;
}
