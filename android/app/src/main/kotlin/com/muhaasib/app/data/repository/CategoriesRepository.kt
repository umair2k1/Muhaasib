package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.CategoryAttributeInput
import com.muhaasib.app.api.generated.models.CategoryDto
import com.muhaasib.app.api.generated.models.CreateCategoryCommand
import com.muhaasib.app.api.generated.models.CreatedIdResponse
import com.muhaasib.app.api.generated.models.UpdateCategoryBody
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Canonical category attribute data types aligned with `Muhaasib.Domain.Catalog.AttributeDataTypes`.
 */
object CategoryAttributeDataTypes {
    const val TEXT = "text"
    const val NUMBER = "number"
    const val ENUM = "enum"
    const val DATE = "date"

    val all: List<String> = listOf(TEXT, NUMBER, ENUM, DATE)
}

/**
 * Parses comma- or newline-separated enum allowed values into distinct trimmed tokens,
 * preserving entry order and ignoring blanks.
 */
fun parseAllowedAttributeValues(raw: String): List<String> {
    if (raw.isBlank()) return emptyList()
    val seen = linkedMapOf<String, String>()
    raw.split(',', '\n', '\r')
        .map { it.trim() }
        .filter { it.isNotEmpty() }
        .forEach { value ->
            val key = value.lowercase(java.util.Locale.ROOT)
            if (key !in seen) {
                seen[key] = value
            }
        }
    return seen.values.toList()
}

@Singleton
class CategoriesRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    suspend fun listCategories(
        isActive: Boolean? = null,
        search: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<List<CategoryDto>> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.categoriesApi(expectedGeneration = gen).categoriesList(
                isActive = isActive,
                search = search?.trim()?.takeIf { it.isNotEmpty() },
            )
        }
    }

    suspend fun getCategoryById(
        id: String,
        expectedGeneration: Long? = null,
    ): AppResult<CategoryDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.categoriesApi(expectedGeneration = gen).categoriesGetById(id)
        }
    }

    suspend fun createCategory(
        name: String,
        description: String? = null,
        attributes: List<CategoryAttributeInput>? = null,
        expectedGeneration: Long? = null,
    ): AppResult<CreatedIdResponse> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.categoriesApi(expectedGeneration = gen).categoriesCreate(
                CreateCategoryCommand(
                    name = name.trim(),
                    description = description?.trim()?.ifEmpty { null },
                    attributes = attributes,
                ),
            )
        }
    }

    suspend fun updateCategory(
        id: String,
        name: String? = null,
        description: String? = null,
        isActive: Boolean? = null,
        attributes: List<CategoryAttributeInput>? = null,
        expectedGeneration: Long? = null,
    ): AppResult<Unit> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.categoriesApi(expectedGeneration = gen).categoriesUpdate(
                id = id,
                updateCategoryBody = UpdateCategoryBody(
                    name = name?.trim(),
                    description = description?.trim(),
                    isActive = isActive,
                    attributes = attributes,
                ),
            )
        }
    }
}
