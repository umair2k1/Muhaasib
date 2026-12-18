using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Identity;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tax;

namespace Muhaasib.Application.Sales.Checkout;

public class CheckoutHandler : IRequestHandler<CheckoutCommand, CheckoutResult>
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

    public CheckoutHandler(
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

    public async Task<CheckoutResult> Handle(CheckoutCommand request, CancellationToken ct)
    {
        var branchId = _branchContext.CurrentBranchId
            ?? throw new DomainValidationException("branch_context_required", "Branch context is required for checkout.");
        var saleDate = _clock.UtcNow;
        var businessDate = _clock.BusinessDate;

        // Step 2: Resolve pricing for every line (server-side, ignoring client totals)
        var resolvedLines = new List<ResolvedCartLine>();
        foreach (var line in request.Lines)
        {
            resolvedLines.Add(await _pricingResolver.ResolveAsync(branchId, line, ct));
        }

        var chargeableLines = resolvedLines.Where(l => !l.IsGift).ToList();
        var subtotal = chargeableLines.Sum(l => l.NetLineTotal > 0m || l.DiscountAmount > 0m ? l.NetLineTotal : l.PricePerUnit * l.Qty);
        var taxableBeforeDiscount = chargeableLines.Sum(l => l.LineTaxable);
        var cgstBeforeDiscount = chargeableLines.Sum(l => l.LineCgst);
        var sgstBeforeDiscount = chargeableLines.Sum(l => l.LineSgst);
        // Discount application
        decimal totalTaxable = taxableBeforeDiscount;
        decimal totalCgst = cgstBeforeDiscount;
        decimal totalSgst = sgstBeforeDiscount;
        if (request.InvoiceDiscount > 0)
        {
            var beforeAgg = new LineTax(taxableBeforeDiscount, cgstBeforeDiscount, sgstBeforeDiscount);
            var afterAgg = DiscountEngine.ApplyProportionalDiscount(beforeAgg, subtotal, request.InvoiceDiscount);
            totalTaxable = afterAgg.Taxable;
            totalCgst = afterAgg.Cgst;
            totalSgst = afterAgg.Sgst;
        }
        var grandTotal = Money.Round2(subtotal - request.InvoiceDiscount);

        // Step 2b: Enforce wholesale tier permission, MSP floor, and per-worker discount limits (req §5.2, §4.4)
        var (belowMspApprovalId, excessDiscountApprovalId) = await ValidatePricingAndApprovalsAsync(
            request, chargeableLines, subtotal, ct);

        // Step 3: Credit validation
        Guid? customerId = request.CustomerId;
        var requestedPaid = request.Payments.Sum(p => p.Amount);
        if (grandTotal == 0 && requestedPaid > 0)
        {
            throw new DomainValidationException("payment_exceeds_balance", "Payment amount cannot exceed grand total of 0.");
        }
        var newCreditAmount = Math.Max(0, grandTotal - requestedPaid);
        if (customerId is not null && request.InvoiceType == InvoiceType.TaxInvoice)
        {
            await _creditLimitChecker.CheckAsync(customerId.Value, newCreditAmount, ct);
        }

        var branch = await LocationTypeResolver.EnsurePosCheckoutAllowedAsync(_db, _scope.TenantId, branchId, ct);

        // Step 1: Create the sale header
        var customerName = request.WalkInCustomerName ?? "Walk-in Customer";
        string? customerGstin = null;
        if (customerId is not null)
        {
            var customerEntity = await _db.Set<Customer>().AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId.Value, ct);
            if (customerEntity != null)
            {
                customerName = customerEntity.Name;
                customerGstin = customerEntity.Gstin;
            }
        }

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;

        var isTaxInvoice = string.IsNullOrWhiteSpace(request.InvoiceType) || request.InvoiceType.Equals(InvoiceType.TaxInvoice, StringComparison.OrdinalIgnoreCase);

        // Offline duplicate detection (req §17.6): same customer + same product from a different device
        // in the same shop within a conservative recent window requires explicit owner resolution.
        // Nothing is auto-merged or deleted; an approved OfflineDuplicateSale override allows the sync.
        string? offlineDuplicateOverrideApprovalId = null;
        if (_clientContext?.IsOfflineSync == true
            && isTaxInvoice
            && customerId is not null
            && !string.IsNullOrWhiteSpace(deviceId))
        {
            var requestedProductIds = resolvedLines
                .Where(l => l.ProductId != Guid.Empty)
                .Select(l => (Guid?)l.ProductId)
                .Distinct()
                .ToList();
            if (requestedProductIds.Count > 0)
            {
                var duplicateWindowStart = saleDate.AddHours(-24);
                var duplicate = await (
                    from s in _db.Set<Sale>().AsNoTracking()
                    join i in _db.Set<SaleItem>().AsNoTracking() on s.Id equals i.SaleId
                    where s.TenantId == _scope.TenantId
                        && s.BranchId == branchId
                        && s.CustomerId == customerId
                        && s.InvoiceType == InvoiceType.TaxInvoice
                        && s.Status != SaleStatus.Voided
                        && s.DeviceId != null
                        && s.DeviceId != deviceId
                        && s.SaleDate >= duplicateWindowStart
                        && i.TenantId == _scope.TenantId
                        && i.ProductId != null
                        && requestedProductIds.Contains(i.ProductId)
                    orderby s.SaleDate descending
                    select new { s.InvoiceNumber, s.DeviceId }
                ).FirstOrDefaultAsync(ct);

                if (duplicate is not null)
                {
                    var approvals = string.IsNullOrWhiteSpace(operationId) || operationId.Length > 100
                        ? new List<(Guid Id, string Decision)>()
                        : await _db.Set<ApprovalRequest>()
                            .IgnoreQueryFilters()
                            .AsNoTracking()
                            .Where(a => a.TenantId == _scope.TenantId
                                && a.OperationType == ApprovalOperationTypes.OfflineDuplicateSale
                                && a.EntityId == operationId)
                            .OrderByDescending(a => a.RequestedAt)
                            .Select(a => new ValueTuple<Guid, string>(a.Id, a.Decision))
                            .ToListAsync(ct);

                    var approved = approvals.FirstOrDefault(a => a.Item2 == ApprovalDecision.Approved);
                    if (approved.Item1 == Guid.Empty)
                    {
                        var pending = approvals.FirstOrDefault(a => a.Item2 == ApprovalDecision.Pending);
                        var actionHint = pending.Item1 != Guid.Empty
                            ? "Owner review request " + pending.Item1 + " is pending."
                            : "Owner review (" + ApprovalOperationTypes.OfflineDuplicateSale + ") is required before this operation can sync.";
                        throw new DomainValidationException(
                            "offline_duplicate_sale_suspected",
                            "A similar sale for this customer and product was already recorded from device '" + duplicate.DeviceId +
                            "' in this shop within the last 24 hours (invoice " + duplicate.InvoiceNumber +
                            "). Nothing was auto-merged or deleted; " + actionHint);
                    }
                    offlineDuplicateOverrideApprovalId = approved.Item1.ToString();
                }
            }
        }

        var placeholderInvoice = Guid.NewGuid().ToString("N");
        var sale = isTaxInvoice
            ? Sale.CreateTaxInvoice(
                _scope.TenantId, branchId, placeholderInvoice, saleDate, customerId, customerName, customerGstin,
                totalTaxable, totalCgst, totalSgst, grandTotal, request.InvoiceDiscount, 0m,
                null, null, request.Description, _scope.UserId, saleDate, deviceId, operationId)
            : Sale.CreateEstimate(
                _scope.TenantId, branchId, placeholderInvoice, saleDate, customerId, customerName, customerGstin,
                totalTaxable, totalCgst, totalSgst, grandTotal, request.InvoiceDiscount, 0m,
                null, null, request.Description, _scope.UserId, saleDate, deviceId, operationId);

        if (belowMspApprovalId.HasValue || excessDiscountApprovalId.HasValue)
        {
            sale.AttachPricingApprovals(belowMspApprovalId, excessDiscountApprovalId);
        }

        await _db.Set<Sale>().AddAsync(sale, ct);
        // Corrected ordering (fixes Guid.Empty issue):
        // Create SaleItem entities FIRST so we have their real IDs client-side before stock/IMEI reservation
        var itemsWithLines = new List<(SaleItem Item, ResolvedCartLine Line)>();
        foreach (var line in resolvedLines)
        {
            var serialCount = line.SerialUnits?.Count ?? 0;
            var serialStatus = !isTaxInvoice
                ? SerialRegistrationStatus.NotRequired
                : serialCount >= line.Qty
                    ? SerialRegistrationStatus.Registered
                    : line.IsSerialized
                        ? SerialRegistrationStatus.AwaitingRegistration
                        : serialCount > 0
                            ? SerialRegistrationStatus.Registered
                            : SerialRegistrationStatus.NotRequired;

            var item = SaleItem.Create(
                _scope.TenantId, sale.Id, line.ProductId, line.ProductName,
                line.Category, line.Qty, line.PricePerUnit, line.PurchasePriceSnapshot, line.HsnCode,
                line.IsGift, line.LineTaxable, line.LineCgst, line.LineSgst, line.Imei,
                line.ProductVariantId, line.PriceTier, serialStatus,
                listPricePerUnit: line.ListPricePerUnit > 0m ? line.ListPricePerUnit : line.StandardPricePerUnit,
                discountAmount: line.DiscountAmount,
                discountPercent: line.DiscountPercent);

            sale.AddItem(item);
            await _db.Set<SaleItem>().AddAsync(item, ct);
            itemsWithLines.Add((item, line));
        }

        // Step 5: Stock, IMEI & Warranty registration (skipped entirely for Estimate per P-517)
        var pendingDiscrepancyDrafts = new List<(SaleItem Item, ResolvedCartLine Line, StockDeductionResult Deduction)>();
        if (request.InvoiceType == InvoiceType.TaxInvoice)
        {
            foreach (var (item, line) in itemsWithLines)
            {
                // Decrement stock for sold items, clamping at 0 and recording a pending discrepancy if short (req §5.7, §17.6)
                var deduction = await _stockService.DeductStockOrClampAsync(
                    branchId, line.ProductId, line.Qty,
                    MovementType.Sale, "Sale", sale.Id.ToString(), ct,
                    line.ProductVariantId, allowProductLevelFallback: true);

                if (deduction.ShortageQty > 0)
                {
                    pendingDiscrepancyDrafts.Add((item, line, deduction));
                }

                var serialUnits = line.SerialUnits ?? Array.Empty<ResolvedSerialUnit>();
                foreach (var unit in serialUnits)
                {
                    await _stockService.SellImeiAsync(unit.ImeiRowId, sale.Id, item.Id, ct);
                }

                if (line.IsSerialized || line.WarrantyMonths is > 0)
                {
                    for (var unitIdx = 0; unitIdx < line.Qty; unitIdx++)
                    {
                        var serialUnit = unitIdx < serialUnits.Count ? serialUnits[unitIdx] : null;
                        var registration = WarrantyRegistration.Create(
                            _scope.TenantId,
                            branchId,
                            sale.Id,
                            item.Id,
                            unitIdx + 1,
                            line.ProductId,
                            line.ProductVariantId,
                            customerId,
                            customerName,
                            line.IsSerialized,
                            line.WarrantyMonths,
                            line.RequiresSerialForWarranty,
                            serialUnit?.SerialNumber,
                            serialUnit?.ImeiRowId,
                            _scope.UserId,
                            businessDate,
                            saleDate);

                        await _db.Set<WarrantyRegistration>().AddAsync(registration, ct);
                    }
                }
            }
        }

        // Step 8: Payments & ledger
        var (payments, totalPaid) = PaymentComposer.Compose(
            _scope.TenantId, sale.Id, request.Payments, businessDate, _scope.UserId, deviceId, operationId);

        foreach (var payment in payments)
        {
            await _db.Set<CustomerPayment>().AddAsync(payment, ct);
        }

        if (totalPaid > 0)
        {
            sale.ApplyPayment(totalPaid);
        }

        if (customerId is not null && request.InvoiceType == InvoiceType.TaxInvoice)
        {
            await _ledgerService.RecordInvoiceDebitAsync(customerId.Value, sale.Id, grandTotal, branchId, businessDate, ct);
            if (totalPaid > 0)
            {
                await _ledgerService.RecordPaymentCreditAsync(customerId.Value, sale.Id, totalPaid, branchId, businessDate, ct);
            }

            var customer = await _db.Set<Customer>().FirstAsync(c => c.Id == customerId.Value, ct);
            customer.AddToTotalPurchases(grandTotal);
        }

        // Step 9: Reserve invoice sequence immediately before commit
        // DECISIONS D-07: Estimate uses separate series_key ("EST-FYxx-xx") so tax invoice consecutive series is never burned/gapped
        var fyLabel = InvoiceNumberFormatter.FinancialYearLabel(businessDate);
        var seriesKey = request.InvoiceType == InvoiceType.TaxInvoice
            ? $"FY{fyLabel}"
            : $"EST-FY{fyLabel}";
        var seq = await _sequenceAllocator.AllocateNextAsync(_scope.TenantId, branchId, seriesKey, ct);
        var invoiceNumber = request.InvoiceType == InvoiceType.TaxInvoice
            ? InvoiceNumberFormatter.FormatFyConsecutive(branch.Code, fyLabel, seq)
            : InvoiceNumberFormatter.FormatEstimate(branch.Code, fyLabel, seq);
        typeof(Sale).GetProperty(nameof(Sale.InvoiceNumber))!.SetValue(sale, invoiceNumber);

        // Step 9b: Create linked pending stock discrepancy records for any zero/short-stock lines (req §5.7, §17.6)
        var isOfflineSync = _clientContext?.IsOfflineSync == true;
        var createdDiscrepancies = new List<CheckoutStockDiscrepancyDto>();
        foreach (var (item, line, deduction) in pendingDiscrepancyDrafts)
        {
            var discrepancy = PendingStockDiscrepancy.Create(
                _scope.TenantId,
                branchId,
                sale.Id,
                item.Id,
                invoiceNumber,
                line.ProductId,
                line.ProductVariantId,
                line.Qty,
                deduction.AvailableQtyBefore,
                deduction.UnitCost,
                isOfflineSync,
                _scope.UserId,
                saleDate,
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
                    saleId = sale.Id,
                    saleItemId = item.Id,
                    invoiceNumber,
                    productId = line.ProductId,
                    productVariantId = line.ProductVariantId,
                    requestedQty = line.Qty,
                    availableQtyBeforeSale = deduction.AvailableQtyBefore,
                    shortageQty = deduction.ShortageQty,
                    isOfflineSync
                },
                ct);
        }

        // Step 10: Audit log
        await _audit.WriteAsync(
            branchId,
            "sale.checkout",
            "Sale",
            sale.Id.ToString(),
            new
            {
                invoiceNumber,
                grandTotal,
                totalPaid,
                request.InvoiceType,
                offlineDuplicateOverrideApprovalId,
                pendingStockDiscrepancyCount = createdDiscrepancies.Count
            },
            ct);

        await _db.SaveChangesAsync(ct);

        return new CheckoutResult(
            sale.Id,
            invoiceNumber,
            grandTotal,
            totalPaid,
            Math.Max(0, grandTotal - totalPaid),
            saleDate,
            HasStockDiscrepancies: createdDiscrepancies.Count > 0,
            PendingStockDiscrepancies: createdDiscrepancies);
    }

    private async Task<(Guid? BelowMspApprovalId, Guid? ExcessDiscountApprovalId)> ValidatePricingAndApprovalsAsync(
        CheckoutCommand request,
        IReadOnlyList<ResolvedCartLine> chargeableLines,
        decimal subtotal,
        CancellationToken ct)
    {
        var hasWholesale = chargeableLines.Any(l => l.PriceTier == PriceTier.Wholesale);
        var mspLines = chargeableLines.Where(l => l.MinimumSellingPrice.HasValue).ToList();
        var lineDiscountTotal = chargeableLines.Sum(l =>
        {
            var effectiveLineTotal = l.NetLineTotal > 0m || l.DiscountAmount > 0m ? l.NetLineTotal : l.PricePerUnit * l.Qty;
            return Math.Max(0m, (l.StandardPricePerUnit * l.Qty) - effectiveLineTotal);
        });
        var totalDiscountAmount = Money.Round2(lineDiscountTotal + request.InvoiceDiscount);

        if (!hasWholesale && mspLines.Count == 0 && totalDiscountAmount <= 0m)
        {
            return (null, null);
        }

        var access = await UserAccessLoader.LoadAsync(_db, _scope.UserId, _scope.TenantId, ct);
        var hasLiveRoles = access.AllBranches || access.Permissions.Count > 0;
        var isOwner = hasLiveRoles ? access.IsOwner : _scope.IsOwner;
        var permissions = hasLiveRoles ? access.Permissions : null;

        bool HasPerm(string code) =>
            isOwner || (permissions != null ? permissions.Contains(code) : _scope.HasPermission(code));

        if (hasWholesale && !HasPerm(PermissionCatalog.SalesWholesaleApply))
        {
            throw new DomainException("forbidden", "You do not have permission to apply wholesale pricing.");
        }

        if (isOwner)
        {
            return (null, null);
        }

        Guid? belowMspApprovalId = null;
        var belowMspLines = new List<ResolvedCartLine>();
        var lowestBelowMspUnitPrice = decimal.MaxValue;
        var hasInvoiceDiscount = request.InvoiceDiscount > 0m && subtotal > 0m;

        foreach (var line in mspLines)
        {
            var msp = line.MinimumSellingPrice!.Value;
            var effectiveLineTotal = line.NetLineTotal > 0m || line.DiscountAmount > 0m
                ? line.NetLineTotal
                : line.PricePerUnit * line.Qty;
            var exactUnitPrice = line.Qty > 0 ? effectiveLineTotal / line.Qty : line.PricePerUnit;
            var effectiveUnitPrice = hasInvoiceDiscount
                ? (exactUnitPrice * (subtotal - request.InvoiceDiscount)) / subtotal
                : exactUnitPrice;

            var belowBeforeDiscount = effectiveLineTotal < msp * line.Qty;
            var belowAfterDiscount = hasInvoiceDiscount
                && (effectiveLineTotal * (subtotal - request.InvoiceDiscount)) < (msp * line.Qty * subtotal);

            if (belowBeforeDiscount || belowAfterDiscount)
            {
                belowMspLines.Add(line);
                var minUnit = Math.Min(exactUnitPrice, effectiveUnitPrice);
                if (minUnit < lowestBelowMspUnitPrice)
                {
                    lowestBelowMspUnitPrice = minUnit;
                }
            }
        }

        if (belowMspLines.Count > 0)
        {
            if (!request.BelowMspApprovalRequestId.HasValue)
            {
                throw new DomainValidationException(
                    "below_msp_approval_required",
                    "Selling below minimum selling price requires owner approval.");
            }

            belowMspApprovalId = await VerifyPricingApprovalAsync(
                request.BelowMspApprovalRequestId.Value,
                ApprovalOperationTypes.BelowMspSale,
                "below_msp_approval_required",
                approval =>
                {
                    if (!approval.RequestedValue.HasValue || lowestBelowMspUnitPrice < approval.RequestedValue.Value)
                        return false;

                    if (!Guid.TryParse(approval.EntityId, out var approvedEntityId))
                        return false;

                    if (approval.EntityType.Equals("ProductVariant", StringComparison.OrdinalIgnoreCase))
                        return belowMspLines.All(l => l.ProductVariantId == approvedEntityId);

                    if (approval.EntityType.Equals("Product", StringComparison.OrdinalIgnoreCase))
                        return belowMspLines.All(l => l.ProductId == approvedEntityId);

                    return false;
                },
                "Approved price floor or target SKU does not cover the requested below-MSP sale.",
                ct);
        }

        Guid? excessDiscountApprovalId = null;
        if (totalDiscountAmount > 0m)
        {
            var worker = await _db.Set<Muhaasib.Domain.Identity.User>()
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == _scope.UserId && u.TenantId == _scope.TenantId, ct);

            var standardSubtotal = chargeableLines.Sum(l => Math.Max(l.StandardPricePerUnit, l.PricePerUnit) * l.Qty);
            var exactDiscountPercent = standardSubtotal > 0m
                ? totalDiscountAmount * 100m / standardSubtotal
                : 0m;

            var lacksDiscountPermission = !HasPerm(PermissionCatalog.SalesDiscountApply);
            var exceedsPercent = worker?.MaxDiscountPercent.HasValue == true && exactDiscountPercent > worker.MaxDiscountPercent.Value;
            var exceedsAmount = worker?.MaxDiscountAmount.HasValue == true && totalDiscountAmount > worker.MaxDiscountAmount.Value;

            if (lacksDiscountPermission || exceedsPercent || exceedsAmount)
            {
                if (!request.ExcessDiscountApprovalRequestId.HasValue)
                {
                    throw new DomainValidationException(
                        "excess_discount_approval_required",
                        "Discount exceeds your configured limit and requires owner approval.");
                }

                excessDiscountApprovalId = await VerifyPricingApprovalAsync(
                    request.ExcessDiscountApprovalRequestId.Value,
                    ApprovalOperationTypes.ExcessDiscount,
                    "excess_discount_approval_required",
                    approval => approval.RequestedValue.HasValue && totalDiscountAmount <= approval.RequestedValue.Value,
                    "Approved discount amount is missing or does not cover the requested discount.",
                    ct);
            }
        }

        return (belowMspApprovalId, excessDiscountApprovalId);
    }

    private async Task<Guid> VerifyPricingApprovalAsync(
        Guid approvalRequestId,
        string expectedOperationType,
        string errorCode,
        Func<ApprovalRequest, bool> valuePredicate,
        string valueMismatchMessage,
        CancellationToken ct)
    {
        var approval = await _db.Set<ApprovalRequest>()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == approvalRequestId && a.TenantId == _scope.TenantId, ct);

        if (approval is null
            || approval.OperationType != expectedOperationType
            || approval.Decision != ApprovalDecision.Approved
            || approval.RequesterUserId != _scope.UserId)
        {
            throw new DomainValidationException(
                errorCode,
                $"A valid owner-approved {expectedOperationType} request for the current user is required.");
        }

        var alreadyUsed = await _db.Set<Sale>()
            .AsNoTracking()
            .AnyAsync(s => s.TenantId == _scope.TenantId
                && s.Status != SaleStatus.Voided
                && (s.BelowMspApprovalRequestId == approvalRequestId || s.ExcessDiscountApprovalRequestId == approvalRequestId), ct);

        if (alreadyUsed)
        {
            throw new DomainValidationException(
                errorCode,
                "This pricing approval request has already been used on a completed sale.");
        }

        if (!valuePredicate(approval))
        {
            throw new DomainValidationException(errorCode, valueMismatchMessage);
        }

        return approval.Id;
    }
}
