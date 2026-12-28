package com.muhaasib.app.ui.pos

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.muhaasib.app.api.generated.models.CheckoutResult
import com.muhaasib.app.api.generated.models.PosBarcodeLookupDto
import com.muhaasib.app.api.generated.models.PosSearchResultDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.NetworkMonitor
import com.muhaasib.app.core.printing.PrintableReceipt
import com.muhaasib.app.core.printing.PrintableReceiptLine
import com.muhaasib.app.core.printing.PrintableReceiptPayment
import com.muhaasib.app.core.update.ActiveWriteCoordinator
import com.muhaasib.app.core.uom.EffectiveUom
import com.muhaasib.app.core.uom.ParsedQuantityResult
import com.muhaasib.app.core.uom.QuantityUtils
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.local.InventoryCacheEntity
import com.muhaasib.app.data.local.PaymentVerificationStatuses
import com.muhaasib.app.data.offline.OfflineCheckoutLinePayload
import com.muhaasib.app.data.offline.OfflineEnqueueOutcome
import com.muhaasib.app.data.offline.OfflinePaymentLinePayload
import com.muhaasib.app.data.offline.OfflineSyncScheduler
import com.muhaasib.app.data.offline.OutboxRepository
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.BarcodeRepository
import com.muhaasib.app.data.repository.CartItemInput
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.PaymentInput
import com.muhaasib.app.data.repository.PosAndSalesRepository
import com.muhaasib.app.ui.components.parseBoundedNonNegativeMoney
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
import java.util.Locale
import java.util.UUID
import javax.inject.Inject

enum class DiscountInputMode {
    AMOUNT,
    PERCENT,
}

data class PosCartLine(
    val productId: String,
    val name: String,
    val unitPrice: BigDecimal,
    val gstRate: BigDecimal,
    val qty: BigDecimal,
    val cachedStockQty: BigDecimal,
    val productVariantId: String? = null,
    val variantName: String? = null,
    val uom: EffectiveUom = EffectiveUom(),
    val enteredQty: BigDecimal = qty,
    val selectedUnit: String = uom.baseUnit,
    val mrp: BigDecimal? = null,
    val exchangePrice: BigDecimal? = null,
    val useExchangePrice: Boolean = false,
    val discountMode: DiscountInputMode = DiscountInputMode.AMOUNT,
    val discountText: String = "",
    val hsnCode: String? = null,
) {
    val lineKey: String
        get() = if (productVariantId.isNullOrBlank()) productId else "$productId:$productVariantId"

    val displayName: String
        get() = if (variantName.isNullOrBlank() || variantName.equals("Default", ignoreCase = true)) {
            name
        } else {
            "$name ($variantName)"
        }

    val activeUnitPrice: BigDecimal
        get() = if (useExchangePrice && exchangePrice != null) exchangePrice else unitPrice

    val priceTier: String?
        get() = if (useExchangePrice && exchangePrice != null) "Exchange" else null

    val lineGross: BigDecimal
        get() = QuantityUtils.calculateLineTotal(qty, activeUnitPrice)

    val lineDiscountAmount: BigDecimal
        get() {
            val raw = discountText.trim()
            if (raw.isEmpty()) return BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP)
            val parsed = parseBoundedNonNegativeMoney(raw) ?: return BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP)
            return when (discountMode) {
                DiscountInputMode.AMOUNT -> parsed.min(lineGross).setScale(2, RoundingMode.HALF_UP)
                DiscountInputMode.PERCENT -> {
                    val pct = parsed.min(BigDecimal(100))
                    lineGross.multiply(pct)
                        .divide(BigDecimal(100), 2, RoundingMode.HALF_UP)
                }
            }
        }

    val effectiveDiscountPercent: BigDecimal?
        get() {
            if (discountMode != DiscountInputMode.PERCENT) return null
            val parsed = parseBoundedNonNegativeMoney(discountText.trim()) ?: return null
            return if (parsed > BigDecimal.ZERO) parsed else null
        }

    val effectiveDiscountAmount: BigDecimal?
        get() {
            if (discountMode != DiscountInputMode.AMOUNT) return null
            val parsed = parseBoundedNonNegativeMoney(discountText.trim()) ?: return null
            return if (parsed > BigDecimal.ZERO) parsed else null
        }

    val lineTotal: BigDecimal
        get() = lineGross.subtract(lineDiscountAmount).max(BigDecimal.ZERO).setScale(2, RoundingMode.HALF_UP)

    val formattedEnteredQty: String
        get() = QuantityUtils.format(enteredQty, selectedUnit)

    val formattedBaseQty: String
        get() = QuantityUtils.format(qty, uom.baseUnit)
}

data class OfflineQueuedReceiptInfo(
    val operationId: String,
    val localInvoiceNumber: String,
    val grandTotal: BigDecimal,
    val amountPaid: BigDecimal,
    val balance: BigDecimal,
    val paymentVerificationStatus: String,
    val warningMessage: String? = null,
    val printableReceipt: PrintableReceipt? = null,
)

data class QueueLimitPromptState(
    val reason: String,
    val breachedDimensions: List<String>,
    val pendingValue: BigDecimal,
    val pendingCount: Int,
)

data class PosUiState(
    val activeBranch: BranchEntity? = null,
    val isOnline: Boolean = true,
    val isSyncing: Boolean = false,
    val isCreatingCustomer: Boolean = false,
    val isSubmittingCheckout: Boolean = false,
    val searchQuery: String = "",
    val cachedCatalogue: List<InventoryCacheEntity> = emptyList(),
    val liveSearchResults: List<PosSearchResultDto> = emptyList(),
    val catalogueLastSyncedMs: Long? = null,
    val cart: List<PosCartLine> = emptyList(),
    val selectedCustomer: CustomerCacheEntity? = null,
    val customers: List<CustomerCacheEntity> = emptyList(),
    val invoiceDiscountText: String = "0",
    val invoiceDiscountMode: DiscountInputMode = DiscountInputMode.AMOUNT,
    val paymentMode: String = "Cash",
    val amountPaidText: String = "",
    val paymentReferenceText: String = "",
    val maskedPayerDetailsText: String = "",
    val dueDateText: String = "",
    val receipt: CheckoutResult? = null,
    val offlineReceiptInfo: OfflineQueuedReceiptInfo? = null,
    val queueLimitPrompt: QueueLimitPromptState? = null,
    val queueWarningMessage: String? = null,
    val pendingBarcodeMatches: List<PosBarcodeLookupDto> = emptyList(),
    val error: ApiError? = null,
) {
    val subtotal: BigDecimal
        get() = cart.fold(BigDecimal.ZERO) { acc, line -> acc.add(line.lineTotal) }
            .setScale(2, RoundingMode.HALF_UP)

    val discount: BigDecimal
        get() {
            val raw = parseBoundedNonNegativeMoney(invoiceDiscountText) ?: return BigDecimal.ZERO
            return when (invoiceDiscountMode) {
                DiscountInputMode.AMOUNT -> raw.min(subtotal).setScale(2, RoundingMode.HALF_UP)
                DiscountInputMode.PERCENT -> {
                    val pct = raw.min(BigDecimal(100))
                    subtotal.multiply(pct)
                        .divide(BigDecimal(100), 2, RoundingMode.HALF_UP)
                }
            }
        }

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
    private val networkMonitor: NetworkMonitor,
    private val outboxRepository: OutboxRepository,
    private val offlineSyncScheduler: OfflineSyncScheduler,
    private val barcodeRepository: BarcodeRepository,
    private val activeWriteCoordinator: ActiveWriteCoordinator = ActiveWriteCoordinator(),
) : ViewModel() {

    private val searchQuery = MutableStateFlow("")
    private val mutableState = MutableStateFlow(MutablePosData())
    private var pendingCheckoutOperationId: String = UUID.randomUUID().toString()
    private var pendingCheckoutFingerprint: CheckoutPayloadFingerprint? = null
    private var cartSessionEpoch: Long = 0L
    private var lastObservedBranchId: String? = null

    private data class CheckoutPayloadFingerprint(
        val branchId: String,
        val lines: List<CartItemInput>,
        val customerId: String?,
        val walkInCustomerName: String?,
        val discount: BigDecimal,
        val discountPercent: BigDecimal?,
        val payments: List<Pair<String, BigDecimal>>,
        val dueDate: String?,
    )

    private data class MutablePosData(
        val isSyncing: Boolean = false,
        val isCreatingCustomer: Boolean = false,
        val isSubmittingCheckout: Boolean = false,
        val liveSearchResults: List<PosSearchResultDto> = emptyList(),
        val cart: List<PosCartLine> = emptyList(),
        val selectedCustomer: CustomerCacheEntity? = null,
        val invoiceDiscountText: String = "0",
        val invoiceDiscountMode: DiscountInputMode = DiscountInputMode.AMOUNT,
        val paymentMode: String = "Cash",
        val amountPaidText: String = "",
        val paymentReferenceText: String = "",
        val maskedPayerDetailsText: String = "",
        val dueDateText: String = "",
        val receipt: CheckoutResult? = null,
        val offlineReceiptInfo: OfflineQueuedReceiptInfo? = null,
        val queueLimitPrompt: QueueLimitPromptState? = null,
        val pendingBarcodeMatches: List<PosBarcodeLookupDto> = emptyList(),
        val error: ApiError? = null,
    )

    private val branchSessionFlow = combine(
        authRepository.session,
        authRepository.observeBranches(),
    ) { session, branches ->
        AuthRepository.resolveDisplayedActiveBranch(session, branches)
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

    private val globalSyncStatusFlow = branchSessionFlow.flatMapLatest { branch ->
        outboxRepository.observeGlobalSyncStatus(branch?.id)
    }

    val uiState: StateFlow<PosUiState> = combine(
        branchSessionFlow,
        networkMonitor.isOnline,
        searchQuery,
        cachedCatalogueFlow,
        syncMetaFlow,
        customersFlow,
        globalSyncStatusFlow,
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
        val syncStatus = values[6] as com.muhaasib.app.data.offline.GlobalSyncStatus
        val local = values[7] as MutablePosData

        PosUiState(
            activeBranch = branch,
            isOnline = isOnline,
            isSyncing = local.isSyncing,
            isCreatingCustomer = local.isCreatingCustomer,
            isSubmittingCheckout = local.isSubmittingCheckout,
            searchQuery = query,
            cachedCatalogue = catalogue,
            liveSearchResults = local.liveSearchResults,
            catalogueLastSyncedMs = syncMeta?.lastSyncedAtEpochMs,
            cart = local.cart,
            selectedCustomer = local.selectedCustomer,
            customers = customers,
            invoiceDiscountText = local.invoiceDiscountText,
            invoiceDiscountMode = local.invoiceDiscountMode,
            paymentMode = local.paymentMode,
            amountPaidText = local.amountPaidText,
            paymentReferenceText = local.paymentReferenceText,
            maskedPayerDetailsText = local.maskedPayerDetailsText,
            dueDateText = local.dueDateText,
            receipt = local.receipt,
            offlineReceiptInfo = local.offlineReceiptInfo,
            queueLimitPrompt = local.queueLimitPrompt,
            queueWarningMessage = syncStatus.warningMessage,
            pendingBarcodeMatches = local.pendingBarcodeMatches,
            error = local.error,
        )
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), PosUiState())

    init {
        viewModelScope.launch {
            branchSessionFlow.collect { branch ->
                val nextBranchId = branch?.id
                val prevBranchId = lastObservedBranchId
                if (prevBranchId != null && nextBranchId != prevBranchId) {
                    cartSessionEpoch += 1L
                    pendingCheckoutFingerprint = null
                    pendingCheckoutOperationId = UUID.randomUUID().toString()
                    searchQuery.value = ""
                    mutableState.update {
                        MutablePosData(paymentMode = it.paymentMode)
                    }
                }
                lastObservedBranchId = nextBranchId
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
        val syncEpoch = cartSessionEpoch
        mutableState.update { it.copy(isSyncing = true, error = null) }
        val invRes = catalogueRepository.syncBranchInventory(branchId)
        catalogueRepository.syncProducts()
        barcodeRepository.syncAllBarcodes(branchId)
        customerRepository.syncCustomers()
        if (cartSessionEpoch != syncEpoch) return
        mutableState.update {
            it.copy(
                isSyncing = false,
                error = (invRes as? AppResult.Failure)?.error,
            )
        }
    }

    fun onBarcodeScanned(rawCode: String) {
        val code = rawCode.trim()
        if (code.isEmpty()) return
        val branchId = uiState.value.activeBranch?.id
        val capturedEpoch = cartSessionEpoch
        viewModelScope.launch {
            when (val res = barcodeRepository.resolveBarcode(code, branchId, networkMonitor.isOnline.value)) {
                is AppResult.Failure -> {
                    if (cartSessionEpoch != capturedEpoch) return@launch
                    mutableState.update { it.copy(error = res.error) }
                }
                is AppResult.Success -> {
                    if (cartSessionEpoch != capturedEpoch) return@launch
                    val matches = res.value
                    when {
                        matches.isEmpty() -> {
                            mutableState.update {
                                it.copy(
                                    error = ApiError(
                                        code = "barcode_not_found",
                                        message = "No active product variant found for barcode '$code'.",
                                    ),
                                )
                            }
                        }
                        matches.size == 1 -> {
                            val match = matches[0]
                            val uom = match.productId?.let { pid ->
                                barcodeRepository.resolveEffectiveUom(pid, branchId, match.productVariantId)
                            } ?: EffectiveUom()
                            if (cartSessionEpoch != capturedEpoch) return@launch
                            addBarcodeMatchWithUom(match, uom)
                            onSearchQueryChanged("")
                        }
                        else -> {
                            mutableState.update {
                                it.copy(pendingBarcodeMatches = matches, error = null)
                            }
                        }
                    }
                }
            }
        }
    }

    fun addBarcodeMatchToCart(match: PosBarcodeLookupDto) {
        val productId = match.productId ?: return
        val branchId = uiState.value.activeBranch?.id
        val capturedEpoch = cartSessionEpoch
        viewModelScope.launch {
            val uom = barcodeRepository.resolveEffectiveUom(productId, branchId, match.productVariantId)
            if (cartSessionEpoch != capturedEpoch) return@launch
            addBarcodeMatchWithUom(match, uom)
        }
    }

    private fun addBarcodeMatchWithUom(match: PosBarcodeLookupDto, uom: EffectiveUom) {
        val productId = match.productId ?: return
        addToCart(
            productId = productId,
            name = match.productName.orEmpty(),
            price = match.sellPrice ?: BigDecimal.ZERO,
            gstRate = match.gstRate ?: BigDecimal.ZERO,
            stockQty = match.stockQty ?: BigDecimal.ZERO,
            productVariantId = match.productVariantId,
            variantName = match.variantName,
            uom = uom,
            mrp = match.mrp,
            exchangePrice = match.exchangePrice,
            hsnCode = match.hsnCode,
        )
        mutableState.update { it.copy(pendingBarcodeMatches = emptyList()) }
    }

    fun dismissBarcodeMatches() {
        mutableState.update { it.copy(pendingBarcodeMatches = emptyList()) }
    }

    fun runLiveServerSearch() {
        if (uiState.value.activeBranch == null) {
            mutableState.update {
                it.copy(error = ApiError(code = "branch_context_required", message = "Select an active shop before searching."))
            }
            return
        }
        val q = searchQuery.value.trim()
        if (q.isEmpty()) return
        val capturedEpoch = cartSessionEpoch
        viewModelScope.launch {
            mutableState.update { it.copy(isSyncing = true, error = null) }
            val res = catalogueRepository.searchLivePos(q)
            if (cartSessionEpoch != capturedEpoch) return@launch
            when (res) {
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
            uom = EffectiveUom(
                baseUnit = item.unitOfMeasure,
                allowDecimalQty = item.allowDecimalQty,
                secondaryUnit = item.secondaryUnitOfMeasure,
                secondaryToBaseFactor = item.secondaryToBaseFactor,
            ),
            mrp = item.mrp,
            exchangePrice = item.exchangePrice,
            hsnCode = item.hsnCode,
        )
    }

    fun addLiveItemToCart(item: PosSearchResultDto) {
        val id = item.productId ?: return
        addToCart(
            productId = id,
            name = item.name.orEmpty(),
            price = item.sellPrice ?: BigDecimal.ZERO,
            gstRate = item.gstRate ?: BigDecimal.ZERO,
            stockQty = item.stockQty ?: BigDecimal.ZERO,
            uom = EffectiveUom(
                baseUnit = item.unitOfMeasure ?: QuantityUtils.DEFAULT_UNIT,
                allowDecimalQty = item.allowDecimalQty ?: false,
                secondaryUnit = item.secondaryUnitOfMeasure,
                secondaryToBaseFactor = item.secondaryToBaseFactor,
            ),
            mrp = item.mrp,
            exchangePrice = item.exchangePrice,
            hsnCode = item.hsnCode,
        )
    }

    private fun addToCart(
        productId: String,
        name: String,
        price: BigDecimal,
        gstRate: BigDecimal,
        stockQty: BigDecimal,
        productVariantId: String? = null,
        variantName: String? = null,
        uom: EffectiveUom = EffectiveUom(),
        mrp: BigDecimal? = null,
        exchangePrice: BigDecimal? = null,
        hsnCode: String? = null,
    ) {
        if (mutableState.value.isSubmittingCheckout) return
        val targetKey = if (productVariantId.isNullOrBlank()) productId else "$productId:$productVariantId"
        mutableState.update { current ->
            if (current.isSubmittingCheckout) return@update current
            val existing = current.cart.firstOrNull { it.lineKey == targetKey }
            val nextCart = if (existing != null) {
                val nextEntered = existing.enteredQty.add(BigDecimal.ONE)
                val converted = QuantityUtils.parseAndConvertToBase(
                    rawQty = nextEntered.toPlainString(),
                    selectedUnit = existing.selectedUnit,
                    uom = existing.uom,
                )
                current.cart.map { line ->
                    if (line.lineKey == targetKey && converted is ParsedQuantityResult.Valid) {
                        line.copy(qty = converted.baseQty, enteredQty = converted.enteredQty)
                    } else {
                        line
                    }
                }
            } else {
                current.cart + PosCartLine(
                    productId = productId,
                    name = name,
                    unitPrice = price,
                    gstRate = gstRate,
                    qty = BigDecimal.ONE,
                    cachedStockQty = stockQty,
                    productVariantId = productVariantId,
                    variantName = variantName,
                    uom = uom,
                    enteredQty = BigDecimal.ONE,
                    selectedUnit = QuantityUtils.normalizeUnit(uom.baseUnit),
                    mrp = mrp,
                    exchangePrice = exchangePrice,
                    hsnCode = hsnCode,
                )
            }
            current.copy(cart = nextCart, error = null)
        }
    }

    fun updateLineQty(lineKeyOrProductId: String, delta: Int) {
        val current = mutableState.value
        if (current.isSubmittingCheckout) return
        if (current.cart.none { it.lineKey == lineKeyOrProductId || it.productId == lineKeyOrProductId } || delta == 0) return
        mutableState.update { state ->
            if (state.isSubmittingCheckout) return@update state
            val nextCart = state.cart.mapNotNull { line ->
                val matches = line.lineKey == lineKeyOrProductId || (line.productVariantId == null && line.productId == lineKeyOrProductId)
                if (!matches) return@mapNotNull line
                val nextEntered = line.enteredQty.add(BigDecimal.valueOf(delta.toLong()))
                if (nextEntered <= BigDecimal.ZERO) return@mapNotNull null
                val converted = QuantityUtils.parseAndConvertToBase(
                    rawQty = nextEntered.toPlainString(),
                    selectedUnit = line.selectedUnit,
                    uom = line.uom,
                )
                if (converted is ParsedQuantityResult.Valid) {
                    line.copy(qty = converted.baseQty, enteredQty = converted.enteredQty)
                } else {
                    line
                }
            }
            state.copy(cart = nextCart)
        }
    }

    fun setLineQtyAndUnit(lineKeyOrProductId: String, rawQty: String, selectedUnit: String): String? {
        val current = mutableState.value
        if (current.isSubmittingCheckout) return null
        val target = current.cart.firstOrNull {
            it.lineKey == lineKeyOrProductId || (it.productVariantId == null && it.productId == lineKeyOrProductId)
        } ?: return null

        return when (
            val parsed = QuantityUtils.parseAndConvertToBase(
                rawQty = rawQty,
                selectedUnit = selectedUnit,
                uom = target.uom,
            )
        ) {
            is ParsedQuantityResult.Invalid -> parsed.message
            is ParsedQuantityResult.Valid -> {
                mutableState.update { state ->
                    val nextCart = state.cart.map { line ->
                        if (line.lineKey == target.lineKey) {
                            line.copy(
                                qty = parsed.baseQty,
                                enteredQty = parsed.enteredQty,
                                selectedUnit = parsed.enteredUnit,
                            )
                        } else {
                            line
                        }
                    }
                    state.copy(cart = nextCart, error = null)
                }
                null
            }
        }
    }

    fun selectCustomer(customer: CustomerCacheEntity?) {
        val current = mutableState.value
        if (current.isSubmittingCheckout || current.isCreatingCustomer || current.selectedCustomer?.id == customer?.id) return
        mutableState.update { it.copy(selectedCustomer = customer) }
    }

    fun createQuickCustomer(name: String, phone: String?) {
        val currentBefore = mutableState.value
        if (name.isBlank() || currentBefore.isSubmittingCheckout || currentBefore.isCreatingCustomer) return
        viewModelScope.launch {
            activeWriteCoordinator.withLocalWrite {
            mutableState.update { it.copy(isSyncing = true, isCreatingCustomer = true, error = null) }
            if (!networkMonitor.isOnline.value) {
                when (
                    val res = outboxRepository.enqueueCustomerCreate(
                        branchId = uiState.value.activeBranch?.id,
                        name = name,
                        phone = phone,
                        gstin = null,
                    )
                ) {
                    is OfflineEnqueueOutcome.Enqueued -> {
                        val localCustomer = CustomerCacheEntity(
                            id = res.localEntityId,
                            name = name.trim(),
                            phone = phone?.trim()?.takeIf { it.isNotEmpty() },
                            totalPurchases = BigDecimal.ZERO,
                            currentCreditBalance = BigDecimal.ZERO,
                            lastSyncedAtEpochMs = clock.nowEpochMs(),
                        )
                        offlineSyncScheduler.scheduleImmediateSync()
                        mutableState.update { current ->
                            current.copy(
                                isSyncing = false,
                                isCreatingCustomer = false,
                                selectedCustomer = if (current.isSubmittingCheckout) current.selectedCustomer else localCustomer,
                            )
                        }
                    }
                    is OfflineEnqueueOutcome.HardLimitBlocked -> {
                        mutableState.update {
                            it.copy(
                                isSyncing = false,
                                isCreatingCustomer = false,
                                error = ApiError(code = "offline_queue_limit_breach", message = res.reason),
                            )
                        }
                    }
                    is OfflineEnqueueOutcome.Error -> {
                        mutableState.update { it.copy(isSyncing = false, isCreatingCustomer = false, error = res.error) }
                    }
                }
                return@withLocalWrite
            }
            when (val res = customerRepository.createCustomer(name, phone, gstin = null)) {
                is AppResult.Success -> {
                    val createdId = res.value.created.id
                    val matched = uiState.value.customers.firstOrNull { it.id == createdId }
                        ?: CustomerCacheEntity(
                            id = createdId ?: "",
                            name = name.trim(),
                            phone = phone?.trim(),
                            totalPurchases = BigDecimal.ZERO,
                            currentCreditBalance = BigDecimal.ZERO,
                            lastSyncedAtEpochMs = clock.nowEpochMs(),
                        )
                    mutableState.update { current ->
                        if (current.isSubmittingCheckout) {
                            current.copy(isSyncing = false, isCreatingCustomer = false, error = res.value.refreshError)
                        } else {
                            current.copy(
                                isSyncing = false,
                                isCreatingCustomer = false,
                                selectedCustomer = matched,
                                error = res.value.refreshError,
                            )
                        }
                    }
                }
                is AppResult.Failure -> {
                    mutableState.update { it.copy(isSyncing = false, isCreatingCustomer = false, error = res.error) }
                }
            }
            }
        }
    }

    fun toggleLineExchangePrice(lineKeyOrProductId: String) {
        if (mutableState.value.isSubmittingCheckout) return
        mutableState.update { state ->
            val nextCart = state.cart.map { line ->
                val matches = line.lineKey == lineKeyOrProductId || (line.productVariantId == null && line.productId == lineKeyOrProductId)
                if (!matches || line.exchangePrice == null) line
                else line.copy(useExchangePrice = !line.useExchangePrice)
            }
            state.copy(cart = nextCart, error = null)
        }
    }

    fun setLineDiscount(lineKeyOrProductId: String, mode: DiscountInputMode, rawText: String): String? {
        val current = mutableState.value
        if (current.isSubmittingCheckout) return null
        val target = current.cart.firstOrNull {
            it.lineKey == lineKeyOrProductId || (it.productVariantId == null && it.productId == lineKeyOrProductId)
        } ?: return null

        val trimmed = rawText.trim()
        if (trimmed.isNotEmpty()) {
            val parsed = parseBoundedNonNegativeMoney(trimmed)
                ?: return "Enter a valid non-negative discount."
            if (mode == DiscountInputMode.PERCENT && parsed > BigDecimal(100)) {
                return "Discount percent must be between 0 and 100."
            }
            if (mode == DiscountInputMode.AMOUNT && parsed > target.lineGross) {
                return "Discount cannot exceed item amount (${target.lineGross.toPlainString()})."
            }
        }
        mutableState.update { state ->
            val nextCart = state.cart.map { line ->
                if (line.lineKey == target.lineKey) {
                    line.copy(discountMode = mode, discountText = trimmed)
                } else {
                    line
                }
            }
            state.copy(cart = nextCart, error = null)
        }
        return null
    }

    fun onDiscountChanged(value: String) {
        val current = mutableState.value
        if (current.isSubmittingCheckout || current.invoiceDiscountText == value) return
        mutableState.update { it.copy(invoiceDiscountText = value, error = null) }
    }

    fun onDiscountModeChanged(mode: DiscountInputMode) {
        val current = mutableState.value
        if (current.isSubmittingCheckout || current.invoiceDiscountMode == mode) return
        mutableState.update { it.copy(invoiceDiscountMode = mode, invoiceDiscountText = "0", error = null) }
    }

    fun onPaymentModeSelected(mode: String) {
        val current = mutableState.value
        if (current.isSubmittingCheckout || current.paymentMode == mode) return
        mutableState.update { it.copy(paymentMode = mode, error = null) }
    }

    fun onAmountPaidChanged(value: String) {
        val current = mutableState.value
        if (current.isSubmittingCheckout || current.amountPaidText == value) return
        mutableState.update { it.copy(amountPaidText = value, error = null) }
    }

    fun onPaymentReferenceChanged(value: String) {
        val current = mutableState.value
        if (current.isSubmittingCheckout || current.paymentReferenceText == value) return
        mutableState.update { it.copy(paymentReferenceText = value, error = null) }
    }

    fun onMaskedPayerDetailsChanged(value: String) {
        val current = mutableState.value
        if (current.isSubmittingCheckout || current.maskedPayerDetailsText == value) return
        mutableState.update { it.copy(maskedPayerDetailsText = value, error = null) }
    }

    fun onDueDateChanged(value: String) {
        val current = mutableState.value
        if (current.isSubmittingCheckout || current.dueDateText == value) return
        mutableState.update { it.copy(dueDateText = value, error = null) }
    }

    fun submitOnlineCheckout() {
        submitCheckout(saveWithOwnerReview = false)
    }

    fun confirmSaveWithOwnerReview() {
        mutableState.update { it.copy(queueLimitPrompt = null) }
        submitCheckout(saveWithOwnerReview = true)
    }

    fun dismissQueueLimitPrompt() {
        mutableState.update { it.copy(queueLimitPrompt = null) }
    }

    fun dismissOfflineReceipt() {
        mutableState.update { it.copy(offlineReceiptInfo = null) }
    }

    private fun submitCheckout(saveWithOwnerReview: Boolean) {
        val draft = mutableState.value
        if (draft.isSubmittingCheckout) return
        if (saveWithOwnerReview && networkMonitor.isOnline.value) {
            mutableState.update {
                it.copy(
                    queueLimitPrompt = null,
                    error = ApiError(
                        code = "connectivity_restored",
                        message = "Connection restored. Tap Complete Sale to submit online.",
                    ),
                )
            }
            return
        }
        if (draft.isCreatingCustomer) {
            mutableState.update {
                it.copy(
                    error = ApiError(
                        code = "customer_creation_in_progress",
                        message = "Wait for new customer creation to finish before completing sale.",
                    ),
                )
            }
            return
        }
        val branch = uiState.value.activeBranch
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
        if (draft.cart.isEmpty()) return

        val rawDiscount = draft.invoiceDiscountText.trim()
        val parsedDiscountInput = if (rawDiscount.isEmpty()) {
            BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP)
        } else {
            parseBoundedNonNegativeMoney(rawDiscount) ?: run {
                mutableState.update {
                    it.copy(error = ApiError(code = "validation_error", message = "Enter a valid non-negative invoice discount."))
                }
                return
            }
        }
        if (draft.invoiceDiscountMode == DiscountInputMode.PERCENT && parsedDiscountInput > BigDecimal(100)) {
            mutableState.update {
                it.copy(error = ApiError(code = "invalid_invoice_discount", message = "Invoice discount percent must be between 0 and 100."))
            }
            return
        }

        // Validate any line-level discounts before submitting.
        draft.cart.forEach { line ->
            val rawLineDisc = line.discountText.trim()
            if (rawLineDisc.isNotEmpty()) {
                val parsed = parseBoundedNonNegativeMoney(rawLineDisc) ?: run {
                    mutableState.update {
                        it.copy(error = ApiError(code = "validation_error", message = "Invalid discount on '${line.displayName}'."))
                    }
                    return
                }
                if (line.discountMode == DiscountInputMode.PERCENT && parsed > BigDecimal(100)) {
                    mutableState.update {
                        it.copy(error = ApiError(code = "validation_error", message = "Discount percent on '${line.displayName}' must be 0–100."))
                    }
                    return
                }
                if (line.discountMode == DiscountInputMode.AMOUNT && parsed > line.lineGross) {
                    mutableState.update {
                        it.copy(error = ApiError(code = "validation_error", message = "Discount on '${line.displayName}' exceeds item amount."))
                    }
                    return
                }
            }
        }

        val subtotal = draft.cart.fold(BigDecimal.ZERO) { acc, line -> acc.add(line.lineTotal) }
            .setScale(2, RoundingMode.HALF_UP)
        val invoiceDiscountAmount = if (draft.invoiceDiscountMode == DiscountInputMode.AMOUNT) {
            parsedDiscountInput
        } else {
            BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP)
        }
        val invoiceDiscountPercent = if (draft.invoiceDiscountMode == DiscountInputMode.PERCENT && parsedDiscountInput > BigDecimal.ZERO) {
            parsedDiscountInput
        } else {
            null
        }
        val computedDiscountForEstimate = if (draft.invoiceDiscountMode == DiscountInputMode.PERCENT) {
            subtotal.multiply(parsedDiscountInput).divide(BigDecimal(100), 2, RoundingMode.HALF_UP)
        } else {
            parsedDiscountInput
        }
        val netEstimate = subtotal.subtract(computedDiscountForEstimate).max(BigDecimal.ZERO).setScale(2, RoundingMode.HALF_UP)
        val paidAmount = if (draft.paymentMode == "Credit") {
            BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP)
        } else {
            val rawPaid = draft.amountPaidText.trim()
            if (rawPaid.isEmpty()) {
                mutableState.update {
                    it.copy(
                        error = ApiError(
                            code = "validation_error",
                            message = "Enter the received payment amount, or select Credit.",
                        ),
                    )
                }
                return
            } else {
                parseBoundedNonNegativeMoney(rawPaid) ?: run {
                    mutableState.update {
                        it.copy(error = ApiError(code = "validation_error", message = "Enter a valid non-negative payment amount."))
                    }
                    return
                }
            }
        }

        // Send only amounts actually received; unpaid balances remain due without adding a Credit payment row.
        val payments = if (draft.paymentMode != "Credit" && paidAmount > BigDecimal.ZERO) {
            listOf(PaymentInput(paymentMode = draft.paymentMode, amount = paidAmount))
        } else {
            emptyList()
        }

        val submittedBranchId = branch.id
        val linesToSend = draft.cart.map {
            CartItemInput(
                productId = it.productId,
                qty = it.enteredQty,
                productVariantId = it.productVariantId,
                unit = it.selectedUnit,
                priceTier = it.priceTier,
                discountPercent = it.effectiveDiscountPercent,
                discountAmount = it.effectiveDiscountAmount,
            )
        }
        val submittedCustomerId = draft.selectedCustomer?.id
        val walkInCustomerName = if (submittedCustomerId == null) "Walk-in Customer" else null
        val estimatedBalance = netEstimate.subtract(paidAmount).max(BigDecimal.ZERO)
        val rawDueDate = draft.dueDateText.trim()
        val effectiveDueDate = if (submittedCustomerId != null && estimatedBalance > BigDecimal.ZERO && rawDueDate.isNotEmpty()) {
            if (!com.muhaasib.app.ui.customers.PaymentReminderHelper.isValidIsoDate(rawDueDate)) {
                mutableState.update {
                    it.copy(error = ApiError(code = "validation_error", message = "Enter due date in YYYY-MM-DD format."))
                }
                return
            }
            rawDueDate
        } else {
            null
        }
        val fingerprint = CheckoutPayloadFingerprint(
            branchId = submittedBranchId,
            lines = linesToSend,
            customerId = submittedCustomerId,
            walkInCustomerName = walkInCustomerName,
            discount = invoiceDiscountAmount,
            discountPercent = invoiceDiscountPercent,
            payments = payments.map { it.paymentMode to it.amount },
            dueDate = effectiveDueDate,
        )
        val operationId = if (pendingCheckoutFingerprint == fingerprint) {
            pendingCheckoutOperationId
        } else {
            UUID.randomUUID().toString().also { generated ->
                pendingCheckoutFingerprint = fingerprint
                pendingCheckoutOperationId = generated
            }
        }
        val submittedGeneration = authRepository.sessionGeneration.value
        val submittedEpoch = cartSessionEpoch
        mutableState.update { it.copy(isSubmittingCheckout = true, error = null, queueLimitPrompt = null) }

        if (!networkMonitor.isOnline.value) {
            val offlineLines = draft.cart.map {
                OfflineCheckoutLinePayload(
                    productId = it.productId,
                    productName = it.displayName,
                    qty = it.qty,
                    productVariantId = it.productVariantId,
                    unit = it.uom.baseUnit,
                    unitOfMeasure = it.uom.baseUnit,
                    enteredQty = it.enteredQty,
                    enteredUnit = it.selectedUnit,
                    unitPrice = it.activeUnitPrice,
                    priceTier = it.priceTier,
                    discountPercent = it.effectiveDiscountPercent,
                    discountAmount = it.effectiveDiscountAmount,
                    hsnCode = it.hsnCode,
                    gstRate = it.gstRate,
                    lineDiscountAmount = it.lineDiscountAmount,
                )
            }
            val hundred = BigDecimal(100)
            val zero2 = BigDecimal.ZERO.setScale(2, RoundingMode.HALF_UP)
            var cgstTotal = zero2
            var sgstTotal = zero2
            var remainingInvDisc = computedDiscountForEstimate.min(subtotal).setScale(2, RoundingMode.HALF_UP)
            val lastPositiveIdx = draft.cart.indexOfLast { it.lineTotal > BigDecimal.ZERO }
            draft.cart.forEachIndexed { idx, line ->
                if (line.gstRate <= BigDecimal.ZERO || line.lineTotal <= BigDecimal.ZERO) return@forEachIndexed
                val allocDisc = if (subtotal > BigDecimal.ZERO && computedDiscountForEstimate > BigDecimal.ZERO) {
                    if (idx == lastPositiveIdx) {
                        remainingInvDisc.max(BigDecimal.ZERO).min(line.lineTotal)
                    } else {
                        computedDiscountForEstimate.multiply(line.lineTotal)
                            .divide(subtotal, 2, RoundingMode.HALF_UP)
                            .min(remainingInvDisc)
                            .min(line.lineTotal)
                    }
                } else {
                    zero2
                }
                remainingInvDisc = remainingInvDisc.subtract(allocDisc).max(BigDecimal.ZERO)
                val netLine = line.lineTotal.subtract(allocDisc).max(BigDecimal.ZERO).setScale(2, RoundingMode.HALF_UP)
                val divisor = BigDecimal.ONE.add(line.gstRate.divide(hundred, 10, RoundingMode.HALF_UP))
                val taxable = netLine.divide(divisor, 2, RoundingMode.HALF_UP)
                val gst = netLine.subtract(taxable).max(BigDecimal.ZERO).setScale(2, RoundingMode.HALF_UP)
                val cgst = gst.divide(BigDecimal(2), 2, RoundingMode.HALF_UP)
                val sgst = gst.subtract(cgst).max(BigDecimal.ZERO).setScale(2, RoundingMode.HALF_UP)
                cgstTotal = cgstTotal.add(cgst)
                sgstTotal = sgstTotal.add(sgst)
            }
            val paymentRef = draft.paymentReferenceText.trim().takeIf { it.isNotEmpty() }
            val maskedDetails = draft.maskedPayerDetailsText.trim().takeIf { it.isNotEmpty() }
            val offlinePayments = payments.map {
                OfflinePaymentLinePayload(
                    paymentMode = it.paymentMode,
                    amount = it.amount,
                    paymentReference = if (OutboxRepository.isElectronicPaymentMode(it.paymentMode)) paymentRef else null,
                    maskedPayerDetails = if (OutboxRepository.isElectronicPaymentMode(it.paymentMode)) maskedDetails else null,
                )
            }
            val balance = (netEstimate - paidAmount).max(BigDecimal.ZERO)
            val verificationStatus = if (offlinePayments.any { OutboxRepository.isElectronicPaymentMode(it.paymentMode) }) {
                PaymentVerificationStatuses.PENDING_VERIFICATION
            } else {
                PaymentVerificationStatuses.NOT_REQUIRED
            }
            val receiptLines = draft.cart.map {
                PrintableReceiptLine(
                    name = it.displayName,
                    qty = it.qty,
                    unitPrice = it.activeUnitPrice,
                    lineTotal = it.lineTotal,
                    hsnCode = it.hsnCode,
                    unitLabel = it.uom.baseUnit,
                    discountAmount = it.lineDiscountAmount,
                )
            }
            val receiptPayments = offlinePayments.map {
                PrintableReceiptPayment(
                    paymentMode = it.paymentMode,
                    amount = it.amount,
                    paymentReference = it.paymentReference,
                    pendingVerification = OutboxRepository.isElectronicPaymentMode(it.paymentMode),
                )
            }
            val receiptDateText = java.time.Instant.ofEpochMilli(clock.nowEpochMs())
                .atZone(java.time.ZoneId.of("Asia/Kolkata"))
                .format(java.time.format.DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm", Locale.ROOT))
            val customerLabel = draft.selectedCustomer?.name ?: walkInCustomerName ?: "Walk-in Customer"
            viewModelScope.launch {
                activeWriteCoordinator.withLocalWrite {
                val res = outboxRepository.enqueueSaleCheckout(
                    branchId = submittedBranchId,
                    lines = offlineLines,
                    customerId = submittedCustomerId,
                    walkInCustomerName = walkInCustomerName,
                    invoiceDiscount = invoiceDiscountAmount,
                    invoiceDiscountPercent = invoiceDiscountPercent,
                    payments = offlinePayments,
                    description = null,
                    estimatedGrandTotal = netEstimate,
                    saveWithOwnerReview = saveWithOwnerReview,
                    dueDate = effectiveDueDate,
                )
                val sameContext = authRepository.sessionGeneration.value == submittedGeneration &&
                    uiState.value.activeBranch?.id == submittedBranchId &&
                    cartSessionEpoch == submittedEpoch
                when (res) {
                    is OfflineEnqueueOutcome.Enqueued -> {
                        offlineSyncScheduler.scheduleImmediateSync()
                        if (!sameContext) return@withLocalWrite
                        val printable = PrintableReceipt(
                            shopName = branch.name,
                            branchName = branch.name,
                            shopAddress = branch.address,
                            shopPhone = branch.phone,
                            invoiceNumber = res.localReference,
                            dateTimeText = receiptDateText,
                            customerName = customerLabel,
                            lines = receiptLines,
                            invoiceDiscount = computedDiscountForEstimate,
                            cgstAmount = cgstTotal.setScale(2, RoundingMode.HALF_UP),
                            sgstAmount = sgstTotal.setScale(2, RoundingMode.HALF_UP),
                            grandTotal = netEstimate,
                            amountPaid = paidAmount,
                            balanceDue = balance,
                            payments = receiptPayments,
                            isOfflinePendingSync = true,
                            isProvisionalNumber = res.localReference.startsWith("PROV-"),
                        )
                        cartSessionEpoch += 1L
                        mutableState.update {
                            it.copy(
                                isSubmittingCheckout = false,
                                cart = emptyList(),
                                invoiceDiscountText = "0",
                                invoiceDiscountMode = DiscountInputMode.AMOUNT,
                                amountPaidText = "",
                                paymentReferenceText = "",
                                maskedPayerDetailsText = "",
                                dueDateText = "",
                                offlineReceiptInfo = OfflineQueuedReceiptInfo(
                                    operationId = res.operationId,
                                    localInvoiceNumber = res.localReference,
                                    grandTotal = netEstimate,
                                    amountPaid = paidAmount,
                                    balance = balance,
                                    paymentVerificationStatus = verificationStatus,
                                    warningMessage = res.warningMessage,
                                    printableReceipt = printable,
                                ),
                                error = null,
                            )
                        }
                    }
                    is OfflineEnqueueOutcome.HardLimitBlocked -> {
                        if (!sameContext) return@withLocalWrite
                        mutableState.update {
                            it.copy(
                                isSubmittingCheckout = false,
                                queueLimitPrompt = QueueLimitPromptState(
                                    reason = res.reason,
                                    breachedDimensions = res.breachedDimensions,
                                    pendingValue = res.pendingValue,
                                    pendingCount = res.pendingCount,
                                ),
                            )
                        }
                    }
                    is OfflineEnqueueOutcome.Error -> {
                        if (!sameContext) return@withLocalWrite
                        mutableState.update { it.copy(isSubmittingCheckout = false, error = res.error) }
                    }
                }
                }
            }
            return
        }

        viewModelScope.launch {
            activeWriteCoordinator.withLocalWrite {
            val result = posAndSalesRepository.checkoutOnline(
                idempotencyKey = operationId,
                lines = linesToSend,
                customerId = submittedCustomerId,
                walkInCustomerName = walkInCustomerName,
                invoiceDiscount = invoiceDiscountAmount,
                invoiceDiscountPercent = invoiceDiscountPercent,
                payments = payments,
                description = null,
                branchId = submittedBranchId,
                expectedGeneration = submittedGeneration,
                dueDate = effectiveDueDate,
            )
            val sameSession = authRepository.sessionGeneration.value == submittedGeneration
            val sameContext = sameSession &&
                uiState.value.activeBranch?.id == submittedBranchId &&
                cartSessionEpoch == submittedEpoch
            when (result) {
                is AppResult.Success -> {
                    if (sameContext) {
                        cartSessionEpoch += 1L
                        pendingCheckoutFingerprint = null
                        pendingCheckoutOperationId = UUID.randomUUID().toString()
                        mutableState.update {
                            it.copy(
                                isSubmittingCheckout = false,
                                cart = emptyList(),
                                invoiceDiscountText = "0",
                                invoiceDiscountMode = DiscountInputMode.AMOUNT,
                                amountPaidText = "",
                                paymentReferenceText = "",
                                maskedPayerDetailsText = "",
                                dueDateText = "",
                                receipt = result.value,
                                error = null,
                            )
                        }
                    }
                    if (sameSession) {
                        catalogueRepository.syncBranchInventory(submittedBranchId)
                        posAndSalesRepository.syncSalesForBranch(submittedBranchId)
                        if (submittedCustomerId != null) {
                            customerRepository.syncCustomers()
                        }
                    }
                }
                is AppResult.Failure -> {
                    if (!sameContext) return@withLocalWrite
                    // Keep pendingCheckoutOperationId stable so user retry is idempotent.
                    mutableState.update { it.copy(isSubmittingCheckout = false, error = result.error) }
                }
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
