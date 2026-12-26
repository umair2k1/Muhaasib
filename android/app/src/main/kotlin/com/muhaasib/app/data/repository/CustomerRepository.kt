package com.muhaasib.app.data.repository

import com.muhaasib.app.api.generated.models.AllocateAllCustomerPaymentsFifoRequest
import com.muhaasib.app.api.generated.models.AllocateAllCustomerPaymentsFifoResult
import com.muhaasib.app.api.generated.models.AllocateCustomerPaymentFifoRequest
import com.muhaasib.app.api.generated.models.AllocateCustomerPaymentRequest
import com.muhaasib.app.api.generated.models.AllocateCustomerPaymentResult
import com.muhaasib.app.api.generated.models.CreateCustomerCommand
import com.muhaasib.app.api.generated.models.CreateCustomerUdhaariRequest
import com.muhaasib.app.api.generated.models.CreateCustomerUdhaariRequestNewCustomer
import com.muhaasib.app.api.generated.models.CreateCustomerUdhaariResult
import com.muhaasib.app.api.generated.models.CreatedIdResponse
import com.muhaasib.app.api.generated.models.CreditBalanceDto
import com.muhaasib.app.api.generated.models.CustomerBalanceSummaryDto
import com.muhaasib.app.api.generated.models.CustomerDetailDto
import com.muhaasib.app.api.generated.models.CustomerLedgerEntryDto
import com.muhaasib.app.api.generated.models.CustomerPaymentsOverviewDto
import com.muhaasib.app.api.generated.models.CustomerUdhaariDto
import com.muhaasib.app.api.generated.models.CustomerUdhaariReversalDto
import com.muhaasib.app.api.generated.models.LogPaymentReminderRequest
import com.muhaasib.app.api.generated.models.OverdueBillsReportDto
import com.muhaasib.app.api.generated.models.PaymentAllocationLineInput
import com.muhaasib.app.api.generated.models.PaymentReminderDraftDto
import com.muhaasib.app.api.generated.models.PaymentReminderDto
import com.muhaasib.app.api.generated.models.RecordCustomerAccountPaymentRequest
import com.muhaasib.app.api.generated.models.RecordCustomerAccountPaymentResult
import com.muhaasib.app.api.generated.models.ReverseCustomerUdhaariRequest
import com.muhaasib.app.api.generated.models.SaleSummaryDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.ApiProblemParser
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibJson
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
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import java.math.BigDecimal
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

data class DuplicatePhoneMatch(
    val customerId: String,
    val name: String,
    val phone: String?,
    val address: String?,
    val outstandingBalance: BigDecimal,
)

object CustomerUdhaariTypes {
    const val UNITEMIZED_CREDIT = "UnitemizedCredit"
    const val CASH_GIVEN = "CashGiven"
}

object CustomerUdhaariStatuses {
    const val POSTED = "POSTED"
    const val PENDING_APPROVAL = "PENDING_APPROVAL"
}

fun parseDuplicatePhoneMatches(error: ApiError): List<DuplicatePhoneMatch> {
    if (error.code != "duplicate_customer_phone") return emptyList()
    return error.duplicatePhoneMatches.map { m ->
        DuplicatePhoneMatch(
            customerId = m.customerId,
            name = m.name,
            phone = m.phone,
            address = m.address,
            outstandingBalance = m.outstandingBalance.toBigDecimalOrNull() ?: BigDecimal.ZERO,
        )
    }
}

data class PagedCustomerUdhaari(
    val items: List<CustomerUdhaariDto>,
    val totalCount: Int,
    val page: Int,
    val pageSize: Int,
)

data class PagedCustomerSales(
    val items: List<SaleSummaryDto>,
    val totalCount: Int,
    val page: Int,
    val pageSize: Int,
)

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

    suspend fun getCustomerSalesPage(
        id: String,
        page: Int = 1,
        pageSize: Int = 50,
    ): AppResult<PagedCustomerSales> = withContext(ioDispatcher) {
        when (val res = safeApiCall { apiProvider.customersApi().customersGetCustomerSales(id = id, page = page, pageSize = pageSize) }) {
            is AppResult.Failure -> res
            is AppResult.Success -> {
                val items = res.value.items.orEmpty()
                AppResult.Success(
                    PagedCustomerSales(
                        items = items,
                        totalCount = res.value.totalCount ?: items.size,
                        page = res.value.page ?: page,
                        pageSize = res.value.pageSize ?: pageSize,
                    ),
                )
            }
        }
    }

    suspend fun getCustomerSales(id: String): AppResult<List<SaleSummaryDto>> =
        when (val res = getCustomerSalesPage(id = id, page = 1, pageSize = 50)) {
            is AppResult.Failure -> res
            is AppResult.Success -> AppResult.Success(res.value.items)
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
        customerUdhaariId: String? = null,
    ): AppResult<PaymentReminderDraftDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.customersApi().customersGetPaymentReminderDraft(
                id = customerId,
                saleId = saleId,
                customerUdhaariId = customerUdhaariId,
            )
        }
    }

    suspend fun getCustomerPaymentReminders(
        customerId: String,
        saleId: String? = null,
        customerUdhaariId: String? = null,
    ): AppResult<List<PaymentReminderDto>> = withContext(ioDispatcher) {
        when (
            val res = safeApiCall {
                apiProvider.customersApi().customersGetCustomerPaymentReminders(
                    id = customerId,
                    saleId = saleId,
                    customerUdhaariId = customerUdhaariId,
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
        customerUdhaariId: String? = null,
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
                    customerUdhaariId = customerUdhaariId,
                    notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                ),
            )
        }
    }

    suspend fun getBalanceSummary(customerId: String): AppResult<CustomerBalanceSummaryDto> =
        withContext(ioDispatcher) {
            safeApiCall { apiProvider.customersApi().customersGetCustomerBalanceSummary(id = customerId) }
        }

    suspend fun getCustomerUdhaariPage(
        customerId: String,
        branchId: String? = null,
        includeReversed: Boolean = true,
        page: Int = 1,
        pageSize: Int = 50,
    ): AppResult<PagedCustomerUdhaari> = withContext(ioDispatcher) {
        when (
            val res = safeApiCall {
                apiProvider.customersApi().customersGetCustomerUdhaariList(
                    id = customerId,
                    branchId = branchId,
                    includeReversed = includeReversed,
                    page = page,
                    pageSize = pageSize,
                )
            }
        ) {
            is AppResult.Failure -> res
            is AppResult.Success -> {
                val items = res.value.items.orEmpty()
                AppResult.Success(
                    PagedCustomerUdhaari(
                        items = items,
                        totalCount = res.value.totalCount ?: items.size,
                        page = res.value.page ?: page,
                        pageSize = res.value.pageSize ?: pageSize,
                    ),
                )
            }
        }
    }

    suspend fun getCustomerUdhaariList(
        customerId: String,
        branchId: String? = null,
        includeReversed: Boolean = true,
        page: Int = 1,
        pageSize: Int = 50,
    ): AppResult<List<CustomerUdhaariDto>> =
        when (val res = getCustomerUdhaariPage(customerId, branchId, includeReversed, page, pageSize)) {
            is AppResult.Failure -> res
            is AppResult.Success -> AppResult.Success(res.value.items)
        }

    suspend fun getCustomerUdhaariById(udhaariId: String): AppResult<CustomerUdhaariDto> =
        withContext(ioDispatcher) {
            safeApiCall { apiProvider.customersApi().customersGetCustomerUdhaariById(udhaariId = udhaariId) }
        }

    suspend fun createUdhaari(
        request: CreateCustomerUdhaariRequest,
        idempotencyKey: UUID = UUID.randomUUID(),
        headerBranchId: String? = null,
        pinBranchHeader: Boolean = false,
    ): AppResult<CreateCustomerUdhaariResult> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.customersApi(
                branchId = headerBranchId,
                pinBranchHeader = pinBranchHeader,
            ).customersCreateCustomerUdhaari(
                idempotencyKey = idempotencyKey,
                createCustomerUdhaariRequest = request,
            )
        }
    }

    suspend fun reverseUdhaari(
        udhaariId: String,
        reason: String,
        idempotencyKey: UUID = UUID.randomUUID(),
    ): AppResult<CustomerUdhaariReversalDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.customersApi().customersReverseCustomerUdhaari(
                udhaariId = udhaariId,
                idempotencyKey = idempotencyKey,
                reverseCustomerUdhaariRequest = ReverseCustomerUdhaariRequest(reason = reason.trim()),
            )
        }
    }

    suspend fun getCustomerAccountPayments(
        customerId: String,
        branchId: String? = null,
        unallocatedOnly: Boolean = false,
        page: Int = 1,
        pageSize: Int = 50,
    ): AppResult<CustomerPaymentsOverviewDto> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.customersApi().customersGetCustomerAccountPayments(
                id = customerId,
                branchId = branchId,
                unallocatedOnly = unallocatedOnly,
                page = page,
                pageSize = pageSize,
            )
        }
    }

    suspend fun recordCustomerAccountPayment(
        customerId: String,
        amount: BigDecimal,
        paymentMode: String,
        branchId: String? = null,
        reference: String? = null,
        notes: String? = null,
        allocations: List<PaymentAllocationLineInput>? = null,
        autoAllocateFifo: Boolean = false,
        idempotencyKey: UUID = UUID.randomUUID(),
    ): AppResult<RecordCustomerAccountPaymentResult> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.customersApi().customersRecordCustomerAccountPayment(
                id = customerId,
                idempotencyKey = idempotencyKey,
                recordCustomerAccountPaymentRequest = RecordCustomerAccountPaymentRequest(
                    amount = amount,
                    paymentMode = paymentMode,
                    branchId = branchId,
                    reference = reference?.trim()?.takeIf { it.isNotEmpty() },
                    notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                    allocations = allocations,
                    autoAllocateFifo = autoAllocateFifo,
                ),
            )
        }
    }

    suspend fun allocateCustomerPayment(
        customerId: String,
        paymentId: String,
        allocations: List<PaymentAllocationLineInput>,
        notes: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
    ): AppResult<AllocateCustomerPaymentResult> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.customersApi().customersAllocateCustomerPayment(
                id = customerId,
                paymentId = paymentId,
                idempotencyKey = idempotencyKey,
                allocateCustomerPaymentRequest = AllocateCustomerPaymentRequest(
                    allocations = allocations,
                    notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                ),
            )
        }
    }

    suspend fun allocateCustomerPaymentFifo(
        customerId: String,
        paymentId: String,
        branchId: String? = null,
        notes: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        headerBranchId: String? = null,
        pinBranchHeader: Boolean = false,
    ): AppResult<AllocateCustomerPaymentResult> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.customersApi(
                branchId = headerBranchId,
                pinBranchHeader = pinBranchHeader,
            ).customersAllocateCustomerPaymentFifo(
                id = customerId,
                paymentId = paymentId,
                idempotencyKey = idempotencyKey,
                allocateCustomerPaymentFifoRequest = AllocateCustomerPaymentFifoRequest(
                    branchId = branchId,
                    notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                ),
            )
        }
    }

    suspend fun allocateAllCustomerPaymentsFifo(
        customerId: String,
        sourceBranchId: String? = null,
        targetBranchId: String? = null,
        notes: String? = null,
        idempotencyKey: UUID = UUID.randomUUID(),
        headerBranchId: String? = null,
        pinBranchHeader: Boolean = false,
    ): AppResult<AllocateAllCustomerPaymentsFifoResult> = withContext(ioDispatcher) {
        safeApiCall {
            apiProvider.customersApi(
                branchId = headerBranchId,
                pinBranchHeader = pinBranchHeader,
            ).customersAllocateAllCustomerPaymentsFifo(
                id = customerId,
                idempotencyKey = idempotencyKey,
                allocateAllCustomerPaymentsFifoRequest = AllocateAllCustomerPaymentsFifoRequest(
                    sourceBranchId = sourceBranchId,
                    targetBranchId = targetBranchId,
                    notes = notes?.trim()?.takeIf { it.isNotEmpty() },
                ),
            )
        }
    }

    companion object {
        private const val PAGE_SIZE = 100
    }
}
