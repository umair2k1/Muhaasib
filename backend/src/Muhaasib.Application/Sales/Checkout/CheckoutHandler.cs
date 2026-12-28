using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Identity;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Savings;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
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

        await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, branchId, businessDate, ct);

        // Step 1b: Resolve document type, branch GSTIN / place of supply, and active customer savings-scheme membership (req §6.3, §8)
        var invoiceType = InvoiceType.Normalize(request.InvoiceType);
        var isCompletedSale = InvoiceType.IsCompletedSale(invoiceType);
        var isBillOfSupply = invoiceType == InvoiceType.BillOfSupply;
        var isCashMemo = invoiceType == InvoiceType.CashMemo;
        var isTaxInvoice = invoiceType == InvoiceType.TaxInvoice;

        var branch = await LocationTypeResolver.EnsurePosCheckoutAllowedAsync(_db, _scope.TenantId, branchId, ct);

        string? customerGstinForSupply = null;
        string? customerNameForSupply = request.WalkInCustomerName ?? "Walk-in Customer";
        if (request.CustomerId.HasValue)
        {
            var customerLookup = await _db.Set<Customer>().AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == request.CustomerId.Value, ct)
                ?? throw new DomainValidationException("customer_not_found", $"Customer '{request.CustomerId.Value}' not found.");
            customerNameForSupply = customerLookup.Name;
            customerGstinForSupply = customerLookup.Gstin;
        }

        var (placeOfSupplyStateCode, isInterState) = GstSupplyContext.Resolve(
            branch.Gstin,
            customerGstinForSupply,
            request.PlaceOfSupplyStateCode);

        CustomerSavingsAccount? savingsAccount = null;
        if (request.CustomerId.HasValue)
        {
            // Read without tracking for PricingResolver; if redeeming savings we lock FOR UPDATE
            // and reload tracked below so xmin/status stay fresh under ReadCommitted.
            savingsAccount = await _db.Set<CustomerSavingsAccount>()
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId
                    && a.CustomerId == request.CustomerId.Value
                    && a.Status == SavingsAccountStatus.Active, ct);
        }

        // Step 2: Resolve pricing for every line (server-side, ignoring client totals)
        var resolvedLines = new List<ResolvedCartLine>();
        foreach (var line in request.Lines)
        {
            resolvedLines.Add(await _pricingResolver.ResolveAsync(
                branchId, line, ct,
                isSavingsSchemeCustomer: savingsAccount is not null,
                isInterState: isInterState,
                forceExempt: isBillOfSupply));
        }

        var chargeableLines = resolvedLines.Where(l => !l.IsGift).ToList();
        var subtotal = chargeableLines.Sum(l => l.NetLineTotal > 0m || l.DiscountAmount > 0m ? l.NetLineTotal : l.PricePerUnit * l.Qty);
        if (request.InvoiceDiscount > 0m && request.InvoiceDiscountPercent is > 0m)
        {
            throw new DomainValidationException(
                "invalid_invoice_discount",
                "Specify either InvoiceDiscount or InvoiceDiscountPercent, not both.");
        }
        if (request.InvoiceDiscountPercent is < 0m or > 100m)
        {
            throw new DomainValidationException(
                "invalid_invoice_discount",
                "InvoiceDiscountPercent must be between 0 and 100.");
        }
        if (request.InvoiceDiscountPercent.HasValue && decimal.Round(request.InvoiceDiscountPercent.Value, 2) != request.InvoiceDiscountPercent.Value)
        {
            throw new DomainValidationException(
                "invalid_invoice_discount",
                "InvoiceDiscountPercent cannot have more than 2 decimal places.");
        }
        var effectiveInvoiceDiscount = request.InvoiceDiscountPercent is > 0m
            ? Money.Round2(subtotal * request.InvoiceDiscountPercent.Value / 100m)
            : Money.Round2(request.InvoiceDiscount);
        var taxableBeforeDiscount = chargeableLines.Sum(l => l.LineTaxable);
        var cgstBeforeDiscount = chargeableLines.Sum(l => l.LineCgst);
        var sgstBeforeDiscount = chargeableLines.Sum(l => l.LineSgst);
        var igstBeforeDiscount = chargeableLines.Sum(l => l.LineIgst);

        var savingsRedemptionAmount = Money.Round2(
            request.Payments
                .Where(p => string.Equals(p.PaymentMode?.Trim(), PaymentMode.SavingsRedemption, StringComparison.OrdinalIgnoreCase))
                .Sum(p => p.Amount));

        // Strict monotonic row-lock order under ReadCommitted (after PricingResolver so locks are
        // never held during catalog reads): daily_cash_sessions (FOR SHARE) -> customers ->
        // customer_savings_accounts -> approval_requests (sorted) -> branch_inventory (sorted) ->
        // inventory_cost_pools -> inventory_imeis (sorted) -> invoice_sequences.
        if (isCompletedSale && request.CustomerId.HasValue)
        {
            // Serializes credit-limit balance checks, offline duplicate detection, and total_purchases updates.
            await _db.ExecuteRawSqlAsync(
                "SELECT 1 FROM public.customers WHERE tenant_id = {0} AND id = {1} FOR UPDATE",
                new object[] { _scope.TenantId, request.CustomerId.Value },
                ct);
        }

        if (isCompletedSale && savingsRedemptionAmount > 0m && savingsAccount is not null)
        {
            // Serializes savings balance checks/redemptions and reloads fresh xmin/status after lock.
            await _db.ExecuteRawSqlAsync(
                "SELECT 1 FROM public.customer_savings_accounts WHERE tenant_id = {0} AND id = {1} FOR UPDATE",
                new object[] { _scope.TenantId, savingsAccount.Id },
                ct);
            savingsAccount = await _db.Set<CustomerSavingsAccount>()
                .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId
                    && a.Id == savingsAccount.Id
                    && a.Status == SavingsAccountStatus.Active, ct)
                ?? throw new DomainValidationException(
                    "savings_account_not_found",
                    "Customer does not have an active savings-scheme account.");
        }

        var approvalIdsToLock = new[]
        {
            request.SavingsStackOverrideApprovalRequestId,
            request.BelowMspApprovalRequestId,
            request.ExcessDiscountApprovalRequestId,
            request.CreditLimitApprovalRequestId
        }
        .Where(id => id.HasValue && id.Value != Guid.Empty)
        .Select(id => id!.Value)
        .Distinct()
        .OrderBy(id => id)
        .ToArray();

        foreach (var approvalId in approvalIdsToLock)
        {
            // Prevents concurrent single-use approval reuse under ReadCommitted without schema changes.
            await _db.ExecuteRawSqlAsync(
                "SELECT 1 FROM public.approval_requests WHERE tenant_id = {0} AND id = {1} FOR UPDATE",
                new object[] { _scope.TenantId, approvalId },
                ct);
        }

        // Step 2a: Savings-scheme 5% discount benefit & non-stackable enforcement (req §8.3)
        var hasSpecialPriceLine = chargeableLines.Any(l => l.IsSavingsSpecialPriceApplied);
        decimal savingsBenefitDiscountAmount = 0m;
        decimal savingsBenefitPercent = 0m;
        Guid? savingsStackOverrideApprovalId = null;

        if (request.ApplySavingsDiscount && !request.CustomerId.HasValue)
        {
            throw new DomainValidationException(
                "savings_benefit_requires_customer",
                "Customer selection is required to apply the savings-scheme discount benefit.");
        }
        if (request.ApplySavingsDiscount && savingsAccount is null)
        {
            throw new DomainValidationException(
                "savings_account_not_found",
                "Customer is not actively enrolled in the savings scheme.");
        }

        if (savingsAccount is not null && (request.ApplySavingsDiscount || hasSpecialPriceLine))
        {
            var policy = await SavingsHelper.LoadPolicyAsync(_db, _scope.TenantId, ct);
            var hasWholesaleLine = chargeableLines.Any(l => l.PriceTier == PriceTier.Wholesale);
            var hasExchangeLine = chargeableLines.Any(l => l.PriceTier == PriceTier.Exchange);
            var hasLineDiscount = chargeableLines.Any(l => l.DiscountAmount > 0m || l.DiscountPercent > 0m);
            var hasPriceReductionOverride = chargeableLines.Any(l =>
            {
                if (!l.OverridePricePerUnit.HasValue) return false;
                var referencePrice = l.IsSavingsSpecialPriceApplied && l.SavingsSpecialPriceSnapshot.HasValue
                    ? l.SavingsSpecialPriceSnapshot.Value
                    : l.StandardPricePerUnit;
                return l.OverridePricePerUnit.Value < referencePrice;
            });
            var hasOtherDiscount = effectiveInvoiceDiscount > 0m
                || hasLineDiscount
                || hasPriceReductionOverride
                || (request.ApplySavingsDiscount && (hasWholesaleLine || hasExchangeLine || hasSpecialPriceLine));

            if (hasOtherDiscount && !policy.AllowDiscountStacking)
            {
                if (request.SavingsStackOverrideApprovalRequestId.HasValue)
                {
                    var stackApproval = await _db.Set<ApprovalRequest>()
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId
                            && a.Id == request.SavingsStackOverrideApprovalRequestId.Value, ct);

                    if (stackApproval is null
                        || stackApproval.OperationType != ApprovalOperationTypes.SavingsDiscountStackOverride
                        || stackApproval.Decision != ApprovalDecision.Approved
                        || !stackApproval.ApproverUserId.HasValue
                        || stackApproval.ApproverUserId.Value == stackApproval.RequesterUserId
                        || !await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, stackApproval.ApproverUserId.Value, ct))
                    {
                        throw new DomainValidationException(
                            "savings_discount_stacking_not_allowed",
                            "A valid owner-approved SavingsDiscountStackOverride request is required to stack savings benefits with other discounts.");
                    }

                    var callerIsOwner = await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, _scope.UserId, ct);
                    if (!callerIsOwner && stackApproval.RequesterUserId != _scope.UserId)
                    {
                        throw new DomainValidationException(
                            "savings_discount_stacking_not_allowed",
                            "The stacking override approval does not belong to the current user.");
                    }

                    var entityMatches =
                        (stackApproval.EntityType.Equals("CustomerSavingsAccount", StringComparison.OrdinalIgnoreCase)
                            && Guid.TryParse(stackApproval.EntityId, out var approvedAccId)
                            && approvedAccId == savingsAccount.Id)
                        || (stackApproval.EntityType.Equals("Customer", StringComparison.OrdinalIgnoreCase)
                            && Guid.TryParse(stackApproval.EntityId, out var approvedCustId)
                            && approvedCustId == savingsAccount.CustomerId);
                    if (!entityMatches)
                    {
                        throw new DomainValidationException(
                            "savings_discount_stacking_not_allowed",
                            "The stacking override approval does not match this savings-scheme customer.");
                    }

                    var alreadyUsed = await _db.Set<Sale>()
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .AnyAsync(s => s.TenantId == _scope.TenantId
                            && s.Status != SaleStatus.Voided
                            && s.SavingsStackOverrideApprovalRequestId == stackApproval.Id, ct);
                    if (alreadyUsed)
                    {
                        throw new DomainValidationException(
                            "savings_approval_already_used",
                            "This savings stacking override approval has already been consumed on another sale.");
                    }

                    savingsStackOverrideApprovalId = stackApproval.Id;
                }
                else
                {
                    var callerIsOwner = await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, _scope.UserId, ct);
                    if (!callerIsOwner)
                    {
                        throw new DomainValidationException(
                            "savings_discount_stacking_not_allowed",
                            "Savings-scheme benefits (5% discount or special prices) cannot stack with other discounts unless owner-approved.");
                    }
                }
            }

            if (request.ApplySavingsDiscount && policy.BenefitDiscountPercent > 0m)
            {
                var baseForBenefit = Math.Max(0m, subtotal - effectiveInvoiceDiscount);
                savingsBenefitPercent = policy.BenefitDiscountPercent;
                savingsBenefitDiscountAmount = Money.Round2(baseForBenefit * savingsBenefitPercent / 100m);
            }
        }

        // Discount application (regular invoice discount + savings-scheme benefit)
        var combinedBillDiscount = Money.Round2(effectiveInvoiceDiscount + savingsBenefitDiscountAmount);
        decimal totalTaxable = taxableBeforeDiscount;
        decimal totalCgst = isBillOfSupply ? 0m : cgstBeforeDiscount;
        decimal totalSgst = isBillOfSupply ? 0m : sgstBeforeDiscount;
        decimal totalIgst = isBillOfSupply ? 0m : igstBeforeDiscount;
        if (combinedBillDiscount > 0)
        {
            var beforeAgg = new LineTax(taxableBeforeDiscount, totalCgst, totalSgst, totalIgst);
            var afterAgg = DiscountEngine.ApplyProportionalDiscount(beforeAgg, subtotal, combinedBillDiscount, reconcileRemainder: true);
            totalTaxable = afterAgg.Taxable;
            totalCgst = isBillOfSupply ? 0m : afterAgg.Cgst;
            totalSgst = isBillOfSupply ? 0m : afterAgg.Sgst;
            totalIgst = isBillOfSupply ? 0m : afterAgg.Igst;
        }
        var grandTotal = Money.Round2(Math.Max(0m, subtotal - combinedBillDiscount));

        // Step 2b: Enforce wholesale tier permission, MSP floor, and per-worker discount limits (req §5.2, §4.4)
        var (belowMspApprovalId, excessDiscountApprovalId) = await SalePricingApprovalHelper.ValidateAsync(
            _db, _scope, chargeableLines, subtotal, effectiveInvoiceDiscount,
            request.BelowMspApprovalRequestId, request.ExcessDiscountApprovalRequestId, ct,
            savingsBenefitDiscountAmount: savingsBenefitDiscountAmount);

        // Step 2c: Validate SavingsRedemption payments against active liability balance (req §8.2, invariant 6)
        if (savingsRedemptionAmount > 0m)
        {
            if (!isCompletedSale)
            {
                throw new DomainValidationException(
                    "savings_redemption_requires_tax_invoice",
                    "Savings redemption is only allowed on completed sales, not estimates or quotations.");
            }
            if (!request.CustomerId.HasValue)
            {
                throw new DomainValidationException(
                    "savings_redemption_requires_customer",
                    "A customer is required to redeem savings against a sale.");
            }
            if (savingsAccount is null)
            {
                throw new DomainValidationException(
                    "savings_account_not_found",
                    "Customer does not have an active savings-scheme account.");
            }

            var savingsBreakdown = await SavingsHelper.ComputeBreakdownAsync(_db, _scope.TenantId, savingsAccount.Id, ct);
            if (savingsRedemptionAmount > savingsBreakdown.Balance)
            {
                throw new DomainValidationException(
                    "insufficient_savings_balance",
                    $"Savings redemption ({savingsRedemptionAmount:F2}) exceeds available savings balance ({savingsBreakdown.Balance:F2}).");
            }
        }

        // Step 3: Credit validation
        Guid? customerId = request.CustomerId;
        var requestedPaid = request.Payments.Sum(p => p.Amount);
        if (grandTotal == 0 && requestedPaid > 0)
        {
            throw new DomainValidationException("payment_exceeds_balance", "Payment amount cannot exceed grand total of 0.");
        }
        if (isCashMemo && requestedPaid < grandTotal)
        {
            throw new DomainValidationException(
                "cash_memo_requires_full_payment",
                $"Retail cash memo must be paid in full ({grandTotal:F2}). Received {requestedPaid:F2}.");
        }
        if (isCashMemo && request.DueDate.HasValue)
        {
            throw new DomainValidationException(
                "due_date_requires_tax_invoice",
                "Due dates can only be set on tax invoices or bills of supply.");
        }

        var newCreditAmount = Math.Max(0, grandTotal - requestedPaid);
        var creditLimitCheck = CreditLimitCheckResult.None;
        if (customerId is not null && isCompletedSale && !isCashMemo)
        {
            creditLimitCheck = await _creditLimitChecker.CheckAsync(
                customerId.Value, newCreditAmount, request.CreditLimitApprovalRequestId, ct);
        }

        // Step 1: Create the sale header
        var customerName = customerNameForSupply;
        string? customerGstin = customerGstinForSupply;

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;

        // Offline duplicate detection (req §17.6): same customer + same product from a different device
        // in the same shop within a conservative recent window requires explicit owner resolution.
        // Nothing is auto-merged or deleted; an approved OfflineDuplicateSale override allows the sync.
        string? offlineDuplicateOverrideApprovalId = null;
        if (_clientContext?.IsOfflineSync == true
            && isCompletedSale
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
                        && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                        && s.Status != SaleStatus.Voided
                        && (s.DeviceId == null || s.DeviceId != deviceId)
                        && (operationId == null || s.OperationId != operationId)
                        && s.SaleDate >= duplicateWindowStart
                        && i.TenantId == _scope.TenantId
                        && i.ProductId != null
                        && requestedProductIds.Contains(i.ProductId)
                    orderby s.SaleDate descending
                    select new { s.InvoiceNumber, s.DeviceId }
                ).FirstOrDefaultAsync(ct);

                if (duplicate is not null)
                {
                    var approvals = string.IsNullOrWhiteSpace(operationId) || operationId.Length > RequestAttribution.MaxAttributionLength
                        ? new List<(Guid Id, string Decision, Guid RequesterUserId, Guid? ApproverUserId)>()
                        : await _db.Set<ApprovalRequest>()
                            .IgnoreQueryFilters()
                            .AsNoTracking()
                            .Where(a => a.TenantId == _scope.TenantId
                                && a.BranchId == branchId
                                && a.OperationType == ApprovalOperationTypes.OfflineDuplicateSale
                                && a.EntityId == operationId)
                            .OrderByDescending(a => a.RequestedAt)
                            .Select(a => new ValueTuple<Guid, string, Guid, Guid?>(a.Id, a.Decision, a.RequesterUserId, a.ApproverUserId))
                            .ToListAsync(ct);

                    (Guid Id, string Decision, Guid RequesterUserId, Guid? ApproverUserId) validApproved = default;
                    foreach (var cand in approvals.Where(a => a.Item2 == ApprovalDecision.Approved))
                    {
                        if (!cand.Item4.HasValue || cand.Item4.Value == cand.Item3)
                            continue;
                        if (!await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, cand.Item4.Value, ct))
                            continue;

                        // Serialize single-use check against concurrent offline sync attempts.
                        await _db.ExecuteRawSqlAsync(
                            "SELECT 1 FROM public.approval_requests WHERE tenant_id = {0} AND id = {1} FOR UPDATE",
                            new object[] { _scope.TenantId, cand.Item1 },
                            ct);

                        var alreadyConsumed = await _db.IsOfflineDuplicateApprovalConsumedAsync(_scope.TenantId, cand.Item1, ct);
                        if (!alreadyConsumed)
                        {
                            validApproved = cand;
                            break;
                        }
                    }

                    if (validApproved.Id == Guid.Empty)
                    {
                        var anyConsumed = approvals.Any(a => a.Item2 == ApprovalDecision.Approved);
                        var pending = approvals.FirstOrDefault(a => a.Item2 == ApprovalDecision.Pending);
                        var actionHint = anyConsumed
                            ? "The existing owner approval for this operation has already been consumed; request a new " + ApprovalOperationTypes.OfflineDuplicateSale + " approval."
                            : pending.Item1 != Guid.Empty
                                ? "Owner review request " + pending.Item1 + " is pending."
                                : "Owner review (" + ApprovalOperationTypes.OfflineDuplicateSale + ") is required before this operation can sync.";
                        throw new DomainValidationException(
                            "offline_duplicate_sale_suspected",
                            "A similar sale for this customer and product was already recorded from device '" + (duplicate.DeviceId ?? "unknown") +
                            "' in this shop within the last 24 hours (invoice " + duplicate.InvoiceNumber +
                            "). Nothing was auto-merged or deleted; " + actionHint);
                    }
                    offlineDuplicateOverrideApprovalId = validApproved.Id.ToString();
                }
            }
        }

        var placeholderInvoice = Guid.NewGuid().ToString("N");
        var sale = invoiceType switch
        {
            InvoiceType.TaxInvoice => Sale.CreateTaxInvoice(
                _scope.TenantId, branchId, placeholderInvoice, saleDate, customerId, customerName, customerGstin,
                totalTaxable, totalCgst, totalSgst, grandTotal, combinedBillDiscount, 0m,
                null, null, request.Description, _scope.UserId, saleDate, deviceId, operationId,
                totalIgst, placeOfSupplyStateCode),
            InvoiceType.BillOfSupply => Sale.CreateBillOfSupply(
                _scope.TenantId, branchId, placeholderInvoice, saleDate, customerId, customerName, customerGstin,
                totalTaxable, grandTotal, combinedBillDiscount, 0m,
                null, null, request.Description, _scope.UserId, saleDate, deviceId, operationId,
                placeOfSupplyStateCode),
            InvoiceType.CashMemo => Sale.CreateCashMemo(
                _scope.TenantId, branchId, placeholderInvoice, saleDate, customerId, customerName, customerGstin,
                totalTaxable, totalCgst, totalSgst, grandTotal, combinedBillDiscount, 0m,
                null, null, request.Description, _scope.UserId, saleDate, deviceId, operationId,
                totalIgst, placeOfSupplyStateCode),
            InvoiceType.Quotation => Sale.CreateQuotation(
                _scope.TenantId, branchId, placeholderInvoice, saleDate, customerId, customerName, customerGstin,
                totalTaxable, totalCgst, totalSgst, grandTotal, combinedBillDiscount, 0m,
                null, null, request.Description, _scope.UserId, saleDate, deviceId, operationId,
                totalIgst, placeOfSupplyStateCode),
            _ => Sale.CreateEstimate(
                _scope.TenantId, branchId, placeholderInvoice, saleDate, customerId, customerName, customerGstin,
                totalTaxable, totalCgst, totalSgst, grandTotal, combinedBillDiscount, 0m,
                null, null, request.Description, _scope.UserId, saleDate, deviceId, operationId,
                totalIgst, placeOfSupplyStateCode)
        };

        if (savingsBenefitDiscountAmount > 0m || savingsStackOverrideApprovalId.HasValue)
        {
            sale.AttachSavingsBenefit(savingsBenefitDiscountAmount, savingsBenefitPercent, savingsStackOverrideApprovalId);
        }

        if (belowMspApprovalId.HasValue || excessDiscountApprovalId.HasValue)
        {
            sale.AttachPricingApprovals(belowMspApprovalId, excessDiscountApprovalId);
        }

        if (creditLimitCheck.ApprovalRequestId.HasValue)
        {
            sale.AttachCreditLimitApproval(creditLimitCheck.ApprovalRequestId.Value);
        }

        await _db.Set<Sale>().AddAsync(sale, ct);
        // Corrected ordering (fixes Guid.Empty issue):
        // Create SaleItem entities FIRST so we have their real IDs client-side before stock/IMEI reservation
        var itemsWithLines = new List<(SaleItem Item, ResolvedCartLine Line)>();
        foreach (var line in resolvedLines)
        {
            var serialCount = line.SerialUnits?.Count ?? 0;
            var serialStatus = !isCompletedSale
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
                discountPercent: line.DiscountPercent,
                isSavingsSpecialPriceApplied: line.IsSavingsSpecialPriceApplied,
                savingsSpecialPriceSnapshot: line.SavingsSpecialPriceSnapshot,
                unitOfMeasureSnapshot: line.UnitOfMeasure,
                enteredQty: line.EnteredQty,
                enteredUnit: line.EnteredUnit,
                igst: isBillOfSupply ? 0m : line.LineIgst,
                gstRateSnapshot: line.IsTaxable ? line.GstRate : 0m);

            sale.AddItem(item);
            await _db.Set<SaleItem>().AddAsync(item, ct);
            itemsWithLines.Add((item, line));
        }

        // Step 5: Stock, IMEI & Warranty registration (skipped entirely for Estimate/Quotation per P-517)
        var pendingDiscrepancyDrafts = new List<(SaleItem Item, ResolvedCartLine Line, StockDeductionResult Deduction)>();
        if (isCompletedSale)
        {
            // Lock branch_inventory rows (and update shared inventory_cost_pools) in sorted SKU order
            // so multi-line carts never deadlock across concurrent devices or shops.
            var discrepanciesByItemId = new Dictionary<Guid, StockDeductionResult>();
            foreach (var (item, line) in itemsWithLines
                .OrderBy(x => x.Line.ProductId)
                .ThenBy(x => x.Line.ProductVariantId ?? Guid.Empty))
            {
                // Decrement stock for sold items, clamping at 0 and recording a pending discrepancy if short (req §5.7, §17.6)
                var deduction = await _stockService.DeductStockOrClampAsync(
                    branchId, line.ProductId, line.Qty,
                    MovementType.Sale, "Sale", sale.Id.ToString(), ct,
                    line.ProductVariantId, allowProductLevelFallback: true);

                if (deduction.ShortageQty > 0)
                {
                    discrepanciesByItemId[item.Id] = deduction;
                }
            }

            foreach (var (item, line) in itemsWithLines)
            {
                if (discrepanciesByItemId.TryGetValue(item.Id, out var deduction))
                {
                    pendingDiscrepancyDrafts.Add((item, line, deduction));
                }
            }

            // Lock and sell IMEIs in sorted row ID order after all branch_inventory locks are held.
            foreach (var (item, unit) in itemsWithLines
                .SelectMany(x => (x.Line.SerialUnits ?? Array.Empty<ResolvedSerialUnit>()).Select(u => (x.Item, Unit: u)))
                .OrderBy(x => x.Unit.ImeiRowId))
            {
                await _stockService.SellImeiAsync(unit.ImeiRowId, sale.Id, item.Id, ct);
            }

            foreach (var (item, line) in itemsWithLines)
            {
                var serialUnits = line.SerialUnits ?? Array.Empty<ResolvedSerialUnit>();
                if (line.IsSerialized || line.WarrantyMonths is > 0)
                {
                    var warrantyUnitCount = QuantityRules.IsInteger(line.Qty) ? (int)line.Qty : 1;
                    for (var unitIdx = 0; unitIdx < warrantyUnitCount; unitIdx++)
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
        var isOfflineSync = _clientContext?.IsOfflineSync == true;
        var validatedPaymentMeta = new List<(string? Reference, string? MaskedDetails)>(request.Payments.Count);
        foreach (var requestedPayment in request.Payments)
        {
            var normalizedRef = PaymentVerification.ValidateAndNormalizeReference(requestedPayment.PaymentReference);
            var normalizedMasked = PaymentVerification.ValidateAndNormalizeMaskedDetails(requestedPayment.MaskedPayerDetails);
            validatedPaymentMeta.Add((normalizedRef, normalizedMasked));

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
                _db, _scope.TenantId, _scope.UserId, saleDate, deviceId, ct);
            offlineClearingAccountId = clearing.Id;
        }

        var (payments, totalPaid) = PaymentComposer.Compose(
            _scope.TenantId, sale.Id, request.Payments, businessDate, _scope.UserId, deviceId, operationId,
            createdAt: saleDate, offlineClearingAccountId: offlineClearingAccountId);

        var pendingVerificationCount = 0;
        for (var pIdx = 0; pIdx < payments.Count; pIdx++)
        {
            var payment = payments[pIdx];
            var (paymentRef, maskedDetails) = validatedPaymentMeta[pIdx];
            var isPendingElectronic = offlineClearingAccountId.HasValue
                && PaymentVerification.IsElectronicPaymentMode(payment.PaymentMode);

            await _db.Set<CustomerPayment>().AddAsync(payment, ct);
            await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
                _db, _scope.TenantId, payment.PaymentAccountId, branchId,
                isInflow: true, payment.Amount, businessDate,
                "CustomerPayment", payment.Id.ToString(),
                isPendingElectronic ? $"Pending verification offline {payment.PaymentMode} sale" : $"Sale {sale.InvoiceNumber}",
                _scope.UserId, deviceId, operationId, saleDate, ct);

            if (isPendingElectronic)
            {
                var verification = PaymentVerification.CreatePending(
                    _scope.TenantId,
                    branchId,
                    payment.Id,
                    sale.Id,
                    payment.PaymentMode,
                    payment.Amount,
                    offlineClearingAccountId!.Value,
                    _scope.UserId,
                    saleDate,
                    paymentRef,
                    maskedDetails,
                    deviceId,
                    operationId);
                await _db.Set<PaymentVerification>().AddAsync(verification, ct);
                pendingVerificationCount += 1;
            }
        }

        if (totalPaid > 0)
        {
            sale.ApplyPayment(totalPaid);
        }

        if (request.DueDate.HasValue)
        {
            sale.SetDueDate(request.DueDate.Value);
        }

        if (customerId is not null && isCompletedSale)
        {
            if (grandTotal > 0m)
            {
                await _ledgerService.RecordInvoiceDebitAsync(customerId.Value, sale.Id, grandTotal, branchId, businessDate, ct);
            }
            if (totalPaid > 0m)
            {
                await _ledgerService.RecordPaymentCreditAsync(customerId.Value, sale.Id, totalPaid, branchId, businessDate, ct);
            }

            if (grandTotal > 0m)
            {
                var customer = await _db.Set<Customer>().FirstAsync(c => c.Id == customerId.Value, ct);
                customer.AddToTotalPurchases(grandTotal);
            }
        }

        // Step 9: Reserve invoice sequence immediately before commit (or preserve a validated offline range number).
        // DECISIONS D-07 / O-01: Every document type uses its own FY-consecutive series so tax invoice numbering is never gapped.
        var fyLabel = InvoiceNumberFormatter.FinancialYearLabel(businessDate);
        string seriesKey;
        string invoiceNumber;
        if (!string.IsNullOrWhiteSpace(request.ReservedInvoiceNumber) && invoiceType != InvoiceType.TaxInvoice)
        {
            throw new DomainValidationException(
                "invalid_reserved_invoice_number",
                $"Reserved invoice numbers are only supported for TaxInvoice documents, not '{invoiceType}'.");
        }

        if (invoiceType == InvoiceType.TaxInvoice && !string.IsNullOrWhiteSpace(request.ReservedInvoiceNumber))
        {
            if (!InvoiceNumberRange.TryParseFyConsecutive(
                    request.ReservedInvoiceNumber,
                    out var resBranchCode,
                    out var resFyLabel,
                    out var resSeq)
                || !string.Equals(resBranchCode, branch.Code, StringComparison.OrdinalIgnoreCase))
            {
                throw new DomainValidationException(
                    "invalid_reserved_invoice_number",
                    $"Reserved invoice number '{request.ReservedInvoiceNumber}' does not match branch '{branch.Code}' Rule 46(b) format.");
            }

            if (!string.Equals(resFyLabel, fyLabel, StringComparison.OrdinalIgnoreCase))
            {
                throw new DomainValidationException(
                    "invalid_reserved_invoice_number",
                    $"Reserved invoice number '{request.ReservedInvoiceNumber}' belongs to financial year '{resFyLabel}', which does not match business date financial year '{fyLabel}'.");
            }

            if (string.IsNullOrWhiteSpace(deviceId))
            {
                throw new DomainValidationException(
                    "device_id_required",
                    "A device ID is required to redeem a pre-allocated offline invoice number.");
            }

            seriesKey = $"FY{resFyLabel}";
            var range = await _db.Set<InvoiceNumberRange>()
                .FirstOrDefaultAsync(r => r.TenantId == _scope.TenantId
                    && r.BranchId == branchId
                    && r.DeviceId == deviceId
                    && r.SeriesKey == seriesKey
                    && r.RangeStart <= resSeq
                    && r.RangeEnd >= resSeq, ct)
                ?? throw new DomainValidationException(
                    "invalid_reserved_invoice_number",
                    $"Invoice number '{request.ReservedInvoiceNumber}' is not in an allocated range for this device and branch.");

            var canonicalNumber = InvoiceNumberFormatter.FormatFyConsecutive(branch.Code, resFyLabel, resSeq);
            var alreadyExists = await _db.Set<Sale>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(s => s.TenantId == _scope.TenantId && s.InvoiceNumber == canonicalNumber, ct);
            if (alreadyExists)
            {
                throw new DomainValidationException(
                    "reserved_invoice_number_already_used",
                    $"Invoice number '{canonicalNumber}' has already been recorded.");
            }

            range.RecordConsumedSequence(resSeq, saleDate);
            invoiceNumber = canonicalNumber;
        }
        else
        {
            (seriesKey, invoiceNumber) = invoiceType switch
            {
                InvoiceType.TaxInvoice => (
                    $"FY{fyLabel}",
                    await AllocateFormattedAsync(branch.Code, fyLabel, seq => InvoiceNumberFormatter.FormatFyConsecutive(branch.Code, fyLabel, seq), $"FY{fyLabel}")),
                InvoiceType.Estimate => (
                    $"EST-FY{fyLabel}",
                    await AllocateFormattedAsync(branch.Code, fyLabel, seq => InvoiceNumberFormatter.FormatEstimate(branch.Code, fyLabel, seq), $"EST-FY{fyLabel}")),
                InvoiceType.BillOfSupply => (
                    InvoiceNumberFormatter.SeriesKeyFor(DocumentSeriesCodes.BillOfSupply, fyLabel),
                    await AllocateFormattedAsync(branch.Code, fyLabel, seq => InvoiceNumberFormatter.FormatDocumentNumber(branch.Code, DocumentSeriesCodes.BillOfSupply, fyLabel, seq), InvoiceNumberFormatter.SeriesKeyFor(DocumentSeriesCodes.BillOfSupply, fyLabel))),
                InvoiceType.CashMemo => (
                    InvoiceNumberFormatter.SeriesKeyFor(DocumentSeriesCodes.CashMemo, fyLabel),
                    await AllocateFormattedAsync(branch.Code, fyLabel, seq => InvoiceNumberFormatter.FormatDocumentNumber(branch.Code, DocumentSeriesCodes.CashMemo, fyLabel, seq), InvoiceNumberFormatter.SeriesKeyFor(DocumentSeriesCodes.CashMemo, fyLabel))),
                InvoiceType.Quotation => (
                    InvoiceNumberFormatter.SeriesKeyFor(DocumentSeriesCodes.Quotation, fyLabel),
                    await AllocateFormattedAsync(branch.Code, fyLabel, seq => InvoiceNumberFormatter.FormatDocumentNumber(branch.Code, DocumentSeriesCodes.Quotation, fyLabel, seq), InvoiceNumberFormatter.SeriesKeyFor(DocumentSeriesCodes.Quotation, fyLabel))),
                _ => throw new DomainValidationException("invalid_invoice_type", $"Unsupported document type '{invoiceType}'.")
            };
        }
        _ = seriesKey;
        typeof(Sale).GetProperty(nameof(Sale.InvoiceNumber))!.SetValue(sale, invoiceNumber);

        async Task<string> AllocateFormattedAsync(string branchCode, string fy, Func<int, string> format, string key)
        {
            var allocated = await _sequenceAllocator.AllocateNextAsync(_scope.TenantId, branchId, key, ct);
            return format(allocated);
        }

        // Step 9b: Create linked savings redemption ledger debit atomically (req §8.2, invariant 6)
        if (savingsRedemptionAmount > 0m && savingsAccount is not null)
        {
            var redemptionEntry = CustomerSavingsLedgerEntry.CreateRedemption(
                _scope.TenantId,
                savingsAccount.Id,
                savingsAccount.CustomerId,
                branchId,
                sale.Id,
                savingsRedemptionAmount,
                businessDate,
                invoiceNumber,
                $"Redeemed against invoice {invoiceNumber}",
                _scope.UserId,
                deviceId,
                operationId,
                saleDate);
            savingsAccount.Touch(saleDate);
            await _db.Set<CustomerSavingsLedgerEntry>().AddAsync(redemptionEntry, ct);

            await _audit.WriteAsync(
                branchId,
                "savings.redemption_recorded",
                "CustomerSavingsLedgerEntry",
                redemptionEntry.Id.ToString(),
                new
                {
                    accountId = savingsAccount.Id,
                    customerId = savingsAccount.CustomerId,
                    saleId = sale.Id,
                    invoiceNumber,
                    amount = savingsRedemptionAmount
                },
                ct);
        }

        // Step 9c: Create linked pending stock discrepancy records for any zero/short-stock lines (req §5.7, §17.6)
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
        await _creditLimitChecker.RecordAuditAsync(branchId, sale.Id, invoiceNumber, creditLimitCheck, ct);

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
                InvoiceType = invoiceType,
                placeOfSupplyStateCode,
                isInterState,
                totalIgst,
                offlineDuplicateOverrideApprovalId,
                creditLimitBreachMode = creditLimitCheck.EffectiveMode,
                creditLimitApprovalRequestId = creditLimitCheck.ApprovalRequestId,
                pendingStockDiscrepancyCount = createdDiscrepancies.Count,
                dueDate = sale.DueDate,
                savingsBenefitDiscountAmount,
                savingsBenefitPercent,
                savingsRedemptionAmount,
                savingsStackOverrideApprovalId
            },
            ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainException(
                "serialization_conflict",
                "Concurrent checkout updated the same invoice number range. Please retry.");
        }

        return new CheckoutResult(
            sale.Id,
            invoiceNumber,
            grandTotal,
            totalPaid,
            Math.Max(0, grandTotal - totalPaid),
            saleDate,
            HasStockDiscrepancies: createdDiscrepancies.Count > 0,
            PendingStockDiscrepancies: createdDiscrepancies,
            CreditLimitWarning: creditLimitCheck.Warning,
            DueDate: sale.DueDate,
            SavingsBenefitDiscountAmount: savingsBenefitDiscountAmount,
            SavingsBenefitPercent: savingsBenefitPercent,
            SavingsRedemptionAmount: savingsRedemptionAmount,
            PendingVerificationPaymentCount: pendingVerificationCount);
    }
}
