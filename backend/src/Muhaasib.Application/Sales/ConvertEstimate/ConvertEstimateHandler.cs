using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Tenancy.LocationTypes;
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
        await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, branchId, businessDate, ct);
        foreach (var requestedPayment in request.Payments)
        {
            await Muhaasib.Application.Cash.CashHelper.ValidateOptionalPaymentAccountAsync(
                _db, _scope.TenantId, requestedPayment.PaymentAccountId, requestedPayment.PaymentMode, branchId, ct);
        }
        var fyLabel = InvoiceNumberFormatter.FinancialYearLabel(businessDate);
        var seriesKey = $"FY{fyLabel}";
        var seq = await _sequenceAllocator.AllocateNextAsync(_scope.TenantId, branchId, seriesKey, ct);
        var invoiceNumber = InvoiceNumberFormatter.FormatFyConsecutive(branch.Code, fyLabel, seq);

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;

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

        var createdDiscrepancies = new List<CheckoutStockDiscrepancyDto>();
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
                igst: item.Igst,
                gstRateSnapshot: item.GstRateSnapshot);

            newSale.AddItem(newItem);
            await _db.Set<SaleItem>().AddAsync(newItem, ct);

            var soldImeiIds = new List<Guid>();
            if (item.ProductId.HasValue)
            {
                var deduction = await _stockService.DeductStockOrClampAsync(
                    branchId, item.ProductId!.Value, item.Qty,
                    MovementType.Sale, "Sale", newSale.Id.ToString(), ct,
                    item.ProductVariantId, allowProductLevelFallback: true);

                if (deduction.ShortageQty > 0)
                {
                    var isOfflineSync = _clientContext?.IsOfflineSync == true;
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

                foreach (var serial in itemSerials)
                {
                    var snapshot = await _stockService.LoadImeiForSaleAsync(branchId, serial, ct);
                    await _stockService.SellImeiAsync(snapshot.Id, newSale.Id, newItem.Id, ct);
                    soldImeiIds.Add(snapshot.Id);
                }
            }

            if (item.ProductId.HasValue && (isSerialized || warrantyMonths is > 0))
            {
                for (var unitIdx = 0; unitIdx < item.Qty; unitIdx++)
                {
                    var unitSerial = unitIdx < itemSerials.Length ? itemSerials[unitIdx] : null;
                    var unitImeiId = unitIdx < soldImeiIds.Count ? soldImeiIds[unitIdx] : (Guid?)null;
                    var registration = WarrantyRegistration.Create(
                        _scope.TenantId,
                        branchId,
                        newSale.Id,
                        newItem.Id,
                        unitIdx + 1,
                        item.ProductId.Value,
                        item.ProductVariantId,
                        estimate.CustomerId,
                        estimate.CustomerName,
                        isSerialized,
                        warrantyMonths,
                        requiresSerial,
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
            _scope.TenantId, newSale.Id, request.Payments, businessDate, _scope.UserId, deviceId, operationId);

        foreach (var p in payments)
        {
            await _db.Set<CustomerPayment>().AddAsync(p, ct);
            await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
                _db, _scope.TenantId, p.PaymentAccountId, branchId,
                isInflow: true, p.Amount, businessDate,
                "CustomerPayment", p.Id.ToString(), $"Estimate conversion {newSale.InvoiceNumber}",
                _scope.UserId, deviceId, operationId, now, ct);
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
