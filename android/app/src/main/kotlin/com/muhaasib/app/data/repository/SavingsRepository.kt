package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.ApprovalRequestDto
import com.muhaasib.app.api.generated.models.CloseSavingsBody
import com.muhaasib.app.api.generated.models.CreateApprovalBody
import com.muhaasib.app.api.generated.models.CustomerSavingsAccountDto
import com.muhaasib.app.api.generated.models.CustomerSavingsLedgerEntryDto
import com.muhaasib.app.api.generated.models.CustomerSavingsSummaryDto
import com.muhaasib.app.api.generated.models.EnrollSavingsBody
import com.muhaasib.app.api.generated.models.PagedResultOfApprovalRequestDto
import com.muhaasib.app.api.generated.models.PagedResultOfProductDto
import com.muhaasib.app.api.generated.models.RecordSavingsBonusBody
import com.muhaasib.app.api.generated.models.RecordSavingsDepositBody
import com.muhaasib.app.api.generated.models.RecordSavingsGiftBody
import com.muhaasib.app.api.generated.models.RecordSavingsWithdrawalBody
import com.muhaasib.app.api.generated.models.SavingsGiftDto
import com.muhaasib.app.api.generated.models.SavingsSchemePolicyDto
import com.muhaasib.app.api.generated.models.SavingsSpecialPriceResult
import com.muhaasib.app.api.generated.models.SavingsTransactionResult
import com.muhaasib.app.api.generated.models.SavingsTransferResult
import com.muhaasib.app.api.generated.models.SavingsUdhaarSettlementResult
import com.muhaasib.app.api.generated.models.SetSavingsSpecialPriceBody
import com.muhaasib.app.api.generated.models.SettleSavingsAgainstUdhaarBody
import com.muhaasib.app.api.generated.models.TransferCustomerSavingsBody
import com.muhaasib.app.api.generated.models.UpdateSavingsSettingsBody
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibJson
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import java.math.BigDecimal
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Canonical constants aligned with `Muhaasib.Domain.Savings.SavingsConstants`.
 */
object SavingsAccountStatuses {
    const val ACTIVE = "Active"
    const val CLOSED = "Closed"

    val filterable: List<String> = listOf(ACTIVE, CLOSED)
}

object SavingsLedgerEntryTypes {
    const val DEPOSIT = "Deposit"
    const val REDEMPTION = "Redemption"
    const val REDEMPTION_REVERSAL = "RedemptionReversal"
    const val WITHDRAWAL = "Withdrawal"
    const val TRANSFER_OUT = "TransferOut"
    const val TRANSFER_IN = "TransferIn"
    const val UDHAAR_SETTLEMENT = "UdhaarSettlement"
    const val BONUS = "Bonus"
    const val OPENING_BALANCE = "OpeningBalance"

    val creditTypes: Set<String> = setOf(
        DEPOSIT,
        REDEMPTION_REVERSAL,
        TRANSFER_IN,
        BONUS,
        OPENING_BALANCE,
    )
}

object SavingsPaymentModes {
    const val CASH = "Cash"
    const val UPI = "UPI"
    const val BANK_TRANSFER = "BankTransfer"
    const val DEBIT_CARD = "DebitCard"
    const val CREDIT_CARD = "CreditCard"
    const val CHEQUE = "Cheque"

    val supported: List<String> = listOf(
        CASH,
        UPI,
        BANK_TRANSFER,
        DEBIT_CARD,
        CREDIT_CARD,
        CHEQUE,
    )
}

object SavingsGiftTypes {
    const val WITH_PURCHASE = "WithPurchase"
    const val SPECIAL_OCCASION = "SpecialOccasion"

    val all: List<String> = listOf(SPECIAL_OCCASION, WITH_PURCHASE)
}

object SavingsLimits {
    const val MAX_NOTES_LENGTH = 500
    const val MAX_REFERENCE_LENGTH = 128
    const val MAX_OCCASION_NAME_LENGTH = 120
    const val MAX_ITEM_DESCRIPTION_LENGTH = 250
    val MAX_AMOUNT: BigDecimal = BigDecimal("9999999999999999.99")
    val DEFAULT_BENEFIT_DISCOUNT_PERCENT: BigDecimal = BigDecimal("5.00")
    val MAX_BENEFIT_DISCOUNT_PERCENT: BigDecimal = BigDecimal("100.00")

    val approvalOperationTypes: List<String> = listOf(
        ApprovalOperationTypes.SAVINGS_WITHDRAWAL,
        ApprovalOperationTypes.SAVINGS_TRANSFER,
        ApprovalOperationTypes.SAVINGS_UDHAAR_SETTLEMENT,
    )
}

@Singleton
class SavingsRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    suspend fun getAccounts(
        status: String? = null,
        search: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<List<CustomerSavingsAccountDto>> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen).savingsGetAccounts(
                status = status?.trim()?.takeIf { it.isNotEmpty() },
                search = search?.trim()?.takeIf { it.isNotEmpty() },
            )
        }
    }

    suspend fun getCustomerSummary(
        customerId: String,
        expectedGeneration: Long? = null,
    ): AppResult<CustomerSavingsSummaryDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen).savingsGetCustomerSummary(
                customerId = customerId,
            )
        }
    }

    suspend fun getCustomerLedger(
        customerId: String,
        fromDate: String? = null,
        toDate: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<List<CustomerSavingsLedgerEntryDto>> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen).savingsGetCustomerLedger(
                customerId = customerId,
                fromDate = fromDate?.trim()?.takeIf { it.isNotEmpty() },
                toDate = toDate?.trim()?.takeIf { it.isNotEmpty() },
            )
        }
    }

    suspend fun enroll(
        customerId: String,
        headerBranchId: String? = null,
        idempotencyKey: String? = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<CustomerSavingsAccountDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen, branchId = headerBranchId).savingsEnroll(
                enrollSavingsBody = EnrollSavingsBody(customerId = customerId),
                idempotencyKey = idempotencyKey,
            )
        }
    }

    suspend fun closeAccount(
        customerId: String,
        reason: String? = null,
        headerBranchId: String? = null,
        idempotencyKey: String? = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<CustomerSavingsAccountDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen, branchId = headerBranchId).savingsCloseAccount(
                customerId = customerId,
                closeSavingsBody = CloseSavingsBody(
                    reason = reason?.trim()?.takeIf { it.isNotEmpty() },
                ),
                idempotencyKey = idempotencyKey,
            )
        }
    }

    suspend fun recordDeposit(
        body: RecordSavingsDepositBody,
        headerBranchId: String? = body.branchId,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<SavingsTransactionResult> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen, branchId = headerBranchId).savingsRecordDeposit(
                recordSavingsDepositBody = body,
                idempotencyKey = idempotencyKey,
            )
        }
    }

    suspend fun recordBonus(
        body: RecordSavingsBonusBody,
        headerBranchId: String? = body.branchId,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<SavingsTransactionResult> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen, branchId = headerBranchId).savingsRecordBonus(
                recordSavingsBonusBody = body,
                idempotencyKey = idempotencyKey,
            )
        }
    }

    suspend fun recordWithdrawal(
        body: RecordSavingsWithdrawalBody,
        headerBranchId: String? = body.branchId,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<SavingsTransactionResult> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen, branchId = headerBranchId).savingsRecordWithdrawal(
                recordSavingsWithdrawalBody = body,
                idempotencyKey = idempotencyKey,
            )
        }
    }

    suspend fun transfer(
        body: TransferCustomerSavingsBody,
        headerBranchId: String? = body.branchId,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<SavingsTransferResult> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen, branchId = headerBranchId).savingsTransfer(
                transferCustomerSavingsBody = body,
                idempotencyKey = idempotencyKey,
            )
        }
    }

    suspend fun settleUdhaar(
        body: SettleSavingsAgainstUdhaarBody,
        headerBranchId: String? = body.branchId,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<SavingsUdhaarSettlementResult> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen, branchId = headerBranchId).savingsSettleUdhaar(
                settleSavingsAgainstUdhaarBody = body,
                idempotencyKey = idempotencyKey,
            )
        }
    }

    suspend fun getGifts(
        customerId: String? = null,
        fromDate: String? = null,
        toDate: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<List<SavingsGiftDto>> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen).savingsGetGifts(
                customerId = customerId?.trim()?.takeIf { it.isNotEmpty() },
                fromDate = fromDate?.trim()?.takeIf { it.isNotEmpty() },
                toDate = toDate?.trim()?.takeIf { it.isNotEmpty() },
            )
        }
    }

    suspend fun recordGift(
        body: RecordSavingsGiftBody,
        headerBranchId: String? = body.branchId,
        idempotencyKey: String = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<SavingsGiftDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen, branchId = headerBranchId).savingsRecordGift(
                recordSavingsGiftBody = body,
                idempotencyKey = idempotencyKey,
            )
        }
    }

    suspend fun getSettings(
        expectedGeneration: Long? = null,
    ): AppResult<SavingsSchemePolicyDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen).savingsGetSettings()
        }
    }

    suspend fun updateSettings(
        benefitDiscountPercent: BigDecimal,
        allowDiscountStacking: Boolean,
        headerBranchId: String? = null,
        idempotencyKey: String? = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<SavingsSchemePolicyDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen, branchId = headerBranchId).savingsUpdateSettings(
                updateSavingsSettingsBody = UpdateSavingsSettingsBody(
                    benefitDiscountPercent = benefitDiscountPercent,
                    allowDiscountStacking = allowDiscountStacking,
                ),
                idempotencyKey = idempotencyKey,
            )
        }
    }

    suspend fun setProductSpecialPrice(
        productId: String,
        productVariantId: String? = null,
        specialPrice: BigDecimal? = null,
        headerBranchId: String? = null,
        idempotencyKey: String? = UUID.randomUUID().toString(),
        expectedGeneration: Long? = null,
    ): AppResult<SavingsSpecialPriceResult> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.savingsApi(expectedGeneration = gen, branchId = headerBranchId).savingsSetProductSpecialPrice(
                productId = productId,
                setSavingsSpecialPriceBody = SetSavingsSpecialPriceBody(
                    specialPrice = specialPrice,
                    productVariantId = productVariantId?.trim()?.takeIf { it.isNotEmpty() },
                ),
                idempotencyKey = idempotencyKey,
            )
        }
    }

    suspend fun listSavingsApprovals(
        decision: String? = null,
        operationType: String? = null,
        page: Int = 1,
        pageSize: Int = 50,
        expectedGeneration: Long? = null,
    ): AppResult<PagedResultOfApprovalRequestDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        safeApiCall {
            apiProvider.approvalsApi(expectedGeneration = gen).approvalsList(
                decision = decision?.trim()?.takeIf { it.isNotEmpty() },
                operationType = operationType?.trim()?.takeIf { it.isNotEmpty() },
                page = page.coerceAtLeast(1),
                pageSize = pageSize.coerceIn(1, 100),
            )
        }
    }

    suspend fun requestSavingsApproval(
        operationType: String,
        savingsAccountId: String,
        customerName: String,
        amount: BigDecimal,
        branchId: String? = null,
        reason: String? = null,
        toCustomerId: String? = null,
        toCustomerName: String? = null,
        paymentMode: String? = null,
        idempotencyKey: String? = null,
        expectedGeneration: Long? = null,
    ): AppResult<ApprovalRequestDto> = withContext(ioDispatcher) {
        val gen = expectedGeneration ?: apiProvider.sessionVault.currentGeneration()
        val metadataJson = MuhaasibJson.instance.encodeToString(
            buildJsonObject {
                put("customerName", customerName)
                if (!toCustomerId.isNullOrBlank()) put("toCustomerId", toCustomerId.trim())
                if (!toCustomerName.isNullOrBlank()) put("toCustomerName", toCustomerName.trim())
                if (!paymentMode.isNullOrBlank()) put("paymentMode", paymentMode.trim())
            },
        )
        safeApiCall {
            apiProvider.approvalsApi(expectedGeneration = gen).approvalsCreate(
                createApprovalBody = CreateApprovalBody(
                    operationType = operationType,
                    entityType = "CustomerSavingsAccount",
                    entityId = savingsAccountId,
                    branchId = branchId?.trim()?.takeIf { it.isNotEmpty() },
                    requestedValue = amount,
                    requestReason = reason?.trim()?.takeIf { it.isNotEmpty() }
                        ?: when (operationType) {
                            ApprovalOperationTypes.SAVINGS_TRANSFER ->
                                "Savings transfer of $amount from $customerName"
                            ApprovalOperationTypes.SAVINGS_UDHAAR_SETTLEMENT ->
                                "Settle udhaar of $amount from savings for $customerName"
                            else ->
                                "Savings withdrawal of $amount for $customerName"
                        },
                    metadataJson = metadataJson,
                    isOffline = false,
                ),
                idempotencyKey = idempotencyKey?.trim()?.takeIf { it.isNotEmpty() },
            )
        }
    }

    suspend fun listProductsPageForSavings(
        search: String? = null,
        page: Int = 1,
        pageSize: Int = 100,
    ): AppResult<PagedResultOfProductDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.productsApi().productsList(
                isActive = true,
                search = search?.trim()?.takeIf { it.isNotEmpty() },
                page = page.coerceAtLeast(1),
                pageSize = pageSize.coerceIn(1, 200),
            )
        }
    }

    suspend fun listProductsForSavings(
        search: String? = null,
        pageSize: Int = 100,
    ): AppResult<List<com.muhaasib.app.api.generated.models.ProductDto>> = withContext(ioDispatcher) {
        when (val res = listProductsPageForSavings(search = search, page = 1, pageSize = pageSize)) {
            is AppResult.Success -> AppResult.Success(res.value.items.orEmpty())
            is AppResult.Failure -> res
        }
    }

    suspend fun listProductVariants(
        productId: String,
    ): AppResult<List<com.muhaasib.app.api.generated.models.ProductVariantDto>> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.productsApi().productsListVariants(id = productId, isActive = true)
        }
    }
}
