package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.CheckoutCartLine
import com.muhaasib.app.api.generated.models.CheckoutCommand
import com.muhaasib.app.api.generated.models.CheckoutPayment
import com.muhaasib.app.api.generated.models.CheckoutResult
import com.muhaasib.app.api.generated.models.RecordPaymentBody
import com.muhaasib.app.api.generated.models.RecordPaymentResult
import com.muhaasib.app.api.generated.models.SaleDetailDto
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.data.local.SaleCacheEntity
import com.muhaasib.app.data.local.SaleDao
import com.muhaasib.app.data.local.SyncMetadataDao
import com.muhaasib.app.data.local.SyncMetadataEntity
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.withContext
import java.math.BigDecimal
import javax.inject.Inject
import javax.inject.Singleton

data class CartItemInput(
    val productId: String,
    val qty: Int,
    val imei: String? = null,
    val isGift: Boolean = false,
    val overridePricePerUnit: BigDecimal? = null,
)

data class PaymentInput(
    val paymentMode: String,
    val amount: BigDecimal,
)

@Singleton
class PosAndSalesRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    private val saleDao: SaleDao,
    private val syncMetadataDao: SyncMetadataDao,
    private val clock: ClockProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    fun observeSales(branchId: String, dueOnly: Boolean, query: String): Flow<List<SaleCacheEntity>> =
        saleDao.observeSalesForBranch(branchId, dueOnly, query)

    fun observeSalesSync(branchId: String): Flow<SyncMetadataEntity?> =
        syncMetadataDao.observeScope(SaleDao.scopeKey(branchId))

    suspend fun checkoutOnline(
        idempotencyKey: String,
        lines: List<CartItemInput>,
        customerId: String?,
        walkInCustomerName: String?,
        invoiceDiscount: BigDecimal,
        payments: List<PaymentInput>,
        description: String?,
    ): AppResult<CheckoutResult> = withContext(ioDispatcher) {
        val command = CheckoutCommand(
            lines = lines.map {
                CheckoutCartLine(
                    productId = it.productId,
                    qty = it.qty,
                    imei = it.imei,
                    isGift = it.isGift,
                    overridePricePerUnit = it.overridePricePerUnit,
                )
            },
            customerId = customerId,
            walkInCustomerName = walkInCustomerName?.takeIf { it.isNotBlank() },
            invoiceDiscount = invoiceDiscount,
            invoiceType = "TaxInvoice",
            payments = payments.map { CheckoutPayment(paymentMode = it.paymentMode, amount = it.amount) },
            description = description?.takeIf { it.isNotBlank() },
        )
        safeApiCall { apiProvider.posApi().posCheckout(command, idempotencyKey = idempotencyKey) }
    }

    suspend fun syncSalesForBranch(branchId: String): AppResult<Int> = withContext(ioDispatcher) {
        when (val res = safeApiCall { apiProvider.salesApi().salesGetSales(page = 1, pageSize = 100) }) {
            is AppResult.Failure -> res
            is AppResult.Success -> {
                val now = clock.nowEpochMs()
                val items = res.value.items.orEmpty().mapNotNull { dto ->
                    val id = dto.id ?: return@mapNotNull null
                    val balance = dto.balance ?: BigDecimal.ZERO
                    SaleCacheEntity(
                        id = id,
                        branchId = branchId,
                        invoiceNumber = dto.invoiceNumber.orEmpty(),
                        saleDateIso = dto.saleDate?.toString().orEmpty(),
                        customerName = dto.customerName.orEmpty(),
                        grandTotal = dto.grandTotal ?: BigDecimal.ZERO,
                        amountPaid = dto.amountPaid ?: BigDecimal.ZERO,
                        balance = balance,
                        hasDue = balance > BigDecimal.ZERO,
                        status = dto.status.orEmpty(),
                        invoiceType = dto.invoiceType.orEmpty(),
                        paymentMode = dto.paymentMode,
                        lastSyncedAtEpochMs = now,
                    )
                }
                saleDao.replaceForBranchWithSync(branchId, items, now, syncMetadataDao)
                AppResult.Success(items.size)
            }
        }
    }

    suspend fun getSaleDetail(saleId: String): AppResult<SaleDetailDto> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.salesApi().salesGetSaleById(saleId) }
    }

    suspend fun recordBillPayment(
        saleId: String,
        amount: BigDecimal,
        paymentMode: String,
        idempotencyKey: String,
    ): AppResult<RecordPaymentResult> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.salesApi().salesRecordPayment(
                id = saleId,
                recordPaymentBody = RecordPaymentBody(amount = amount, paymentMode = paymentMode),
                idempotencyKey = idempotencyKey,
            )
        }
    }
}
