package com.muhaasib.app.core.network

import com.muhaasib.app.BuildConfig
import com.muhaasib.app.api.generated.apis.ApprovalsApi
import com.muhaasib.app.api.generated.apis.AuthApi
import com.muhaasib.app.api.generated.apis.BranchesApi
import com.muhaasib.app.api.generated.apis.CustomersApi
import com.muhaasib.app.api.generated.apis.DevicesApi
import com.muhaasib.app.api.generated.apis.InventoryApi
import com.muhaasib.app.api.generated.apis.ManifestApi
import com.muhaasib.app.api.generated.apis.OfflineSyncApi
import com.muhaasib.app.api.generated.apis.PosApi
import com.muhaasib.app.api.generated.apis.ProductsApi
import com.muhaasib.app.api.generated.apis.SalesApi
import com.muhaasib.app.api.generated.models.CheckoutCommand
import com.muhaasib.app.api.generated.models.CheckoutResult
import com.muhaasib.app.api.generated.models.CreateCustomerCommand
import com.muhaasib.app.api.generated.models.CreatedIdResponse
import com.muhaasib.app.api.generated.models.RecordPaymentBody
import com.muhaasib.app.api.generated.models.RecordPaymentResult
import com.muhaasib.app.api.generated.models.StockInCommand
import com.muhaasib.app.api.generated.models.StockInResult
import com.muhaasib.app.core.security.SessionVault
import kotlinx.serialization.Serializable
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import retrofit2.Response
import retrofit2.Retrofit
import retrofit2.converter.kotlinx.serialization.asConverterFactory
import retrofit2.converter.scalars.ScalarsConverterFactory
import retrofit2.http.Body
import retrofit2.http.GET
import retrofit2.http.Header
import retrofit2.http.PATCH
import retrofit2.http.POST
import retrofit2.http.Path
import retrofit2.http.Query
import java.util.concurrent.TimeUnit
import javax.inject.Inject
import javax.inject.Singleton

interface BranchScopedPosApi {
    @POST("api/pos/checkout")
    suspend fun posCheckout(
        @Body checkoutCommand: CheckoutCommand,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Header("X-Branch-Id") branchId: String,
    ): Response<CheckoutResult>
}

interface BranchScopedProductsApi {
    @retrofit2.http.GET("api/products/barcodes")
    suspend fun productsListAllBarcodes(
        @Header("X-Branch-Id") branchId: String,
    ): Response<List<com.muhaasib.app.api.generated.models.ProductBarcodeDto>>
}

interface BranchScopedSalesApi {
    @POST("api/sales/{id}/payments")
    suspend fun salesRecordPayment(
        @Path("id") id: String,
        @Body recordPaymentBody: RecordPaymentBody,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Header("X-Branch-Id") branchId: String,
    ): Response<RecordPaymentResult>
}

interface BranchScopedPurchasesApi {
    @POST("api/purchases")
    suspend fun stockIn(
        @Body stockInCommand: StockInCommand,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Header("X-Branch-Id") branchId: String,
    ): Response<StockInResult>
}

@Serializable
data class ShopProfilePayload(
    val shopName: String = "",
    val gstin: String? = null,
    val address: String? = null,
    val phone: String? = null,
    val email: String? = null,
    val invoiceHeader: String? = null,
    val invoiceFooter: String? = null,
)

interface ShopSettingsApi {
    @GET("api/settings/{key}")
    suspend fun getShopProfile(
        @Path("key") key: String = "shop_profile",
        @Query("branchId") branchId: String? = null,
    ): Response<ShopProfilePayload>

    @PATCH("api/settings/{key}")
    suspend fun patchShopProfile(
        @Path("key") key: String = "shop_profile",
        @Body body: ShopProfilePayload,
        @Query("branchId") branchId: String? = null,
    ): Response<Unit>
}

interface OfflineSyncWriteApi {
    @POST("api/pos/checkout")
    suspend fun syncPosCheckout(
        @Body checkoutCommand: CheckoutCommand,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Header("X-Operation-Id") operationId: String,
        @Header("X-Branch-Id") branchId: String,
        @Header("X-Retry-Count") retryCount: Int,
        @Header("X-Offline-Sync") offlineSync: String = "true",
        @Header("X-Sync-Mode") syncMode: String = "offline",
    ): Response<CheckoutResult>

    @POST("api/customers")
    suspend fun syncCreateCustomer(
        @Body createCustomerCommand: CreateCustomerCommand,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Header("X-Operation-Id") operationId: String,
        @Header("X-Retry-Count") retryCount: Int,
        @Header("X-Offline-Sync") offlineSync: String = "true",
        @Header("X-Sync-Mode") syncMode: String = "offline",
    ): Response<CreatedIdResponse>

    @POST("api/sales/{id}/payments")
    suspend fun syncSalesRecordPayment(
        @Path("id") id: String,
        @Body recordPaymentBody: RecordPaymentBody,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Header("X-Operation-Id") operationId: String,
        @Header("X-Branch-Id") branchId: String,
        @Header("X-Retry-Count") retryCount: Int,
        @Header("X-Offline-Sync") offlineSync: String = "true",
        @Header("X-Sync-Mode") syncMode: String = "offline",
    ): Response<RecordPaymentResult>
}

/**
 * Provides Retrofit service proxies backed by the generated OpenAPI contract.
 * Rebuilds the Retrofit instance automatically when the configured server URL changes.
 */
@Singleton
class MuhaasibApiProvider @Inject constructor(
    val sessionVault: SessionVault,
    headersInterceptor: MuhaasibHeadersInterceptor,
    val tokenAuthenticator: TokenAuthenticator,
) {
    val okHttpClient: OkHttpClient = OkHttpClient.Builder()
        .addInterceptor(headersInterceptor)
        .authenticator(tokenAuthenticator)
        .connectTimeout(15, TimeUnit.SECONDS)
        .readTimeout(30, TimeUnit.SECONDS)
        .writeTimeout(30, TimeUnit.SECONDS)
        .build()

    @Volatile
    private var cachedBaseUrl: String? = null

    @Volatile
    private var cachedRetrofit: Retrofit? = null

    fun validateServerUrl(rawUrl: String): Result<String> {
        val normalized = SessionVault.normalizeBaseUrl(rawUrl)
        val parsed = normalized.toHttpUrlOrNull()
            ?: return Result.failure(IllegalArgumentException("Invalid server URL."))
        if (!parsed.isHttps && !BuildConfig.ALLOW_CLEARTEXT_DEV) {
            return Result.failure(IllegalArgumentException("HTTPS is required for production connections."))
        }
        return Result.success(normalized)
    }

    @Synchronized
    private fun retrofit(): Retrofit {
        val targetBaseUrl = sessionVault.getServerBaseUrl().trimEnd('/') + "/"
        val current = cachedRetrofit
        if (current != null && cachedBaseUrl == targetBaseUrl) {
            return current
        }

        val created = Retrofit.Builder()
            .baseUrl(targetBaseUrl)
            .client(okHttpClient)
            .addConverterFactory(ScalarsConverterFactory.create())
            .addConverterFactory(MuhaasibJson.instance.asConverterFactory("application/json".toMediaType()))
            .build()

        cachedBaseUrl = targetBaseUrl
        cachedRetrofit = created
        return created
    }

    private fun retrofitForGeneration(expectedGeneration: Long?): Retrofit {
        val base = retrofit()
        if (expectedGeneration == null) return base
        return base.newBuilder()
            .callFactory { request ->
                val tagged = if (request.tag(SessionGenerationTag::class.java) != null) {
                    request
                } else {
                    request.newBuilder()
                        .tag(SessionGenerationTag::class.java, SessionGenerationTag(expectedGeneration))
                        .build()
                }
                okHttpClient.newCall(tagged)
            }
            .build()
    }

    fun authApi(): AuthApi = retrofit().create(AuthApi::class.java)
    fun devicesApi(): DevicesApi = retrofit().create(DevicesApi::class.java)
    fun branchesApi(): BranchesApi = retrofit().create(BranchesApi::class.java)
    fun productsApi(): ProductsApi = retrofit().create(ProductsApi::class.java)
    fun branchScopedProductsApi(): BranchScopedProductsApi = retrofit().create(BranchScopedProductsApi::class.java)
    fun inventoryApi(): InventoryApi = retrofit().create(InventoryApi::class.java)
    fun posApi(expectedGeneration: Long? = null): PosApi =
        retrofitForGeneration(expectedGeneration).create(PosApi::class.java)
    fun branchScopedPosApi(expectedGeneration: Long? = null): BranchScopedPosApi =
        retrofitForGeneration(expectedGeneration).create(BranchScopedPosApi::class.java)
    fun salesApi(expectedGeneration: Long? = null): SalesApi =
        retrofitForGeneration(expectedGeneration).create(SalesApi::class.java)
    fun branchScopedSalesApi(expectedGeneration: Long? = null): BranchScopedSalesApi =
        retrofitForGeneration(expectedGeneration).create(BranchScopedSalesApi::class.java)
    fun branchScopedPurchasesApi(): BranchScopedPurchasesApi =
        retrofit().create(BranchScopedPurchasesApi::class.java)
    fun shopSettingsApi(): ShopSettingsApi =
        retrofit().create(ShopSettingsApi::class.java)
    fun customersApi(): CustomersApi = retrofit().create(CustomersApi::class.java)
    fun manifestApi(): ManifestApi = retrofit().create(ManifestApi::class.java)
    fun offlineSyncApi(expectedGeneration: Long? = null): OfflineSyncApi =
        retrofitForGeneration(expectedGeneration).create(OfflineSyncApi::class.java)
    fun approvalsApi(expectedGeneration: Long? = null): ApprovalsApi =
        retrofitForGeneration(expectedGeneration).create(ApprovalsApi::class.java)
    fun offlineSyncWriteApi(expectedGeneration: Long? = null): OfflineSyncWriteApi =
        retrofitForGeneration(expectedGeneration).create(OfflineSyncWriteApi::class.java)
}
