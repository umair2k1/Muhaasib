package com.muhaasib.app.ui.pos

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.CheckoutResult
import com.muhaasib.app.api.generated.models.PosSearchResultDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.local.InventoryCacheEntity
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CartItemInput
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.PaymentInput
import com.muhaasib.app.data.repository.PosAndSalesRepository
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.flatMapLatest
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import java.math.BigDecimal
import java.math.RoundingMode
import java.util.UUID
import javax.inject.Inject

data class PosCartLine(
    val productId: String,
    val name: String,
    val unitPrice: BigDecimal,
    val gstRate: BigDecimal,
    val qty: Int,
    val cachedStockQty: Int,
) {
    val lineTotal: BigDecimal
        get() = unitPrice.multiply(BigDecimal(qty)).setScale(2, RoundingMode.HALF_UP)
}

data class PosUiState(
    val activeBranch: BranchEntity? = null,
    val isOnline: Boolean = true,
    val isSyncing: Boolean = false,
    val isSubmittingCheckout: Boolean = false,
    val searchQuery: String = "",
    val cachedCatalogue: List<InventoryCacheEntity> = emptyList(),
    val liveSearchResults: List<PosSearchResultDto> = emptyList(),
    val catalogueLastSyncedMs: Long? = null,
    val cart: List<PosCartLine> = emptyList(),
    val selectedCustomer: CustomerCacheEntity? = null,
    val customers: List<CustomerCacheEntity> = emptyList(),
    val invoiceDiscountText: String = "0",
    val paymentMode: String = "Cash",
    val amountPaidText: String = "",
    val receipt: CheckoutResult? = null,
    val error: ApiError? = null,
) {
    val subtotal: BigDecimal
        get() = cart.fold(BigDecimal.ZERO) { acc, line -> acc.add(line.lineTotal) }
            .setScale(2, RoundingMode.HALF_UP)

    val discount: BigDecimal
        get() = invoiceDiscountText.trim().toBigDecimalOrNull()?.max(BigDecimal.ZERO) ?: BigDecimal.ZERO

    val estimatedNetTotal: BigDecimal
        get() = subtotal.subtract(discount).max(BigDecimal.ZERO).setScale(2, RoundingMode.HALF_UP)
}

@OptIn(ExperimentalCoroutinesApi::class)
@HiltViewModel
class PosViewModel @Inject constructor(
    private val authRepository: AuthRepository,
    private val catalogueRepository: CatalogueAndInventoryRepository,
    private val customerRepository: CustomerRepository,
    private val posAndSalesRepository: PosAndSalesRepository,
    private val clock: ClockProvider,
    networkMonitor: NetworkMonitor,
) : ViewModel() {

    private val searchQuery = MutableStateFlow("")
    private val mutableState = MutableStateFlow(MutablePosData())
    private var pendingCheckoutOperationId: String = UUID.randomUUID().toString()

    private data class MutablePosData(
        val isSyncing: Boolean = false,
        val isSubmittingCheckout: Boolean = false,
        val liveSearchResults: List<PosSearchResultDto> = emptyList(),
        val cart: List<PosCartLine> = emptyList(),
        val selectedCustomer: CustomerCacheEntity? = null,
        val invoiceDiscountText: String = "0",
        val paymentMode: String = "Cash",
        val amountPaidText: String = "",
        val receipt: CheckoutResult? = null,
        val error: ApiError? = null,
    )

    private val branchSessionFlow = combine(
        authRepository.session,
        authRepository.observeBranches(),
    ) { session, branches ->
        branches.firstOrNull { it.id == session?.activeBranchId }
            ?: branches.firstOrNull { it.maintainsCashBalance && it.isActive }
            ?: branches.firstOrNull()
    }

    private val cachedCatalogueFlow = combine(branchSessionFlow, searchQuery) { branch, q ->
        branch to q
    }.flatMapLatest { (branch, q) ->
        if (branch == null) flowOf(emptyList())
        else catalogueRepository.observeBranchInventory(branch.id, category = null, query = q)
    }

    private val syncMetaFlow = branchSessionFlow.flatMapLatest { branch ->
        if (branch == null) flowOf(null)
        else catalogueRepository.observeInventorySync(branch.id)
    }

    private val customersFlow = customerRepository.observeCustomers("")

    val uiState: StateFlow<PosUiState> = combine(
        branchSessionFlow,
        networkMonitor.isOnline,
        searchQuery,
        cachedCatalogueFlow,
        syncMetaFlow,
        customersFlow,
        mutableState,
    ) { values ->
        @Suppress("UNCHECKED_CAST")
        val branch = values[0] as BranchEntity?
        val isOnline = values[1] as Boolean
        val query = values[2] as String
        @Suppress("UNCHECKED_CAST")
        val catalogue = values[3] as List<InventoryCacheEntity>
        val syncMeta = values[4] as com.muhaasib.app.data.local.SyncMetadataEntity?
        @Suppress("UNCHECKED_CAST")
        val customers = values[5] as List<CustomerCacheEntity>
        val local = values[6] as MutablePosData

        PosUiState(
            activeBranch = branch,
            isOnline = isOnline,
            isSyncing = local.isSyncing,
            isSubmittingCheckout = local.isSubmittingCheckout,
            searchQuery = query,
            cachedCatalogue = catalogue,
            liveSearchResults = local.liveSearchResults,
            catalogueLastSyncedMs = syncMeta?.lastSyncedAtEpochMs,
            cart = local.cart,
            selectedCustomer = local.selectedCustomer,
            customers = customers,
            invoiceDiscountText = local.invoiceDiscountText,
            paymentMode = local.paymentMode,
            amountPaidText = local.amountPaidText,
            receipt = local.receipt,
            error = local.error,
        )
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), PosUiState())

    init {
        viewModelScope.launch {
            branchSessionFlow.collect { branch ->
                if (branch != null) {
                    syncCatalogueAndCustomers(branch.id)
                }
            }
        }
    }

    fun onSearchQueryChanged(query: String) {
        searchQuery.value = query
        if (query.isBlank()) {
            mutableState.update { it.copy(liveSearchResults = emptyList()) }
        }
    }

    fun syncCatalogue() {
        val branchId = uiState.value.activeBranch?.id ?: return
        viewModelScope.launch {
            syncCatalogueAndCustomers(branchId)
        }
    }

    private suspend fun syncCatalogueAndCustomers(branchId: String) {
        mutableState.update { it.copy(isSyncing = true, error = null) }
        val invRes = catalogueRepository.syncBranchInventory(branchId)
        catalogueRepository.syncProducts()
        customerRepository.syncCustomers()
        mutableState.update {
            it.copy(
                isSyncing = false,
                error = (invRes as? AppResult.Failure)?.error,
            )
        }
    }

    fun runLiveServerSearch() {
        val q = searchQuery.value.trim()
        if (q.isEmpty()) return
        viewModelScope.launch {
            mutableState.update { it.copy(isSyncing = true, error = null) }
            when (val res = catalogueRepository.searchLivePos(q)) {
                is AppResult.Success -> mutableState.update {
                    it.copy(isSyncing = false, liveSearchResults = res.value)
                }
                is AppResult.Failure -> mutableState.update {
                    it.copy(isSyncing = false, error = res.error)
                }
            }
        }
    }

    fun addCachedItemToCart(item: InventoryCacheEntity) {
        addToCart(
            productId = item.productId,
            name = item.productName,
            price = item.effectiveSellPrice,
            gstRate = item.gstRate,
            stockQty = item.stockQty,
        )
    }

    fun addLiveItemToCart(item: PosSearchResultDto) {
        val id = item.productId ?: return
        addToCart(
            productId = id,
            name = item.name.orEmpty(),
            price = item.sellPrice ?: BigDecimal.ZERO,
            gstRate = item.gstRate ?: BigDecimal.ZERO,
            stockQty = item.stockQty ?: 0,
        )
    }

    private fun addToCart(
        productId: String,
        name: String,
        price: BigDecimal,
        gstRate: BigDecimal,
        stockQty: Int,
    ) {
        pendingCheckoutOperationId = UUID.randomUUID().toString()
        mutableState.update { current ->
            val existing = current.cart.firstOrNull { it.productId == productId }
            val nextCart = if (existing != null) {
                current.cart.map { line ->
                    if (line.productId == productId) line.copy(qty = line.qty + 1) else line
                }
            } else {
                current.cart + PosCartLine(
                    productId = productId,
                    name = name,
                    unitPrice = price,
                    gstRate = gstRate,
                    qty = 1,
                    cachedStockQty = stockQty,
                )
            }
            current.copy(cart = nextCart, error = null)
        }
    }

    fun updateLineQty(productId: String, delta: Int) {
        pendingCheckoutOperationId = UUID.randomUUID().toString()
        mutableState.update { current ->
            val nextCart = current.cart.mapNotNull { line ->
                if (line.productId != productId) return@mapNotNull line
                val nextQty = line.qty + delta
                if (nextQty <= 0) null else line.copy(qty = nextQty)
            }
            current.copy(cart = nextCart)
        }
    }

    fun selectCustomer(customer: CustomerCacheEntity?) {
        pendingCheckoutOperationId = UUID.randomUUID().toString()
        mutableState.update { it.copy(selectedCustomer = customer) }
    }

    fun createQuickCustomer(name: String, phone: String?) {
        if (name.isBlank()) return
        viewModelScope.launch {
            mutableState.update { it.copy(isSyncing = true, error = null) }
            when (val res = customerRepository.createCustomer(name, phone, gstin = null)) {
                is AppResult.Success -> {
                    val createdId = res.value.id
                    val matched = uiState.value.customers.firstOrNull { it.id == createdId }
                        ?: CustomerCacheEntity(
                            id = createdId ?: "",
                            name = name.trim(),
                            phone = phone?.trim(),
                            totalPurchases = BigDecimal.ZERO,
                            currentCreditBalance = BigDecimal.ZERO,
                            lastSyncedAtEpochMs = clock.nowEpochMs(),
                        )
                    mutableState.update {
                        it.copy(isSyncing = false, selectedCustomer = matched)
                    }
                }
                is AppResult.Failure -> {
                    mutableState.update { it.copy(isSyncing = false, error = res.error) }
                }
            }
        }
    }

    fun onDiscountChanged(value: String) {
        pendingCheckoutOperationId = UUID.randomUUID().toString()
        mutableState.update { it.copy(invoiceDiscountText = value) }
    }

    fun onPaymentModeSelected(mode: String) {
        pendingCheckoutOperationId = UUID.randomUUID().toString()
        mutableState.update { it.copy(paymentMode = mode) }
    }

    fun onAmountPaidChanged(value: String) {
        pendingCheckoutOperationId = UUID.randomUUID().toString()
        mutableState.update { it.copy(amountPaidText = value) }
    }

    fun submitOnlineCheckout() {
        val snapshot = uiState.value
        val branch = snapshot.activeBranch
        if (branch == null) {
            mutableState.update {
                it.copy(error = ApiError(code = "branch_context_required", message = "Select an active shop before billing."))
            }
            return
        }
        if (!branch.maintainsCashBalance) {
            mutableState.update {
                it.copy(
                    error = ApiError(
                        code = "non_shop_location_not_allowed",
                        message = "Location '${branch.name}' does not support POS checkout. Switch to a Shop.",
                    ),
                )
            }
            return
        }
        if (snapshot.cart.isEmpty()) return

        val discount = snapshot.discount
        val netEstimate = snapshot.estimatedNetTotal
        val paidAmount = if (snapshot.paymentMode == "Credit") {
            BigDecimal.ZERO
        } else {
            snapshot.amountPaidText.trim().takeIf { it.isNotEmpty() }?.toBigDecimalOrNull() ?: netEstimate
        }

        val payments = buildList {
            if (paidAmount > BigDecimal.ZERO && snapshot.paymentMode != "Credit") {
                add(PaymentInput(paymentMode = snapshot.paymentMode, amount = paidAmount))
            }
            val remaining = netEstimate.subtract(paidAmount)
            if (snapshot.paymentMode == "Credit" || remaining > BigDecimal.ZERO) {
                val creditAmount = if (snapshot.paymentMode == "Credit") netEstimate else remaining
                if (creditAmount > BigDecimal.ZERO) {
                    add(PaymentInput(paymentMode = "Credit", amount = creditAmount))
                }
            }
        }

        viewModelScope.launch {
            mutableState.update { it.copy(isSubmittingCheckout = true, error = null) }
            val result = posAndSalesRepository.checkoutOnline(
                idempotencyKey = pendingCheckoutOperationId,
                lines = snapshot.cart.map {
                    CartItemInput(productId = it.productId, qty = it.qty)
                },
                customerId = snapshot.selectedCustomer?.id,
                walkInCustomerName = if (snapshot.selectedCustomer == null) "Walk-in Customer" else null,
                invoiceDiscount = discount,
                payments = payments,
                description = null,
            )
            when (result) {
                is AppResult.Success -> {
                    pendingCheckoutOperationId = UUID.randomUUID().toString()
                    mutableState.update {
                        it.copy(
                            isSubmittingCheckout = false,
                            cart = emptyList(),
                            invoiceDiscountText = "0",
                            amountPaidText = "",
                            receipt = result.value,
                            error = null,
                        )
                    }
                    catalogueRepository.syncBranchInventory(branch.id)
                    posAndSalesRepository.syncSalesForBranch(branch.id)
                    if (snapshot.selectedCustomer != null) {
                        customerRepository.syncCustomers()
                    }
                }
                is AppResult.Failure -> {
                    // Keep pendingCheckoutOperationId stable so user retry is idempotent.
                    mutableState.update { it.copy(isSubmittingCheckout = false, error = result.error) }
                }
            }
        }
    }

    fun dismissReceipt() {
        mutableState.update { it.copy(receipt = null) }
    }

    fun dismissError() {
        mutableState.update { it.copy(error = null) }
    }
}
