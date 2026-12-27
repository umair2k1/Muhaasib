package com.muhaasib.app.core.network

import com.muhaasib.app.BuildConfig
import com.muhaasib.app.api.generated.apis.ApprovalsApi
import com.muhaasib.app.api.generated.apis.AuthApi
import com.muhaasib.app.api.generated.apis.BranchesApi
import com.muhaasib.app.api.generated.apis.CashApi
import com.muhaasib.app.api.generated.apis.CatalogLookupApi
import com.muhaasib.app.api.generated.apis.CategoriesApi
import com.muhaasib.app.api.generated.apis.CustomersApi
import com.muhaasib.app.api.generated.apis.DevicesApi
import com.muhaasib.app.api.generated.apis.DiagnosticsApi
import com.muhaasib.app.api.generated.apis.DocumentsApi
import com.muhaasib.app.api.generated.apis.EmployeeAdvancesApi
import com.muhaasib.app.api.generated.apis.ExpenseCategoriesApi
import com.muhaasib.app.api.generated.apis.ExpensesApi
import com.muhaasib.app.api.generated.apis.ExportsApi
import com.muhaasib.app.api.generated.apis.ImportsApi
import com.muhaasib.app.api.generated.apis.InventoryApi
import com.muhaasib.app.api.generated.apis.InvoiceExtractionDraftsApi
import com.muhaasib.app.api.generated.apis.KeyManagementApi
import com.muhaasib.app.api.generated.apis.LiabilitiesApi
import com.muhaasib.app.api.generated.apis.LocationTypesApi
import com.muhaasib.app.api.generated.apis.ManifestApi
import com.muhaasib.app.api.generated.apis.OfflineSyncApi
import com.muhaasib.app.api.generated.apis.OpeningBalancesApi
import com.muhaasib.app.api.generated.apis.PaymentVerificationsApi
import com.muhaasib.app.api.generated.apis.PosApi
import com.muhaasib.app.api.generated.apis.ProductsApi
import com.muhaasib.app.api.generated.apis.PurchasesApi
import com.muhaasib.app.api.generated.apis.ReportsApi
import com.muhaasib.app.api.generated.apis.RolesApi
import com.muhaasib.app.api.generated.apis.SalesApi
import com.muhaasib.app.api.generated.apis.SavingsApi
import com.muhaasib.app.api.generated.apis.SettingsApi
import com.muhaasib.app.api.generated.apis.SupplierReturnsApi
import com.muhaasib.app.api.generated.apis.SuppliersApi
import com.muhaasib.app.api.generated.apis.TransfersApi
import com.muhaasib.app.api.generated.apis.UsersApi
import com.muhaasib.app.api.generated.apis.WarrantiesApi
import com.muhaasib.app.api.generated.apis.WasooliApi
import com.muhaasib.app.api.generated.models.CheckoutCommand
import com.muhaasib.app.api.generated.models.CheckoutResult
import com.muhaasib.app.api.generated.models.CreateCustomerCommand
import com.muhaasib.app.api.generated.models.CreatedIdResponse
import com.muhaasib.app.api.generated.models.CreateExpenseCommand
import com.muhaasib.app.api.generated.models.ExchangeSaleBody
import com.muhaasib.app.api.generated.models.ExchangeSaleResult
import com.muhaasib.app.api.generated.models.ReceiveTransferRequest
import com.muhaasib.app.api.generated.models.ReceiveTransferResultDto
import com.muhaasib.app.api.generated.models.RecordPaymentBody
import com.muhaasib.app.api.generated.models.RecordPaymentResult
import com.muhaasib.app.api.generated.models.RecordSupplierTransactionBody
import com.muhaasib.app.api.generated.models.RecordWasooliCollectionBody
import com.muhaasib.app.api.generated.models.RefundSaleBody
import com.muhaasib.app.api.generated.models.StockInCommand
import com.muhaasib.app.api.generated.models.StockInResult
import com.muhaasib.app.api.generated.models.TransferDispatchResponse
import com.muhaasib.app.api.generated.models.WasooliCollectionDto
import com.muhaasib.app.core.security.SessionVault
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonElement
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.Interceptor
import okhttp3.MediaType
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.RequestBody
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.ResponseBody
import okio.Buffer
import okio.BufferedSource
import okio.ForwardingSource
import okio.buffer
import retrofit2.Converter
import retrofit2.Response
import retrofit2.Retrofit
import retrofit2.converter.kotlinx.serialization.asConverterFactory
import retrofit2.converter.scalars.ScalarsConverterFactory
import retrofit2.http.Body
import retrofit2.http.Header
import retrofit2.http.POST
import retrofit2.http.Path
import java.io.IOException
import java.lang.reflect.Type
import java.util.concurrent.TimeUnit
import javax.inject.Inject
import javax.inject.Singleton

private val JSON_MEDIA_TYPE = "application/json".toMediaType()

data class MaxResponseBytesTag(val maxBytes: Long)

class ExportTooLargeException(val maxBytes: Long) : IOException(
    "Export file exceeds the maximum allowed download size of $maxBytes bytes.",
)

/**
 * Enforces a hard response-size ceiling below Retrofit's buffering converter so oversized
 * non-`@Streaming` downloads abort immediately instead of buffering unbounded bytes into memory.
 */
private object MaxResponseBytesInterceptor : Interceptor {
    override fun intercept(chain: Interceptor.Chain): okhttp3.Response {
        val request = chain.request()
        val maxBytes = request.tag(MaxResponseBytesTag::class.java)?.maxBytes
            ?: return chain.proceed(request)
        val response = chain.proceed(request)
        if (!response.isSuccessful) return response
        val body = response.body ?: return response
        val declaredLength = body.contentLength()
        if (declaredLength > maxBytes) {
            response.close()
            throw ExportTooLargeException(maxBytes)
        }
        return response.newBuilder()
            .body(SizeLimitedResponseBody(body, maxBytes))
            .build()
    }
}

private class SizeLimitedResponseBody(
    private val delegate: ResponseBody,
    private val maxBytes: Long,
) : ResponseBody() {
    private val limitedSource: BufferedSource = object : ForwardingSource(delegate.source()) {
        private var bytesReadTotal = 0L
        override fun read(sink: Buffer, byteCount: Long): Long {
            val read = super.read(sink, byteCount)
            if (read > 0L) {
                bytesReadTotal += read
                if (bytesReadTotal > maxBytes) {
                    throw ExportTooLargeException(maxBytes)
                }
            }
            return read
        }
    }.buffer()

    override fun contentType(): MediaType? = delegate.contentType()
    override fun contentLength(): Long = delegate.contentLength()
    override fun source(): BufferedSource = limitedSource
    override fun close() = delegate.close()
}

/**
 * Serializes [JsonElement] values passed to OpenAPI-generated dynamic `Any` `@Body` parameters
 * (such as `SettingsApi.settingsPatchSetting`), failing explicitly for unsupported types.
 */
private object JsonElementAnyConverterFactory : Converter.Factory() {
    override fun requestBodyConverter(
        type: Type,
        parameterAnnotations: Array<out Annotation>,
        methodAnnotations: Array<out Annotation>,
        retrofit: Retrofit,
    ): Converter<*, RequestBody>? {
        if (type != Any::class.java) return null
        return Converter<Any, RequestBody> { value ->
            when (value) {
                is JsonElement -> value.toString().toRequestBody(JSON_MEDIA_TYPE)
                else -> throw IllegalArgumentException(
                    "Unsupported dynamic OpenAPI body type: ${value.javaClass.name}. Pass a JsonElement.",
                )
            }
        }
    }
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

@Serializable
data class BarcodeSettingsPayload(
    val allowDuplicateBarcodeAcrossVariants: Boolean = false,
    val internalBarcodePrefix: String = "MHB",
    val internalBarcodeFormat: String = "CODE128",
    val enableSmartConsumerLookup: Boolean = false,
)

/**
 * Dedicated offline sync write interface retained because offline replay protocol headers
 * (`X-Operation-Id`, `X-Retry-Count`, `X-Offline-Sync`, `X-Sync-Mode`) are not modeled in
 * the OpenAPI spec.
 */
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

    @POST("api/purchases")
    suspend fun syncPurchaseCreate(
        @Body command: StockInCommand,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Header("X-Operation-Id") operationId: String,
        @Header("X-Branch-Id") branchId: String,
        @Header("X-Retry-Count") retryCount: Int,
        @Header("X-Offline-Sync") offlineSync: String = "true",
        @Header("X-Sync-Mode") syncMode: String = "offline",
    ): Response<StockInResult>

    @POST("api/expenses")
    suspend fun syncExpenseCreate(
        @Body command: CreateExpenseCommand,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Header("X-Operation-Id") operationId: String,
        @Header("X-Branch-Id") branchId: String,
        @Header("X-Retry-Count") retryCount: Int,
        @Header("X-Offline-Sync") offlineSync: String = "true",
        @Header("X-Sync-Mode") syncMode: String = "offline",
    ): Response<CreatedIdResponse>

    @POST("api/wasooli/collections")
    suspend fun syncWasooliCollection(
        @Body body: RecordWasooliCollectionBody,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Header("X-Operation-Id") operationId: String,
        @Header("X-Branch-Id") branchId: String,
        @Header("X-Retry-Count") retryCount: Int,
        @Header("X-Offline-Sync") offlineSync: String = "true",
        @Header("X-Sync-Mode") syncMode: String = "offline",
    ): Response<WasooliCollectionDto>

    @POST("api/sales/{id}/refund")
    suspend fun syncSaleReturn(
        @Path("id") id: String,
        @Body body: RefundSaleBody,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Header("X-Operation-Id") operationId: String,
        @Header("X-Branch-Id") branchId: String,
        @Header("X-Retry-Count") retryCount: Int,
        @Header("X-Offline-Sync") offlineSync: String = "true",
        @Header("X-Sync-Mode") syncMode: String = "offline",
    ): Response<ResponseBody>

    @POST("api/sales/{id}/exchange")
    suspend fun syncSaleExchange(
        @Path("id") id: String,
        @Body body: ExchangeSaleBody,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Header("X-Operation-Id") operationId: String,
        @Header("X-Branch-Id") branchId: String,
        @Header("X-Retry-Count") retryCount: Int,
        @Header("X-Offline-Sync") offlineSync: String = "true",
        @Header("X-Sync-Mode") syncMode: String = "offline",
    ): Response<ExchangeSaleResult>

    @POST("api/suppliers/{id}/transactions")
    suspend fun syncSupplierPayment(
        @Path("id") id: String,
        @Body body: RecordSupplierTransactionBody,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Header("X-Operation-Id") operationId: String,
        @Header("X-Branch-Id") branchId: String,
        @Header("X-Retry-Count") retryCount: Int,
        @Header("X-Offline-Sync") offlineSync: String = "true",
        @Header("X-Sync-Mode") syncMode: String = "offline",
    ): Response<CreatedIdResponse>

    @POST("api/inventory/transfers/{id}/dispatch")
    suspend fun syncTransferDispatch(
        @Path("id") id: String,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Header("X-Operation-Id") operationId: String,
        @Header("X-Branch-Id") branchId: String,
        @Header("X-Retry-Count") retryCount: Int,
        @Header("X-Offline-Sync") offlineSync: String = "true",
        @Header("X-Sync-Mode") syncMode: String = "offline",
    ): Response<TransferDispatchResponse>

    @POST("api/inventory/transfers/{id}/receive")
    suspend fun syncTransferReceipt(
        @Path("id") id: String,
        @Body body: ReceiveTransferRequest,
        @Header("Idempotency-Key") idempotencyKey: String,
        @Header("X-Operation-Id") operationId: String,
        @Header("X-Branch-Id") branchId: String,
        @Header("X-Retry-Count") retryCount: Int,
        @Header("X-Offline-Sync") offlineSync: String = "true",
        @Header("X-Sync-Mode") syncMode: String = "offline",
    ): Response<ReceiveTransferResultDto>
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
        .addInterceptor(MaxResponseBytesInterceptor)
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
            .addConverterFactory(JsonElementAnyConverterFactory)
            .addConverterFactory(MuhaasibJson.instance.asConverterFactory(JSON_MEDIA_TYPE))
            .build()

        cachedBaseUrl = targetBaseUrl
        cachedRetrofit = created
        return created
    }

    private fun retrofitFor(
        expectedGeneration: Long? = null,
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
        maxResponseBytes: Long? = null,
    ): Retrofit {
        val base = retrofit()
        val pinnedBranch = branchId?.trim()?.takeIf { it.isNotEmpty() }
        if (expectedGeneration == null && pinnedBranch == null && !pinBranchHeader && maxResponseBytes == null) return base
        return base.newBuilder()
            .callFactory { request ->
                var builder = request.newBuilder()
                var modified = false
                if (expectedGeneration != null && request.tag(SessionGenerationTag::class.java) == null) {
                    builder = builder.tag(SessionGenerationTag::class.java, SessionGenerationTag(expectedGeneration))
                    modified = true
                }
                if (maxResponseBytes != null && request.tag(MaxResponseBytesTag::class.java) == null) {
                    builder = builder.tag(MaxResponseBytesTag::class.java, MaxResponseBytesTag(maxResponseBytes))
                    modified = true
                }
                if (pinBranchHeader) {
                    builder = builder.tag(ExplicitBranchHeaderTag::class.java, ExplicitBranchHeaderTag(pinnedBranch))
                    modified = true
                } else if (pinnedBranch != null && request.header("X-Branch-Id").isNullOrBlank()) {
                    builder = builder.header("X-Branch-Id", pinnedBranch)
                    modified = true
                }
                okHttpClient.newCall(if (modified) builder.build() else request)
            }
            .build()
    }

    fun authApi(): AuthApi = retrofit().create(AuthApi::class.java)
    fun devicesApi(): DevicesApi = retrofit().create(DevicesApi::class.java)
    fun branchesApi(): BranchesApi = retrofit().create(BranchesApi::class.java)
    fun cashApi(expectedGeneration: Long? = null, branchId: String? = null): CashApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(CashApi::class.java)
    fun productsApi(branchId: String? = null): ProductsApi =
        retrofitFor(branchId = branchId).create(ProductsApi::class.java)
    fun inventoryApi(): InventoryApi = retrofit().create(InventoryApi::class.java)
    fun posApi(expectedGeneration: Long? = null, branchId: String? = null): PosApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(PosApi::class.java)
    fun paymentVerificationsApi(expectedGeneration: Long? = null, branchId: String? = null): PaymentVerificationsApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(PaymentVerificationsApi::class.java)
    fun salesApi(expectedGeneration: Long? = null, branchId: String? = null): SalesApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(SalesApi::class.java)
    fun savingsApi(expectedGeneration: Long? = null, branchId: String? = null): SavingsApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(SavingsApi::class.java)
    fun purchasesApi(expectedGeneration: Long? = null, branchId: String? = null): PurchasesApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(PurchasesApi::class.java)
    fun invoiceExtractionDraftsApi(
        expectedGeneration: Long? = null,
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
    ): InvoiceExtractionDraftsApi =
        retrofitFor(
            expectedGeneration = expectedGeneration,
            branchId = branchId,
            pinBranchHeader = pinBranchHeader,
        ).create(InvoiceExtractionDraftsApi::class.java)
    fun suppliersApi(expectedGeneration: Long? = null, branchId: String? = null): SuppliersApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(SuppliersApi::class.java)
    fun supplierReturnsApi(expectedGeneration: Long? = null, branchId: String? = null): SupplierReturnsApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(SupplierReturnsApi::class.java)
    fun transfersApi(expectedGeneration: Long? = null, branchId: String? = null): TransfersApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(TransfersApi::class.java)
    fun warrantiesApi(expectedGeneration: Long? = null, branchId: String? = null): WarrantiesApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(WarrantiesApi::class.java)
    fun wasooliApi(expectedGeneration: Long? = null, branchId: String? = null): WasooliApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(WasooliApi::class.java)
    fun categoriesApi(expectedGeneration: Long? = null): CategoriesApi =
        retrofitFor(expectedGeneration = expectedGeneration).create(CategoriesApi::class.java)
    fun settingsApi(expectedGeneration: Long? = null, branchId: String? = null): SettingsApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(SettingsApi::class.java)
    fun customersApi(
        expectedGeneration: Long? = null,
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
    ): CustomersApi =
        retrofitFor(
            expectedGeneration = expectedGeneration,
            branchId = branchId,
            pinBranchHeader = pinBranchHeader,
        ).create(CustomersApi::class.java)
    fun manifestApi(): ManifestApi = retrofit().create(ManifestApi::class.java)
    fun offlineSyncApi(expectedGeneration: Long? = null): OfflineSyncApi =
        retrofitFor(expectedGeneration = expectedGeneration).create(OfflineSyncApi::class.java)
    fun approvalsApi(expectedGeneration: Long? = null): ApprovalsApi =
        retrofitFor(expectedGeneration = expectedGeneration).create(ApprovalsApi::class.java)
    fun expensesApi(expectedGeneration: Long? = null, branchId: String? = null): ExpensesApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(ExpensesApi::class.java)
    fun employeeAdvancesApi(
        expectedGeneration: Long? = null,
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
    ): EmployeeAdvancesApi =
        retrofitFor(
            expectedGeneration = expectedGeneration,
            branchId = branchId,
            pinBranchHeader = pinBranchHeader,
        ).create(EmployeeAdvancesApi::class.java)
    fun expenseCategoriesApi(expectedGeneration: Long? = null): ExpenseCategoriesApi =
        retrofitFor(expectedGeneration = expectedGeneration).create(ExpenseCategoriesApi::class.java)
    fun reportsApi(
        expectedGeneration: Long? = null,
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
        maxResponseBytes: Long? = null,
    ): ReportsApi =
        retrofitFor(
            expectedGeneration = expectedGeneration,
            branchId = branchId,
            pinBranchHeader = pinBranchHeader,
            maxResponseBytes = maxResponseBytes,
        ).create(ReportsApi::class.java)
    fun exportsApi(
        expectedGeneration: Long? = null,
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
        maxResponseBytes: Long? = null,
    ): ExportsApi =
        retrofitFor(
            expectedGeneration = expectedGeneration,
            branchId = branchId,
            pinBranchHeader = pinBranchHeader,
            maxResponseBytes = maxResponseBytes,
        ).create(ExportsApi::class.java)
    fun openingBalancesApi(
        expectedGeneration: Long? = null,
        maxResponseBytes: Long? = null,
    ): OpeningBalancesApi =
        retrofitFor(
            expectedGeneration = expectedGeneration,
            branchId = null,
            pinBranchHeader = true,
            maxResponseBytes = maxResponseBytes,
        ).create(OpeningBalancesApi::class.java)
    fun importsApi(
        expectedGeneration: Long? = null,
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
    ): ImportsApi =
        retrofitFor(
            expectedGeneration = expectedGeneration,
            branchId = branchId,
            pinBranchHeader = pinBranchHeader,
        ).create(ImportsApi::class.java)
    fun usersApi(
        expectedGeneration: Long? = null,
        branchId: String? = null,
    ): UsersApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(UsersApi::class.java)
    fun rolesApi(
        expectedGeneration: Long? = null,
        branchId: String? = null,
    ): RolesApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(RolesApi::class.java)
    fun locationTypesApi(
        expectedGeneration: Long? = null,
        branchId: String? = null,
    ): LocationTypesApi =
        retrofitFor(expectedGeneration = expectedGeneration, branchId = branchId).create(LocationTypesApi::class.java)
    fun diagnosticsApi(
        expectedGeneration: Long? = null,
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
        maxResponseBytes: Long? = null,
    ): DiagnosticsApi =
        retrofitFor(
            expectedGeneration = expectedGeneration,
            branchId = branchId,
            pinBranchHeader = pinBranchHeader,
            maxResponseBytes = maxResponseBytes,
        ).create(DiagnosticsApi::class.java)
    fun documentsApi(
        expectedGeneration: Long? = null,
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
        maxResponseBytes: Long? = null,
    ): DocumentsApi =
        retrofitFor(
            expectedGeneration = expectedGeneration,
            branchId = branchId,
            pinBranchHeader = pinBranchHeader,
            maxResponseBytes = maxResponseBytes,
        ).create(DocumentsApi::class.java)
    fun keyManagementApi(
        expectedGeneration: Long? = null,
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
    ): KeyManagementApi =
        retrofitFor(
            expectedGeneration = expectedGeneration,
            branchId = branchId,
            pinBranchHeader = pinBranchHeader,
        ).create(KeyManagementApi::class.java)
    fun liabilitiesApi(
        expectedGeneration: Long? = null,
        branchId: String? = null,
        pinBranchHeader: Boolean = false,
    ): LiabilitiesApi =
        retrofitFor(
            expectedGeneration = expectedGeneration,
            branchId = branchId,
            pinBranchHeader = pinBranchHeader,
        ).create(LiabilitiesApi::class.java)
    fun offlineSyncWriteApi(expectedGeneration: Long? = null): OfflineSyncWriteApi =
        retrofitFor(expectedGeneration = expectedGeneration).create(OfflineSyncWriteApi::class.java)
    fun catalogLookupApi(expectedGeneration: Long? = null): CatalogLookupApi =
        retrofitFor(expectedGeneration = expectedGeneration).create(CatalogLookupApi::class.java)
}
