import org.jetbrains.kotlin.gradle.dsl.JvmTarget
import org.openapitools.generator.gradle.plugin.tasks.GenerateTask

plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.kotlin.serialization)
    alias(libs.plugins.ksp)
    alias(libs.plugins.hilt)
    alias(libs.plugins.openapi.generator)
}

val generatedOpenApiDir = layout.buildDirectory.dir("generated/openapi")
val openApiSpecFile = rootProject.layout.projectDirectory.file("../frontend/src/app/core/api/openapi.json")
val enableInvoiceOcr = providers.gradleProperty("muhaasib.enableInvoiceOcr")
    .orNull
    ?.toBooleanStrictOrNull()
    ?: true

fun readBuildProperty(name: String): String? =
    providers.gradleProperty(name).orNull?.trim()?.takeIf { it.isNotEmpty() }
        ?: providers.environmentVariable(name).orNull?.trim()?.takeIf { it.isNotEmpty() }

fun readRawBuildProperty(name: String): String? =
    providers.gradleProperty(name).orNull?.takeIf { it.isNotEmpty() }
        ?: providers.environmentVariable(name).orNull?.takeIf { it.isNotEmpty() }

fun String.escapeForBuildConfig(): String =
    replace("\\", "\\\\").replace("\"", "\\\"")

val configuredVersionCode = readBuildProperty("MUHAASIB_VERSION_CODE")?.let { raw ->
    val parsed = raw.toIntOrNull()
        ?: throw GradleException("Invalid MUHAASIB_VERSION_CODE '$raw': expected a positive integer.")
    if (parsed < 1) {
        throw GradleException("Invalid MUHAASIB_VERSION_CODE '$raw': must be >= 1.")
    }
    parsed
} ?: 1

val configuredVersionName = readBuildProperty("MUHAASIB_VERSION_NAME") ?: "0.1.0"
val defaultUpdateManifestUrl = "https://github.com/umair2k1/Muhaasib/releases/download/android-latest/latest.json"
val configuredUpdateManifestUrl = readBuildProperty("MUHAASIB_UPDATE_MANIFEST_URL") ?: defaultUpdateManifestUrl

val releaseKeystorePath = readBuildProperty("ANDROID_KEYSTORE_PATH")
val releaseKeystorePassword = readRawBuildProperty("ANDROID_KEYSTORE_PASSWORD")
val releaseKeyAlias = readBuildProperty("ANDROID_KEY_ALIAS")
val releaseKeyPassword = readRawBuildProperty("ANDROID_KEY_PASSWORD")
val releaseSigningValues = listOf(
    "ANDROID_KEYSTORE_PATH" to releaseKeystorePath,
    "ANDROID_KEYSTORE_PASSWORD" to releaseKeystorePassword,
    "ANDROID_KEY_ALIAS" to releaseKeyAlias,
    "ANDROID_KEY_PASSWORD" to releaseKeyPassword,
)
val hasCompleteReleaseSigning = releaseSigningValues.all { it.second != null }
val missingReleaseSigningKeys = releaseSigningValues.filter { it.second == null }.map { it.first }
val hasPartialReleaseSigning = releaseSigningValues.any { it.second != null } && !hasCompleteReleaseSigning
val releaseKeystoreFile = releaseKeystorePath?.let { file(it) }

android {
    namespace = "com.muhaasib.app"
    compileSdk = 37

    defaultConfig {
        applicationId = "com.muhaasib.app"
        minSdk = 26
        targetSdk = 36
        versionCode = configuredVersionCode
        versionName = configuredVersionName
        buildConfigField(
            "String",
            "UPDATE_MANIFEST_URL",
            "\"${configuredUpdateManifestUrl.escapeForBuildConfig()}\"",
        )

        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
        buildConfigField("boolean", "ENABLE_INVOICE_OCR", enableInvoiceOcr.toString())
    }

    signingConfigs {
        if (hasCompleteReleaseSigning && releaseKeystoreFile != null) {
            create("release") {
                storeFile = releaseKeystoreFile
                storePassword = releaseKeystorePassword
                keyAlias = releaseKeyAlias
                keyPassword = releaseKeyPassword
            }
        }
    }

    buildTypes {
        debug {
            // Keep local dev installs isolated so they never collide with production signing certificates.
            applicationIdSuffix = ".dev"
            buildConfigField("boolean", "ENABLE_IN_APP_UPDATES", "false")
            buildConfigField("String", "DEFAULT_BASE_URL", "\"http://10.0.2.2:5000\"")
            buildConfigField("boolean", "ALLOW_CLEARTEXT_DEV", "true")
        }
        release {
            isMinifyEnabled = false
            if (hasCompleteReleaseSigning) {
                signingConfig = signingConfigs.getByName("release")
            }
            buildConfigField("boolean", "ENABLE_IN_APP_UPDATES", "true")
            buildConfigField("String", "DEFAULT_BASE_URL", "\"https://muhaasib.onrender.com\"")
            buildConfigField("boolean", "ALLOW_CLEARTEXT_DEV", "false")
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro"
            )
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    buildFeatures {
        compose = true
        buildConfig = true
    }

    sourceSets {
        getByName("main") {
            kotlin.directories.add(generatedOpenApiDir.get().dir("src/main/kotlin").asFile.path)
            kotlin.directories.add(if (enableInvoiceOcr) "src/ocrEnabled/kotlin" else "src/ocrDisabled/kotlin")
        }
    }

    testOptions {
        unitTests {
            isIncludeAndroidResources = true
            isReturnDefaultValues = true
            all {
                it.testLogging {
                    events("failed", "skipped")
                }
                it.addTestListener(object : TestListener {
                    override fun beforeSuite(suite: TestDescriptor) = Unit
                    override fun beforeTest(testDescriptor: TestDescriptor) = Unit
                    override fun afterTest(testDescriptor: TestDescriptor, result: TestResult) = Unit
                    override fun afterSuite(suite: TestDescriptor, result: TestResult) {
                        if (suite.parent == null) {
                            println(
                                "Gradle Test Summary: passed=${result.successfulTestCount}, " +
                                    "failed=${result.failedTestCount}, " +
                                    "skipped=${result.skippedTestCount}, " +
                                    "total=${result.testCount}"
                            )
                        }
                    }
                })
            }
        }
    }

    lint {
        abortOnError = true
        warningsAsErrors = false
        checkReleaseBuilds = false
    }

    packaging {
        resources {
            excludes += "/META-INF/{AL2.0,LGPL2.1}"
        }
    }
}

kotlin {
    compilerOptions {
        jvmTarget.set(JvmTarget.JVM_17)
    }
}

ksp {
    arg("room.schemaLocation", "$projectDir/schemas")
    arg("room.incremental", "true")
}

tasks.named<GenerateTask>("openApiGenerate") {
    generatorName.set("kotlin")
    library.set("jvm-retrofit2")
    inputSpec.set(openApiSpecFile.asFile.absolutePath)
    outputDir.set(generatedOpenApiDir.get().asFile.absolutePath)
    packageName.set("com.muhaasib.app.api.generated")
    apiPackage.set("com.muhaasib.app.api.generated.apis")
    modelPackage.set("com.muhaasib.app.api.generated.models")
    invokerPackage.set("com.muhaasib.app.api.generated.infrastructure")
    generateApiTests.set(false)
    generateModelTests.set(false)
    generateApiDocumentation.set(false)
    generateModelDocumentation.set(false)
    skipValidateSpec.set(true)
    configOptions.set(
        mapOf(
            "serializationLibrary" to "kotlinx_serialization",
            "useCoroutines" to "true",
            "enumPropertyNaming" to "UPPERCASE",
            "omitGradleWrapper" to "true",
        )
    )
    typeMappings.set(
        mapOf(
            "number" to "java.math.BigDecimal",
            "decimal" to "java.math.BigDecimal",
            "double" to "java.math.BigDecimal",
            "float" to "java.math.BigDecimal",
            "guid" to "kotlin.String",
            "uuid" to "kotlin.String",
            "date-time" to "kotlin.String",
            "date" to "kotlin.String",
        )
    )
    importMappings.set(
        mapOf(
            "java.math.BigDecimal" to "java.math.BigDecimal",
        )
    )
}

tasks.configureEach {
    if (name.startsWith("compile") || name.startsWith("ksp")) {
        dependsOn(tasks.named("openApiGenerate"))
    }
}

val validateReleaseSigningTask = tasks.register("validateReleaseSigning") {
    doLast {
        if (hasPartialReleaseSigning) {
            throw GradleException(
                "Incomplete Android release signing configuration; missing: " +
                    missingReleaseSigningKeys.joinToString(", "),
            )
        }
        if (releaseKeystoreFile != null && !releaseKeystoreFile.isFile) {
            throw GradleException(
                "ANDROID_KEYSTORE_PATH does not point to an existing file: ${releaseKeystoreFile.absolutePath}",
            )
        }
    }
}

tasks.configureEach {
    if (name in setOf("validateSigningRelease", "packageRelease", "assembleRelease", "bundleRelease")) {
        dependsOn(validateReleaseSigningTask)
    }
}

dependencies {
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.lifecycle.runtime.ktx)
    implementation(libs.androidx.lifecycle.runtime.compose)
    implementation(libs.androidx.lifecycle.viewmodel.compose)
    implementation(libs.androidx.navigation.compose)

    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.compose.ui.graphics)
    implementation(libs.androidx.compose.ui.tooling.preview)
    implementation(libs.androidx.compose.material3)
    implementation(libs.androidx.compose.material.icons.extended)

    implementation(libs.hilt.android)
    ksp(libs.hilt.compiler)
    implementation(libs.androidx.hilt.navigation.compose)

    implementation(libs.androidx.room.runtime)
    implementation(libs.androidx.room.ktx)
    ksp(libs.androidx.room.compiler)
    implementation(libs.androidx.sqlite.ktx)
    implementation(libs.sqlcipher.android)
    implementation(libs.androidx.work.runtime)

    implementation(libs.androidx.security.crypto)
    implementation(libs.tink.android)

    implementation(libs.retrofit)
    implementation(libs.retrofit.converter.kotlinx.serialization)
    implementation(libs.retrofit.converter.scalars)
    implementation(libs.okhttp)
    implementation(libs.okhttp.logging.interceptor)
    implementation(libs.kotlinx.serialization.json)
    implementation(libs.kotlinx.coroutines.android)

    // CameraX + ML Kit Barcode Scanning
    implementation(libs.androidx.camera.core)
    implementation(libs.androidx.camera.camera2)
    implementation(libs.androidx.camera.lifecycle)
    implementation(libs.androidx.camera.view)
    implementation(libs.mlkit.barcode.scanning)

    // Optional removable §21 OCR/AI invoice extraction module
    if (enableInvoiceOcr) {
        implementation(project(":feature-invoice-ocr"))
    }

    testImplementation(libs.junit)
    testImplementation(libs.androidx.test.core)
    testImplementation(libs.androidx.junit)
    testImplementation(libs.androidx.room.testing)
    testImplementation(libs.robolectric)
    testImplementation(libs.kotlinx.coroutines.test)
    testImplementation(libs.okhttp.mockwebserver)
    testImplementation(libs.androidx.compose.ui.test.junit4)

    androidTestImplementation(libs.androidx.junit)
    androidTestImplementation(libs.androidx.test.core)
    androidTestImplementation(libs.androidx.test.runner)
    androidTestImplementation(libs.androidx.room.testing)
    androidTestImplementation(libs.kotlinx.coroutines.test)
    androidTestImplementation(libs.okhttp.mockwebserver)

    debugImplementation(libs.androidx.compose.ui.tooling)
    debugImplementation(libs.androidx.compose.ui.test.manifest)
}
