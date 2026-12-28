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
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.ConvertEstimate;

public class ConvertEstimateHandler : IRequestHandler<ConvertEstimateCommand, ConvertEstimateResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInventoryStockService _stockService;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly CreditLimitChecker _creditLimitChecker;
    private readonly IInvoiceSequenceAllocator _sequenceAllocator;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public ConvertEstimateHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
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
        _stockService = stockService;
        _ledgerService = ledgerService;
        _creditLimitChecker = creditLimitChecker;
        _sequenceAllocator = sequenceAllocator;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<ConvertEstimateResult> Handle(ConvertEstimateCommand request, CancellationToken ct)
    {
        var branchId = _branchContext.CurrentBranchId
            ?? throw new DomainValidationException("branch_context_required", "Branch context is required.");

        // Step 2: load estimate, verify type/tenant/branch access
        var estimate = await _db.Set<Sale>()
            .Include(s => s.Items)
            .FirstOrDefaultAsync(s => s.Id == request.EstimateId, ct)
            ?? throw new DomainValidationException("estimate_not_found", "Estimate not found.");

        if (!InvoiceType.IsQuote(estimate.InvoiceType))
            throw new DomainValidationException("not_an_estimate", "Sale is not an estimate or quotation.");
        if (estimate.LinkedTaxInvoiceId is not null)
            throw new DomainValidationException("estimate_already_converted", "This estimate has already been converted.");
        if (estimate.Status != SaleStatus.Active)
            throw new DomainValidationException("sale_not_active", "Cannot convert a non-active estimate or quotation.");
        if (estimate.BranchId != branchId)
            throw new DomainValidationException("branch_mismatch", "Estimate belongs to a different branch.");

        var branch = await LocationTypeResolver.EnsurePosCheckoutAllowedAsync(_db, _scope.TenantId, branchId, ct);

        // Step 3: verify current IMEI availability for serialized lines.
        // Non-serialized zero/short-stock lines are allowed per req §5.7 and clamped at 0 with a PendingStockDiscrepancy.
        foreach (var item in estimate.Items.Where(i => i.ProductId.HasValue))
        {
            var itemSerials = ParseEstimateSerials(item.Imei);
            foreach (var serial in itemSerials)
            {
                await _stockService.LoadImeiForSaleAsync(branchId, serial, ct); // throws if unavailable / sold
            }
        }

        // Step 4: credit validation if applicable
        var requestedPaid = request.Payments.Sum(p => p.Amount);
        var newCreditAmount = Math.Max(0, estimate.GrandTotal - requestedPaid);
        var creditLimitCheck = CreditLimitCheckResult.None;
        if (estimate.CustomerId is not null)
        {
            creditLimitCheck = await _creditLimitChecker.CheckAsync(
                estimate.CustomerId.Value, newCreditAmount, request.CreditLimitApprovalRequestId, ct);
        }

        // Step 5: reserve new tax invoice number
        var now = _clock.UtcNow;
        var businessDate = _clock.BusinessDate;
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;
        var isOfflineSync = _clientContext?.IsOfflineSync == true;

        await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, branchId, businessDate, ct);
        var validatedPaymentMeta = new List<(string? Reference, string? MaskedDetails)>(request.Payments.Count);
        foreach (var requestedPayment in request.Payments)
        {
            validatedPaymentMeta.Add((
                PaymentVerification.ValidateAndNormalizeReference(requestedPayment.PaymentReference),
                PaymentVerification.ValidateAndNormalizeMaskedDetails(requestedPayment.MaskedPayerDetails)));

            if (!(isOfflineSync && PaymentVerification.IsElectronicPaymentMode(requestedPayment.PaymentMode)))
            {
                await Muhaasib.Application.Cash.CashHelper.ValidateOptionalPaymentAccountAsync(
                    _db, _scope.TenantId, requestedPayment.PaymentAccountId, requestedPayment.PaymentMode, branchId, ct);
            }
        }

        Guid? offlineClearingAccountId = null;
        if (isOfflineSync && request.Payments.Any(p => p.Amount > 0m && PaymentVerification.IsElectronicPaymentMode(p.PaymentMode)))
        {
            var clearing = await Muhaasib.Application.Cash.CashHelper.EnsurePendingVerificationClearingAccountAsync(
                _db, _scope.TenantId, _scope.UserId, now, deviceId, ct);
            offlineClearingAccountId = clearing.Id;
        }

        var fyLabel = InvoiceNumberFormatter.FinancialYearLabel(businessDate);
        var seriesKey = $"FY{fyLabel}";
        var seq = await _sequenceAllocator.AllocateNextAsync(_scope.TenantId, branchId, seriesKey, ct);
        var invoiceNumber = InvoiceNumberFormatter.FormatFyConsecutive(branch.Code, fyLabel, seq);

        // Step 6/7: create the new tax invoice sale + items (copying line data from the estimate/quotation)
        var newSale = Sale.CreateTaxInvoice(
            _scope.TenantId, branchId, invoiceNumber, now,
            estimate.CustomerId, estimate.CustomerName, estimate.CustomerGstin,
            estimate.TotalTaxable, estimate.TotalCgst, estimate.TotalSgst,
            estimate.GrandTotal, estimate.Discount, 0m,
            null, null,
            estimate.Description, _scope.UserId, now, deviceId, operationId,
            estimate.TotalIgst, estimate.PlaceOfSupplyStateCode);

        newSale.MarkConvertedFrom(estimate.Id);
        if (creditLimitCheck.ApprovalRequestId.HasValue)
        {
            newSale.AttachCreditLimitApproval(creditLimitCheck.ApprovalRequestId.Value);
        }
        await _db.Set<Sale>().AddAsync(newSale, ct);

        var productIds = estimate.Items
            .Where(i => i.ProductId.HasValue)
            .Select(i => i.ProductId!.Value)
            .Distinct()
            .ToList();
        var productsById = productIds.Count > 0
            ? await _db.Set<Muhaasib.Domain.Catalog.Product>()
                .AsNoTracking()
                .Where(p => productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, ct)
            : new Dictionary<Guid, Muhaasib.Domain.Catalog.Product>();

        var preparedItems = new List<(SaleItem EstimateItem, SaleItem NewItem, bool IsSerialized, int? WarrantyMonths, bool RequiresSerial, string[] Serials)>();
        foreach (var item in estimate.Items)
        {
            Muhaasib.Domain.Catalog.Product? product = null;
            if (item.ProductId.HasValue)
                productsById.TryGetValue(item.ProductId.Value, out product);

            var isSerialized = product?.IsSerialized ?? false;
            var warrantyMonths = product?.WarrantyMonths;
            var requiresSerial = product?.RequiresSerialForWarranty ?? true;
            var itemSerials = ParseEstimateSerials(item.Imei);

            var serialStatus = itemSerials.Length >= item.Qty
                ? SerialRegistrationStatus.Registered
                : isSerialized
                    ? SerialRegistrationStatus.AwaitingRegistration
                    : itemSerials.Length > 0
                        ? SerialRegistrationStatus.Registered
                        : SerialRegistrationStatus.NotRequired;

            var newItem = SaleItem.Create(
                _scope.TenantId, newSale.Id, item.ProductId, item.ItemName, item.Category,
                item.Qty, item.PricePerUnit, item.PurchasePriceSnapshot, item.HsnSnapshot,
                item.IsGift, item.Taxable, item.Cgst, item.Sgst, item.Imei,
                item.ProductVariantId, item.PriceTier, serialStatus,
                listPricePerUnit: item.ListPricePerUnit,
                discountAmount: item.DiscountAmount,
                discountPercent: item.DiscountPercent,
                isSavingsSpecialPriceApplied: item.IsSavingsSpecialPriceApplied,
                savingsSpecialPriceSnapshot: item.SavingsSpecialPriceSnapshot,
                unitOfMeasureSnapshot: item.UnitOfMeasureSnapshot,
                enteredQty: item.EnteredQty,
                enteredUnit: item.EnteredUnit,
                igst: item.Igst,
                gstRateSnapshot: item.GstRateSnapshot);

            newSale.AddItem(newItem);
            await _db.Set<SaleItem>().AddAsync(newItem, ct);
            preparedItems.Add((item, newItem, isSerialized, warrantyMonths, requiresSerial, itemSerials));
        }

        // Deduct stock in deterministic (ProductId, ProductVariantId) order to avoid lock-order deadlocks.
        var createdDiscrepancies = new List<CheckoutStockDiscrepancyDto>();
        foreach (var entry in preparedItems
            .Where(x => x.EstimateItem.ProductId.HasValue)
            .OrderBy(x => x.EstimateItem.ProductId!.Value)
            .ThenBy(x => x.EstimateItem.ProductVariantId ?? Guid.Empty))
        {
            var item = entry.EstimateItem;
            var newItem = entry.NewItem;
            var deduction = await _stockService.DeductStockOrClampAsync(
                branchId, item.ProductId!.Value, item.Qty,
                MovementType.Sale, "Sale", newSale.Id.ToString(), ct,
                item.ProductVariantId, allowProductLevelFallback: true);

            if (deduction.ShortageQty > 0)
            {
                var discrepancy = PendingStockDiscrepancy.Create(
                    _scope.TenantId,
                    branchId,
                    newSale.Id,
                    newItem.Id,
                    invoiceNumber,
                    item.ProductId.Value,
                    item.ProductVariantId,
                    item.Qty,
                    deduction.AvailableQtyBefore,
                    deduction.UnitCost,
                    isOfflineSync,
                    _scope.UserId,
                    now,
                    deviceId,
                    operationId);

                await _db.Set<PendingStockDiscrepancy>().AddAsync(discrepancy, ct);
                createdDiscrepancies.Add(new CheckoutStockDiscrepancyDto(
                    discrepancy.Id,
                    discrepancy.SaleItemId,
                    discrepancy.ProductId,
                    discrepancy.ProductVariantId,
                    discrepancy.RequestedQty,
                    discrepancy.AvailableQtyBeforeSale,
                    discrepancy.ShortageQty,
                    discrepancy.IsOfflineSync));

                await _audit.WriteAsync(
                    branchId,
                    "inventory.stock_discrepancy.created",
                    "PendingStockDiscrepancy",
                    discrepancy.Id.ToString(),
                    new
                    {
                        saleId = newSale.Id,
                        saleItemId = newItem.Id,
                        invoiceNumber,
                        productId = item.ProductId.Value,
                        productVariantId = item.ProductVariantId,
                        requestedQty = item.Qty,
                        availableQtyBeforeSale = deduction.AvailableQtyBefore,
                        shortageQty = deduction.ShortageQty,
                        isOfflineSync
                    },
                    ct);
            }
        }

        // Sell IMEIs in sorted row ID order after stock locks are held.
        var soldImeiIdsByItemId = new Dictionary<Guid, List<Guid>>();
        var pendingSerialSales = new List<(SaleItem NewItem, Guid ImeiRowId)>();
        foreach (var entry in preparedItems.Where(x => x.EstimateItem.ProductId.HasValue && x.Serials.Length > 0))
        {
            var list = new List<Guid>(entry.Serials.Length);
            foreach (var serial in entry.Serials)
            {
                var snapshot = await _stockService.LoadImeiForSaleAsync(branchId, serial, ct);
                pendingSerialSales.Add((entry.NewItem, snapshot.Id));
                list.Add(snapshot.Id);
            }
            soldImeiIdsByItemId[entry.NewItem.Id] = list;
        }

        foreach (var (newItem, imeiRowId) in pendingSerialSales.OrderBy(x => x.ImeiRowId))
        {
            await _stockService.SellImeiAsync(imeiRowId, newSale.Id, newItem.Id, ct);
        }

        foreach (var entry in preparedItems)
        {
            var item = entry.EstimateItem;
            if (item.ProductId.HasValue && (entry.IsSerialized || entry.WarrantyMonths is > 0))
            {
                var soldImeiIds = soldImeiIdsByItemId.GetValueOrDefault(entry.NewItem.Id);
                var warrantyUnitCount = QuantityRules.IsInteger(item.Qty) ? (int)item.Qty : 1;
                for (var unitIdx = 0; unitIdx < warrantyUnitCount; unitIdx++)
                {
                    var unitSerial = unitIdx < entry.Serials.Length ? entry.Serials[unitIdx] : null;
                    var unitImeiId = soldImeiIds is not null && unitIdx < soldImeiIds.Count ? soldImeiIds[unitIdx] : (Guid?)null;
                    var registration = WarrantyRegistration.Create(
                        _scope.TenantId,
                        branchId,
                        newSale.Id,
                        entry.NewItem.Id,
                        unitIdx + 1,
                        item.ProductId.Value,
                        item.ProductVariantId,
                        estimate.CustomerId,
                        estimate.CustomerName,
                        entry.IsSerialized,
                        entry.WarrantyMonths,
                        entry.RequiresSerial,
                        unitSerial,
                        unitImeiId,
                        _scope.UserId,
                        businessDate,
                        now);

                    await _db.Set<WarrantyRegistration>().AddAsync(registration, ct);
                }
            }
        }

        // Step 9: payments + ledger
        var (payments, totalPaid) = PaymentComposer.Compose(
            _scope.TenantId, newSale.Id, request.Payments, businessDate, _scope.UserId, deviceId, operationId,
            createdAt: now, offlineClearingAccountId: offlineClearingAccountId);

        for (var pIdx = 0; pIdx < payments.Count; pIdx++)
        {
            var p = payments[pIdx];
            var (paymentRef, maskedDetails) = validatedPaymentMeta[pIdx];
            var isPendingElectronic = offlineClearingAccountId.HasValue
                && PaymentVerification.IsElectronicPaymentMode(p.PaymentMode);

            await _db.Set<CustomerPayment>().AddAsync(p, ct);
            await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
                _db, _scope.TenantId, p.PaymentAccountId, branchId,
                isInflow: true, p.Amount, businessDate,
                "CustomerPayment", p.Id.ToString(),
                isPendingElectronic
                    ? $"Pending verification offline {p.PaymentMode} estimate conversion {newSale.InvoiceNumber}"
                    : $"Estimate conversion {newSale.InvoiceNumber}",
                _scope.UserId, deviceId, operationId, now, ct);

            if (isPendingElectronic)
            {
                var verification = PaymentVerification.CreatePending(
                    _scope.TenantId,
                    branchId,
                    p.Id,
                    newSale.Id,
                    p.PaymentMode,
                    p.Amount,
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

        if (totalPaid > 0)
        {
            newSale.ApplyPayment(totalPaid);
        }

        if (estimate.CustomerId is not null)
        {
            await _ledgerService.RecordInvoiceDebitAsync(
                estimate.CustomerId.Value, newSale.Id, estimate.GrandTotal, branchId, businessDate, ct);

            if (totalPaid > 0)
            {
                await _ledgerService.RecordPaymentCreditAsync(
                    estimate.CustomerId.Value, newSale.Id, totalPaid, branchId, businessDate, ct);
            }

            var customer = await _db.Set<Customer>().FirstAsync(c => c.Id == estimate.CustomerId.Value, ct);
            customer.AddToTotalPurchases(estimate.GrandTotal);
        }

        // Step 10: update the original estimate
        estimate.MarkConvertedToTaxInvoice(newSale.Id);

        // Step 11: audit
        await _creditLimitChecker.RecordAuditAsync(branchId, newSale.Id, invoiceNumber, creditLimitCheck, ct);

        await _audit.WriteAsync(
            branchId, "estimate.converted", "Sale", newSale.Id.ToString(),
            new
            {
                EstimateId = estimate.Id,
                invoiceNumber,
                creditLimitBreachMode = creditLimitCheck.EffectiveMode,
                creditLimitApprovalRequestId = creditLimitCheck.ApprovalRequestId
            }, ct);

        await _db.SaveChangesAsync(ct);

        return new ConvertEstimateResult(
            newSale.Id, invoiceNumber, estimate.GrandTotal, totalPaid,
            Math.Max(0, estimate.GrandTotal - totalPaid),
            HasStockDiscrepancies: createdDiscrepancies.Count > 0,
            PendingStockDiscrepancies: createdDiscrepancies,
            CreditLimitWarning: creditLimitCheck.Warning);
    }

    private static string[] ParseEstimateSerials(string? imei) =>
        string.IsNullOrWhiteSpace(imei)
            ? Array.Empty<string>()
            : imei.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
