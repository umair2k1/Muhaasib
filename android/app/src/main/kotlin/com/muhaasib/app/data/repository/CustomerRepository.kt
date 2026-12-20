package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.CreateCustomerCommand
import com.muhaasib.app.api.generated.models.CreatedIdResponse
import com.muhaasib.app.api.generated.models.CreditBalanceDto
import com.muhaasib.app.api.generated.models.CustomerDetailDto
import com.muhaasib.app.api.generated.models.CustomerLedgerEntryDto
import com.muhaasib.app.api.generated.models.LogPaymentReminderRequest
import com.muhaasib.app.api.generated.models.OverdueBillsReportDto
import com.muhaasib.app.api.generated.models.PaymentReminderDraftDto
import com.muhaasib.app.api.generated.models.PaymentReminderDto
import com.muhaasib.app.api.generated.models.SaleSummaryDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ApiProblemParser
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.safeApiCall
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.local.CustomerDao
import com.muhaasib.app.data.local.SyncMetadataDao
import com.muhaasib.app.data.local.SyncMetadataEntity
import com.muhaasib.app.di.IoDispatcher
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.withContext
import java.math.BigDecimal
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

data class CustomerCreateResult(
    val created: CreatedIdResponse,
    val refreshError: ApiError? = null,
)

@Singleton
class CustomerRepository @Inject constructor(
    private val apiProvider: MuhaasibApiProvider,
    private val customerDao: CustomerDao,
    private val syncMetadataDao: SyncMetadataDao,
    private val clock: ClockProvider,
    private val cacheCoordinator: SessionCacheCoordinator,
    @IoDispatcher private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
) {
    fun observeCustomers(query: String): Flow<List<CustomerCacheEntity>> =
        customerDao.observeCustomers(query)

    fun observeCustomersSync(): Flow<SyncMetadataEntity?> =
        syncMetadataDao.observeScope(CustomerDao.SCOPE_CUSTOMERS)

    suspend fun syncCustomers(): AppResult<Int> = withContext(ioDispatcher) {
        val (capturedGen, session) = apiProvider.sessionVault.snapshotWithGeneration()
        if (session == null) {
            return@withContext AppResult.Failure(ApiError(code = "unauthenticated", message = "Sign in before syncing customers."))
        }
        val fetchSeq = cacheCoordinator.beginScopeFetch(CustomerDao.SCOPE_CUSTOMERS)
        val now = clock.nowEpochMs()
        val fetched = fetchAllDisjointPages(
            pageSize = PAGE_SIZE,
            fetchPage = { page, pageSize ->
                when (val res = safeApiCall { apiProvider.customersApi().customersGetCustomers(page = page, pageSize = pageSize) }) {
                    is AppResult.Failure -> res
                    is AppResult.Success -> AppResult.Success(OffsetPage(res.value.items.orEmpty(), res.value.totalCount))
                }
            },
            idOf = { it.id },
            map = { dto ->
                val id = dto.id ?: return@fetchAllDisjointPages null
                CustomerCacheEntity(
                    id = id,
                    name = dto.name.orEmpty(),
                    phone = dto.phone,
                    totalPurchases = dto.totalPurchases ?: BigDecimal.ZERO,
                    currentCreditBalance = dto.currentCreditBalance ?: BigDecimal.ZERO,
                    lastSyncedAtEpochMs = now,
                )
            },
        )
        when (fetched) {
            is AppResult.Failure -> fetched
            is AppResult.Success -> {
                val commitResult = cacheCoordinator.commitScopeIfLatest(
                    sessionVault = apiProvider.sessionVault,
                    capturedGeneration = capturedGen,
                    scopeKey = CustomerDao.SCOPE_CUSTOMERS,
                    fetchSequence = fetchSeq,
                ) {
                    customerDao.replaceAllWithSync(fetched.value, now, syncMetadataDao)
                }
                if (commitResult == ScopeCommitResult.SESSION_RETIRED) {
                    AppResult.Failure(ApiError(code = "session_retired", message = "Session changed before customers could be cached."))
                } else {
                    AppResult.Success(fetched.value.size)
                }
            }
        }
    }

    suspend fun createCustomer(
        name: String,
        phone: String?,
        gstin: String?,
    ): AppResult<CustomerCreateResult> = withContext(ioDispatcher) {
        val result = safeApiCall {
            apiProvider.customersApi().customersCreateCustomer(
                CreateCustomerCommand(
                    name = name.trim(),
                    phone = phone?.trim()?.takeIf { it.isNotEmpty() },
                    gstin = gstin?.trim()?.takeIf { it.isNotEmpty() },
                ),
            )
        }
        when (result) {
            is AppResult.Failure -> result
            is AppResult.Success -> {
                val syncRes = try {
                    syncCustomers()
                } catch (c: CancellationException) {
                    throw c
                } catch (t: Throwable) {
                    AppResult.Failure(ApiProblemParser.fromException(t))
                }
                AppResult.Success(
                    CustomerCreateResult(
                        created = result.value,
                        refreshError = (syncRes as? AppResult.Failure)?.error,
                    ),
                )
            }
        }
    }

    suspend fun getCustomerDetail(id: String): AppResult<CustomerDetailDto> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.customersApi().customersGetCustomerById(id) }
    }

    suspend fun getCreditBalance(id: String): AppResult<CreditBalanceDto> = withContext(ioDispatcher) {
        safeApiCall { apiProvider.customersApi().customersGetCreditBalance(id) }
    }

    suspend fun getCustomerLedger(id: String, branchId: String?): AppResult<List<CustomerLedgerEntryDto>> =
        withContext(ioDispatcher) {
            when (val res = safeApiCall { apiProvider.customersApi().customersGetCustomerLedger(id = id, page = 1, pageSize = 50, branchId = branchId) }) {
                is AppResult.Failure -> res
                is AppResult.Success -> AppResult.Success(res.value.items.orEmpty())
            }
        }

    suspend fun getCustomerSales(id: String): AppResult<List<SaleSummaryDto>> = withContext(ioDispatcher) {
        when (val res = safeApiCall { apiProvider.customersApi().customersGetCustomerSales(id = id, page = 1, pageSize = 50) }) {
            is AppResult.Failure -> res
            is AppResult.Success -> AppResult.Success(res.value.items.orEmpty())
        }
    }

    suspend fun getOverdueBills(
        branchId: String? = null,
        includeUpcoming: Boolean = false,
        includeWithoutDueDate: Boolean = false,
        search: String? = null,
        sortBy: String = "daysOverdue",
        sortDirection: String = "desc",
        page: Int = 1,
    ): AppResult<OverdueBillsReportDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.customersApi().customersGetOverdueBills(
                branchId = branchId,
                includeUpcoming = includeUpcoming,
                includeWithoutDueDate = includeWithoutDueDate,
                search = search?.trim()?.takeIf { it.isNotEmpty() },
                sortBy = sortBy,
                sortDirection = sortDirection,
                page = page,
                pageSize = PAGE_SIZE,
            )
        }
    }

    suspend fun getPaymentReminderDraft(
        customerId: String,
        saleId: String? = null,
    ): AppResult<PaymentReminderDraftDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.customersApi().customersGetPaymentReminderDraft(
                id = customerId,
                saleId = saleId,
            )
        }
    }

    suspend fun getCustomerPaymentReminders(
        customerId: String,
        saleId: String? = null,
    ): AppResult<List<PaymentReminderDto>> = withContext(ioDispatcher) {
        when (
            val res = safeApiCall {
                apiProvider.customersApi().customersGetCustomerPaymentReminders(
                    id = customerId,
                    saleId = saleId,
                    page = 1,
                    pageSize = 50,
                )
            }
        ) {
            is AppResult.Failure -> res
            is AppResult.Success -> AppResult.Success(res.value.items.orEmpty())
        }
    }

    suspend fun logPaymentReminder(
        customerId: String,
        channel: String,
        saleId: String? = null,
        notes: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
    ): AppResult<PaymentReminderDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.customersApi().customersLogPaymentReminder(
                id = customerId,
                idempotencyKey = idempotencyKey,
                logPaymentReminderRequest = LogPaymentReminderRequest(
                    channel = channel,
                    saleId = saleId,
                    notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                ),
            )
        }
    }

    companion object {
        private const val PAGE_SIZE = 100
    }
}
