using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tax;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Sales.ExchangeSale;

public class ExchangeSaleHandler : IRequestHandler<ExchangeSaleCommand, ExchangeSaleResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly PricingResolver _pricingResolver;
    private readonly IInventoryStockService _stockService;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly CreditLimitChecker _creditLimitChecker;
    private readonly IInvoiceSequenceAllocator _sequenceAllocator;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public ExchangeSaleHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        PricingResolver pricingResolver,
        IInventoryStockService stockService,
        ICustomerLedgerService ledgerService,
        CreditLimitChecker creditLimitChecker,
        IInvoiceSequenceAllocator sequenceAllocator,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _pricingResolver = pricingResolver;
        _stockService = stockService;
        _ledgerService = ledgerService;
        _creditLimitChecker = creditLimitChecker;
        _sequenceAllocator = sequenceAllocator;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<ExchangeSaleResult> Handle(ExchangeSaleCommand request, CancellationToken ct)
    {
        // Enforce pos:checkout in addition to live-checked sales:refund (IHighImpactOperation)
        if (!_scope.IsAuthenticated || !_scope.HasPermission("pos:checkout"))
        {
            throw new DomainException("forbidden", "You do not have permission to perform POS checkout for an exchange.");
        }

        var branchId = _branchContext.CurrentBranchId
            ?? throw new DomainValidationException("branch_context_required", "Branch context is required for an exchange.");

        await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, branchId, _clock.BusinessDate, ct);

        var branch = await LocationTypeResolver.EnsurePosCheckoutAllowedAsync(_db, _scope.TenantId, branchId, ct);

        var originalSale = await _db.Set<Sale>()
            .Include(s => s.Items)
            .FirstOrDefaultAsync(s => s.Id == request.OriginalSaleId, ct)
            ?? throw new DomainValidationException("sale_not_found", "Original sale not found.");

        if (originalSale.Status != SaleStatus.Active)
        {
            throw new DomainValidationException("sale_not_active", "Only an Active sale can be exchanged.");
        }

        if (!InvoiceType.IsCompletedSale(originalSale.InvoiceType))
        {
            throw new DomainValidationException("exchange_requires_tax_invoice", "Only a completed sale (TaxInvoice, BillOfSupply, or CashMemo) can be exchanged.");
        }

        if (branchId != originalSale.BranchId)
        {
            throw new DomainValidationException(
                "exchange_branch_mismatch",
                "Sales exchanges must be processed at the original sale's branch.");
        }

        var originalRemainingBalance = Math.Max(0m, originalSale.GrandTotal - originalSale.AmountPaid - originalSale.ExchangeCreditApplied);
        if (originalRemainingBalance > 0m)
        {
            throw new DomainValidationException(
                "exchange_original_has_unpaid_balance",
                $"Cannot exchange an invoice with an unpaid balance of {originalRemainingBalance:F2}. Collect the remaining balance first.");
        }

        var returnIdSet = request.ReturnSaleItemIds.Distinct().ToHashSet();
        var linesToReturn = originalSale.Items.Where(i => returnIdSet.Contains(i.Id)).ToList();
        if (linesToReturn.Count != returnIdSet.Count || linesToReturn.Count == 0)
        {
            throw new DomainValidationException("no_lines_to_refund", "One or more returned sale item IDs were not found on the original sale.");
        }

        foreach (var item in linesToReturn)
        {
            if (item.SerialStatus == SerialRegistrationStatus.Voided)
            {
                throw new DomainValidationException("sale_item_already_refunded",
                    $"Sale item '{item.ItemName}' has already been returned, refunded, or voided.");
            }
        }

        var damagedItemIdSet = request.DamagedSaleItemIds is { Count: > 0 }
            ? request.DamagedSaleItemIds.ToHashSet()
            : new HashSet<Guid>();
        if (damagedItemIdSet.Any(id => !returnIdSet.Contains(id)))
        {
            throw new DomainValidationException(
                "invalid_damaged_sale_item",
                "Damaged sale item IDs must be included in the returned sale lines.");
        }

        var previouslyExchangedAmount = await _db.Set<SaleExchange>()
            .AsNoTracking()
            .Where(e => e.OriginalSaleId == originalSale.Id)
            .SumAsync(e => (decimal?)e.ReturnAmount, ct) ?? 0m;
        var previouslyRefundedWithoutExchange = await _db.Set<CreditNote>()
            .AsNoTracking()
            .Where(cn => cn.OriginalSaleId == originalSale.Id && cn.SaleExchangeId == null)
            .SumAsync(cn => (decimal?)cn.GrandTotal, ct) ?? 0m;
        var previouslyReturnedAmount = previouslyExchangedAmount + previouslyRefundedWithoutExchange;
        var remainingReturnable = Math.Max(0m, Money.Round2(originalSale.GrandTotal - previouslyReturnedAmount));

        // Compute return amount from returned lines (pro-rated for original bill-level discount) if not explicitly provided
        var allLinesGross = originalSale.Items.Sum(i => i.Taxable + i.Cgst + i.Sgst + i.Igst);
        var returnedLinesGross = linesToReturn.Sum(i => i.Taxable + i.Cgst + i.Sgst + i.Igst);
        var isFinalUnreturnedExchange = originalSale.Items
            .Where(i => !returnIdSet.Contains(i.Id))
            .All(i => i.SerialStatus == SerialRegistrationStatus.Voided);
        decimal computedReturnAmount;
        if (request.ReturnAmount.HasValue)
        {
            computedReturnAmount = Money.Round2(request.ReturnAmount.Value);
        }
        else if (isFinalUnreturnedExchange)
        {
            computedReturnAmount = remainingReturnable;
        }
        else if (allLinesGross > 0m)
        {
            computedReturnAmount = Money.Round2(originalSale.GrandTotal * (returnedLinesGross / allLinesGross));
        }
        else
        {
            computedReturnAmount = 0m;
        }

        if (computedReturnAmount <= 0m || computedReturnAmount > remainingReturnable)
        {
            throw new DomainValidationException(
                "invalid_return_amount",
                $"Exchange return amount must be positive and not exceed the remaining returnable amount ({remainingReturnable:F2}).");
        }

        var (placeOfSupplyStateCode, isInterState) = GstSupplyContext.Resolve(
            branch.Gstin,
            originalSale.CustomerGstin,
            originalSale.PlaceOfSupplyStateCode);

        // Resolve and price replacement lines
        var resolvedLines = new List<ResolvedCartLine>();
        foreach (var line in request.ReplacementLines)
        {
            resolvedLines.Add(await _pricingResolver.ResolveAsync(
                branchId, line, ct, isInterState: isInterState));
        }

        var chargeableLines = resolvedLines.Where(l => !l.IsGift).ToList();
        var replacementSubtotal = chargeableLines.Sum(l => l.NetLineTotal > 0m || l.DiscountAmount > 0m ? l.NetLineTotal : l.PricePerUnit * l.Qty);
        var taxableBeforeDiscount = chargeableLines.Sum(l => l.LineTaxable);
        var cgstBeforeDiscount = chargeableLines.Sum(l => l.LineCgst);
        var sgstBeforeDiscount = chargeableLines.Sum(l => l.LineSgst);
        var igstBeforeDiscount = chargeableLines.Sum(l => l.LineIgst);

        decimal totalTaxable = taxableBeforeDiscount;
        decimal totalCgst = cgstBeforeDiscount;
        decimal totalSgst = sgstBeforeDiscount;
        decimal totalIgst = igstBeforeDiscount;
        if (request.ReplacementInvoiceDiscount > 0m)
        {
            var afterAgg = DiscountEngine.ApplyProportionalDiscount(
                new LineTax(taxableBeforeDiscount, cgstBeforeDiscount, sgstBeforeDiscount, igstBeforeDiscount),
                replacementSubtotal,
                request.ReplacementInvoiceDiscount,
                reconcileRemainder: true);
            totalTaxable = afterAgg.Taxable;
            totalCgst = afterAgg.Cgst;
            totalSgst = afterAgg.Sgst;
            totalIgst = afterAgg.Igst;
        }
        var replacementGrandTotal = Money.Round2(replacementSubtotal - request.ReplacementInvoiceDiscount);

        // Enforce wholesale tier permission, MSP floor, and per-worker discount limits on replacement lines
        var (belowMspApprovalId, excessDiscountApprovalId) = await SalePricingApprovalHelper.ValidateAsync(
            _db, _scope, chargeableLines, replacementSubtotal, request.ReplacementInvoiceDiscount,
            request.BelowMspApprovalRequestId, request.ExcessDiscountApprovalRequestId, ct);

        var netDifference = Money.Round2(replacementGrandTotal - computedReturnAmount);
        var direction = ExchangeDirection.FromNetDifference(netDifference);

        var settlementPayments = request.SettlementPayments ?? Array.Empty<CheckoutPayment>();
        var totalSettlementPaid = Money.Round2(settlementPayments.Sum(p => p.Amount));

        decimal settlementAmount = 0m;
        string? settlementPaymentMode = null;
        var creditLimitCheck = CreditLimitCheckResult.None;

        if (direction == ExchangeDirection.CustomerPayable)
        {
            if (totalSettlementPaid > netDifference)
            {
                throw new DomainValidationException(
                    "settlement_exceeds_difference",
                    $"Settlement payment total {totalSettlementPaid:F2} exceeds net payable difference {netDifference:F2}.");
            }

            if (originalSale.CustomerId is not null)
            {
                var additionalCredit = Math.Max(0m, netDifference - totalSettlementPaid);
                if (additionalCredit > 0m)
                {
                    creditLimitCheck = await _creditLimitChecker.CheckAsync(
                        originalSale.CustomerId.Value, additionalCredit, request.CreditLimitApprovalRequestId, ct);
                }
            }

            settlementAmount = totalSettlementPaid;
            if (settlementPayments.Count == 1)
            {
                settlementPaymentMode = PaymentMode.Normalize(settlementPayments[0].PaymentMode);
            }
            else if (settlementPayments.Count > 1)
            {
                settlementPaymentMode = "Mixed";
            }
        }
        else if (direction == ExchangeDirection.CustomerRefundable)
        {
            if (totalSettlementPaid > 0m)
            {
                throw new DomainValidationException(
                    "settlement_not_required",
                    "Customer-refundable exchange cannot include incoming customer settlement payments.");
            }

            var maxRefund = Math.Abs(netDifference);
            var requestedRefund = Money.Round2(request.RefundSettlementAmount ?? maxRefund);
            if (requestedRefund > maxRefund)
            {
                throw new DomainValidationException(
                    "settlement_exceeds_difference",
                    $"Refund settlement amount {requestedRefund:F2} exceeds net refundable difference {maxRefund:F2}.");
            }

            settlementAmount = requestedRefund;
            settlementPaymentMode = string.IsNullOrWhiteSpace(request.RefundSettlementPaymentMode)
                ? null
                : PaymentMode.Normalize(request.RefundSettlementPaymentMode);
        }
        else
        {
            if (totalSettlementPaid > 0m || (request.RefundSettlementAmount ?? 0m) > 0m)
            {
                throw new DomainValidationException(
                    "settlement_not_required",
                    "Even exchange cannot have a non-zero settlement amount.");
            }
        }

        // Validate return branch & enforce live sales:refund authority at the return branch (and original sale branch if different) before any mutation
        var stockReturnLines = linesToReturn.Where(i => i.ProductId.HasValue).ToList();
        var stockReturnBranchId = await SaleReturnStockHelper.ResolveAndValidateReturnBranchAsync(
            _db, originalSale, request.ReturnBranchId, stockReturnLines.Count > 0, ct);

        await EnsureLiveRefundPermissionAtBranchAsync(stockReturnBranchId, ct);
        if (originalSale.BranchId != stockReturnBranchId)
        {
            await EnsureLiveRefundPermissionAtBranchAsync(originalSale.BranchId, ct);
        }

        var now = _clock.UtcNow;
        var businessDate = _clock.BusinessDate;
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;
        var actorId = _scope.IsAuthenticated ? _scope.UserId : (Guid?)null;
        var initializedProductIds = new HashSet<Guid>();

        foreach (var item in stockReturnLines)
        {
            var isDamaged = damagedItemIdSet.Contains(item.Id);
            await SaleReturnStockHelper.RestoreItemStockAsync(
                _db,
                _stockService,
                originalSale,
                item,
                stockReturnBranchId,
                isDamaged ? MovementType.SaleRefundDamaged : MovementType.SaleRefund,
                "SaleExchange",
                initializedProductIds,
                ct,
                isDamaged);
        }

        foreach (var item in linesToReturn)
        {
            item.MarkSerialVoided();
        }

        var returnedItemIds = stockReturnLines.Select(i => i.Id).ToList();
        if (returnedItemIds.Count > 0)
        {
            var registrations = await _db.Set<WarrantyRegistration>()
                .Where(w => w.SaleId == originalSale.Id
                    && returnedItemIds.Contains(w.SaleItemId)
                    && w.WarrantyStatus != WarrantyStatus.Voided)
                .ToListAsync(ct);
            foreach (var wr in registrations)
            {
                wr.Void(actorId, now);
            }
        }

        var isWholeSaleReturned = originalSale.Items.All(i => i.SerialStatus == SerialRegistrationStatus.Voided);
        if (isWholeSaleReturned)
        {
            originalSale.MarkRefunded();
        }

        // Create replacement sale
        var placeholderInvoice = Guid.NewGuid().ToString("N");
        var replacementSale = Sale.CreateTaxInvoice(
            _scope.TenantId,
            branchId,
            placeholderInvoice,
            now,
            originalSale.CustomerId,
            originalSale.CustomerName,
            originalSale.CustomerGstin,
            totalTaxable,
            totalCgst,
            totalSgst,
            replacementGrandTotal,
            request.ReplacementInvoiceDiscount,
            0m,
            null,
            null,
            request.Description ?? $"Exchange for {originalSale.InvoiceNumber}",
            _scope.UserId,
            now,
            deviceId,
            operationId,
            totalIgst,
            placeOfSupplyStateCode);
        replacementSale.SetOriginalInvoiceNumber(originalSale.InvoiceNumber);
        if (belowMspApprovalId.HasValue || excessDiscountApprovalId.HasValue)
        {
            replacementSale.AttachPricingApprovals(belowMspApprovalId, excessDiscountApprovalId);
        }
        if (creditLimitCheck.ApprovalRequestId.HasValue)
        {
            replacementSale.AttachCreditLimitApproval(creditLimitCheck.ApprovalRequestId.Value);
        }
        await _db.Set<Sale>().AddAsync(replacementSale, ct);

        var itemsWithLines = new List<(SaleItem Item, ResolvedCartLine Line)>();
        foreach (var line in resolvedLines)
        {
            var serialCount = line.SerialUnits?.Count ?? 0;
            var serialStatus = serialCount >= line.Qty
                ? SerialRegistrationStatus.Registered
                : line.IsSerialized
                    ? SerialRegistrationStatus.AwaitingRegistration
                    : serialCount > 0
                        ? SerialRegistrationStatus.Registered
                        : SerialRegistrationStatus.NotRequired;

            var item = SaleItem.Create(
                _scope.TenantId,
                replacementSale.Id,
                line.ProductId,
                line.ProductName,
                line.Category,
                line.Qty,
                line.PricePerUnit,
                line.PurchasePriceSnapshot,
                line.HsnCode,
                line.IsGift,
                line.LineTaxable,
                line.LineCgst,
                line.LineSgst,
                line.Imei,
                line.ProductVariantId,
                line.PriceTier,
                serialStatus,
                listPricePerUnit: line.ListPricePerUnit > 0m ? line.ListPricePerUnit : line.StandardPricePerUnit,
                discountAmount: line.DiscountAmount,
                discountPercent: line.DiscountPercent,
                unitOfMeasureSnapshot: line.UnitOfMeasure,
                enteredQty: line.EnteredQty,
                enteredUnit: line.EnteredUnit,
                igst: line.LineIgst,
                gstRateSnapshot: line.IsTaxable ? line.GstRate : 0m);

            replacementSale.AddItem(item);
            await _db.Set<SaleItem>().AddAsync(item, ct);
            itemsWithLines.Add((item, line));
        }

        // Deduct stock in deterministic (ProductId, ProductVariantId) order to avoid lock-order deadlocks.
        var pendingDiscrepancies = new List<(SaleItem Item, ResolvedCartLine Line, StockDeductionResult Deduction)>();
        foreach (var (item, line) in itemsWithLines
                     .OrderBy(x => x.Line.ProductId)
                     .ThenBy(x => x.Line.ProductVariantId ?? Guid.Empty))
        {
            var deduction = await _stockService.DeductStockOrClampAsync(
                branchId, line.ProductId, line.Qty,
                MovementType.Sale, "Sale", replacementSale.Id.ToString(), ct,
                line.ProductVariantId, allowProductLevelFallback: true);

            if (deduction.ShortageQty > 0)
            {
                pendingDiscrepancies.Add((item, line, deduction));
            }

            var serialUnits = line.SerialUnits ?? Array.Empty<ResolvedSerialUnit>();
            foreach (var unit in serialUnits)
            {
                await _stockService.SellImeiAsync(unit.ImeiRowId, replacementSale.Id, item.Id, ct);
            }

            if (line.IsSerialized || line.WarrantyMonths is > 0)
            {
                for (var unitIdx = 0; unitIdx < line.Qty; unitIdx++)
                {
                    var serialUnit = unitIdx < serialUnits.Count ? serialUnits[unitIdx] : null;
                    await _db.Set<WarrantyRegistration>().AddAsync(WarrantyRegistration.Create(
                        _scope.TenantId,
                        branchId,
                        replacementSale.Id,
                        item.Id,
                        unitIdx + 1,
                        line.ProductId,
                        line.ProductVariantId,
                        originalSale.CustomerId,
                        originalSale.CustomerName,
                        line.IsSerialized,
                        line.WarrantyMonths,
                        line.RequiresSerialForWarranty,
                        serialUnit?.SerialNumber,
                        serialUnit?.ImeiRowId,
                        _scope.UserId,
                        businessDate,
                        now), ct);
                }
            }
        }

        // Apply returned goods credit against the replacement invoice balance (never recorded as phantom tender)
        var exchangeCreditApplied = Math.Min(computedReturnAmount, replacementGrandTotal);
        if (exchangeCreditApplied > 0m)
        {
            replacementSale.ApplyExchangeCredit(exchangeCreditApplied);
        }

        // Record actual money received on replacement sale (never fake cash for exchange credit)
        if (direction == ExchangeDirection.CustomerPayable && settlementPayments.Count > 0)
        {
            var isOfflineExchangeSync = _clientContext?.IsOfflineSync == true;
            var validatedMeta = new List<(string? Reference, string? MaskedDetails)>(settlementPayments.Count);
            foreach (var sp in settlementPayments)
            {
                validatedMeta.Add((
                    PaymentVerification.ValidateAndNormalizeReference(sp.PaymentReference),
                    PaymentVerification.ValidateAndNormalizeMaskedDetails(sp.MaskedPayerDetails)));

                if (!(isOfflineExchangeSync && PaymentVerification.IsElectronicPaymentMode(sp.PaymentMode)))
                {
                    await Muhaasib.Application.Cash.CashHelper.ValidateOptionalPaymentAccountAsync(
                        _db, _scope.TenantId, sp.PaymentAccountId, sp.PaymentMode, branchId, ct);
                }
            }

            Guid? offlineClearingAccountId = null;
            if (isOfflineExchangeSync && settlementPayments.Any(p => p.Amount > 0m && PaymentVerification.IsElectronicPaymentMode(p.PaymentMode)))
            {
                var clearing = await Muhaasib.Application.Cash.CashHelper.EnsurePendingVerificationClearingAccountAsync(
                    _db, _scope.TenantId, _scope.UserId, now, deviceId, ct);
                offlineClearingAccountId = clearing.Id;
            }

            var (payments, totalPaid) = PaymentComposer.Compose(
                _scope.TenantId, replacementSale.Id, settlementPayments, businessDate, _scope.UserId, deviceId, operationId,
                createdAt: now, offlineClearingAccountId: offlineClearingAccountId);
            for (var pIdx = 0; pIdx < payments.Count; pIdx++)
            {
                var payment = payments[pIdx];
                var (paymentRef, maskedDetails) = validatedMeta[pIdx];
                var isPendingElectronic = offlineClearingAccountId.HasValue
                    && PaymentVerification.IsElectronicPaymentMode(payment.PaymentMode);

                await _db.Set<CustomerPayment>().AddAsync(payment, ct);
                await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
                    _db, _scope.TenantId, payment.PaymentAccountId, branchId,
                    isInflow: true, payment.Amount, businessDate,
                    "CustomerPayment", payment.Id.ToString(),
                    isPendingElectronic
                        ? $"Pending verification offline {payment.PaymentMode} exchange"
                        : $"Exchange {replacementSale.InvoiceNumber}",
                    _scope.UserId, deviceId, operationId, now, ct);

                if (isPendingElectronic)
                {
                    var verification = PaymentVerification.CreatePending(
                        _scope.TenantId,
                        branchId,
                        payment.Id,
                        replacementSale.Id,
                        payment.PaymentMode,
                        payment.Amount,
                        offlineClearingAccountId!.Value,
                        _scope.UserId,
                        now,
                        paymentRef,
                        maskedDetails,
                        deviceId,
                        operationId);
                    await _db.Set<PaymentVerification>().AddAsync(verification, ct);
                }
            }
            if (totalPaid > 0m)
            {
                replacementSale.ApplyPayment(totalPaid);
            }
        }

        // Allocate SaleExchange header first so its Id can be used for ledger references
        var exchange = SaleExchange.Create(
            _scope.TenantId,
            branchId,
            originalSale.Id,
            replacementSale.Id,
            stockReturnBranchId,
            computedReturnAmount,
            replacementGrandTotal,
            settlementAmount,
            settlementPaymentMode,
            request.Reason,
            _scope.UserId,
            now,
            deviceId,
            operationId);

        // Customer ledger postings
        if (originalSale.CustomerId is not null)
        {
            var customerId = originalSale.CustomerId.Value;
            await _ledgerService.RecordRefundCreditAsync(
                customerId, originalSale.Id, computedReturnAmount, originalSale.BranchId, businessDate, ct);
            if (replacementGrandTotal > 0m)
            {
                await _ledgerService.RecordInvoiceDebitAsync(
                    customerId, replacementSale.Id, replacementGrandTotal, branchId, businessDate, ct);
            }
            if (direction == ExchangeDirection.CustomerPayable && totalSettlementPaid > 0m)
            {
                await _ledgerService.RecordPaymentCreditAsync(
                    customerId, replacementSale.Id, totalSettlementPaid, branchId, businessDate, ct);
            }
            else if (direction == ExchangeDirection.CustomerRefundable && settlementAmount > 0m)
            {
                await _ledgerService.RecordRefundPayoutDebitAsync(
                    customerId, originalSale.Id, settlementAmount, originalSale.BranchId, businessDate, exchange.Id.ToString(), ct);
            }

            var customer = await _db.Set<Customer>().FirstAsync(c => c.Id == customerId, ct);
            customer.SubtractFromTotalPurchases(computedReturnAmount);
            if (replacementGrandTotal > 0m)
            {
                customer.AddToTotalPurchases(replacementGrandTotal);
            }
        }

        // Allocate consecutive FY invoice number for replacement sale
        var fyLabel = InvoiceNumberFormatter.FinancialYearLabel(businessDate);
        var seriesKey = $"FY{fyLabel}";
        var seq = await _sequenceAllocator.AllocateNextAsync(_scope.TenantId, branchId, seriesKey, ct);
        var replacementInvoiceNumber = InvoiceNumberFormatter.FormatFyConsecutive(branch.Code, fyLabel, seq);
        typeof(Sale).GetProperty(nameof(Sale.InvoiceNumber))!.SetValue(replacementSale, replacementInvoiceNumber);

        var isOfflineSync = _clientContext?.IsOfflineSync == true;
        foreach (var (item, line, deduction) in pendingDiscrepancies)
        {
            var discrepancy = PendingStockDiscrepancy.Create(
                _scope.TenantId,
                branchId,
                replacementSale.Id,
                item.Id,
                replacementInvoiceNumber,
                line.ProductId,
                line.ProductVariantId,
                line.Qty,
                deduction.AvailableQtyBefore,
                deduction.UnitCost,
                isOfflineSync,
                _scope.UserId,
                now,
                deviceId,
                operationId);
            await _db.Set<PendingStockDiscrepancy>().AddAsync(discrepancy, ct);
        }

        // Allocate computedReturnAmount with the exact same largest-remainder allocator used by CreditNoteTaxAllocator.
        var returnWeights = linesToReturn
            .Select(l => Math.Max(0m, l.Taxable + l.Cgst + l.Sgst + l.Igst))
            .ToArray();
        var exchangeLineShares = Muhaasib.Application.Sales.CreditNotes.CreditNoteTaxAllocator
            .AllocatePaiseShares(computedReturnAmount, returnWeights);
        for (var i = 0; i < linesToReturn.Count; i++)
        {
            var item = linesToReturn[i];
            var exItem = SaleExchangeItem.Create(
                _scope.TenantId,
                exchange.Id,
                item.Id,
                item.ProductId,
                item.Qty,
                exchangeLineShares[i],
                damagedItemIdSet.Contains(item.Id));
            exchange.AddItem(exItem);
            await _db.Set<SaleExchangeItem>().AddAsync(exItem, ct);
        }

        await _db.Set<SaleExchange>().AddAsync(exchange, ct);

        var creditNote = await Muhaasib.Application.Sales.CreditNotes.CreditNoteTaxAllocator.IssueLinkedCreditNoteAsync(
            _db,
            _sequenceAllocator,
            _scope.TenantId,
            originalSale.BranchId,
            originalSale,
            linesToReturn,
            damagedItemIdSet,
            computedReturnAmount,
            request.Reason,
            _scope.UserId,
            businessDate,
            now,
            ct,
            saleExchangeId: exchange.Id,
            deviceId: deviceId,
            operationId: operationId);

        await _creditLimitChecker.RecordAuditAsync(branchId, replacementSale.Id, replacementInvoiceNumber, creditLimitCheck, ct);

        await _audit.WriteAsync(
            branchId,
            "sale.exchanged",
            "SaleExchange",
            exchange.Id.ToString(),
            new
            {
                originalSaleId = originalSale.Id,
                originalInvoiceNumber = originalSale.InvoiceNumber,
                replacementSaleId = replacementSale.Id,
                replacementInvoiceNumber,
                creditNoteId = creditNote.Id,
                creditNoteNumber = creditNote.CreditNoteNumber,
                returnAmount = computedReturnAmount,
                replacementAmount = replacementGrandTotal,
                netDifference,
                direction,
                settlementAmount,
                settlementPaymentMode,
                isWholeSaleReturned,
                damagedLineIds = damagedItemIdSet,
                creditLimitBreachMode = creditLimitCheck.EffectiveMode,
                creditLimitApprovalRequestId = creditLimitCheck.ApprovalRequestId,
                request.Reason
            },
            ct);

        await _db.SaveChangesAsync(ct);

        return new ExchangeSaleResult(
            exchange.Id,
            originalSale.Id,
            originalSale.InvoiceNumber,
            replacementSale.Id,
            replacementInvoiceNumber,
            computedReturnAmount,
            replacementGrandTotal,
            netDifference,
            direction,
            settlementAmount,
            settlementPaymentMode,
            isWholeSaleReturned,
            now,
            creditLimitCheck.Warning);
    }

    private async Task EnsureLiveRefundPermissionAtBranchAsync(Guid targetBranchId, CancellationToken ct)
    {
        var assignedRoles = await (
            from a in _db.Set<UserRoleAssignment>().IgnoreQueryFilters()
            join r in _db.Set<Role>().IgnoreQueryFilters() on a.RoleId equals r.Id
            join b in _db.Set<Branch>().IgnoreQueryFilters() on a.BranchId equals b.Id into branchGroup
            from b in branchGroup.DefaultIfEmpty()
            where a.UserId == _scope.UserId && r.TenantId == _scope.TenantId
            select new { r.Id, r.IsOwner, BranchId = (Guid?)b.Id }
        ).Distinct().ToListAsync(ct);

        if (assignedRoles.Any(r => r.IsOwner && r.BranchId == null))
        {
            return;
        }

        var roleIds = assignedRoles
            .Where(r => r.BranchId == null || r.BranchId == targetBranchId)
            .Select(r => r.Id)
            .Distinct()
            .ToList();

        var hasRefundPermission = roleIds.Count > 0 && await _db.Set<RolePermission>().IgnoreQueryFilters()
            .AnyAsync(rp => roleIds.Contains(rp.RoleId) && rp.PermissionCode == "sales:refund", ct);

        if (!hasRefundPermission)
        {
            throw new DomainException("forbidden",
                "Missing required permission (live check) at return branch: sales:refund");
        }
    }
}
