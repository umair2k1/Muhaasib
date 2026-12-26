pluginManagement {
    repositories {
        google {
            content {
                includeGroupByRegex("com\\.android.*")
                includeGroupByRegex("com\\.google.*")
                includeGroupByRegex("androidx.*")
            }
        }
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        mavenCentral()
    }
}

rootProject.name = "Muhaasib"
include(":app")

val enableInvoiceOcr = providers.gradleProperty("muhaasib.enableInvoiceOcr")
    .orNull
    ?.toBooleanStrictOrNull()
    ?: true
if (enableInvoiceOcr) {
    include(":feature-invoice-ocr")
}
