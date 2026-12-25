using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Data.Common;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Suppliers;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Purchasing.StockIn;

public class StockInHandler : IRequestHandler<StockInCommand, StockInResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInventoryStockService _stockService;
    private readonly ISupplierLedgerService _supplierLedger;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;
    private readonly IBusinessClock _clock;

    public StockInHandler(IAppDbContext db, IAccessScope scope, IBranchContext branchContext,
        IInventoryStockService stockService, ISupplierLedgerService supplierLedger, IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null, IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _stockService = stockService;
        _supplierLedger = supplierLedger;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<StockInResult> Handle(StockInCommand request, CancellationToken ct)
    {
        var branchId = _branchContext.CurrentBranchId!.Value;
        await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, branchId, request.PurchaseDate, ct);
        await Muhaasib.Application.Cash.CashHelper.ValidateOptionalPaymentAccountAsync(
            _db, _scope.TenantId, request.PaymentAccountId, request.PaymentMode, branchId, ct);

        var branchCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(_db, _scope.TenantId, branchId, ct);
        if (!branchCaps.Branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Location '{branchCaps.Branch.Code}' is inactive.");
        if (!branchCaps.HoldsInventory)
            throw new DomainValidationException(
                "non_inventory_location_not_allowed",
                $"Location '{branchCaps.Branch.Name}' ({branchCaps.Branch.LocationType}) is not configured to hold inventory.");

        if (request.SupplierId.HasValue)
        {
            var supplierExists = await _db.Set<Supplier>()
                .AsNoTracking()
                .AnyAsync(s => s.TenantId == _scope.TenantId && s.Id == request.SupplierId.Value, ct);
            if (!supplierExists)
                throw new DomainValidationException("supplier_not_found", "The specified supplier was not found.");
        }

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);

        // Enforce owner-approval threshold on upfront supplier payments (requirements §9.3) before persisting
        // the purchase, mutating stock/WAC, or posting supplier ledger entries.
        ApprovedThresholdCheckResult? approvedPaymentCheck = null;
        if (request.AmountPaid > 0m)
        {
            approvedPaymentCheck = await ApprovalThresholdHelper.EnsureThresholdSatisfiedAsync(
                _db,
                _scope,
                ApprovalOperationTypes.SupplierPaymentThreshold,
                request.AmountPaid,
                branchId,
                expectedEntityType: "Supplier",
                expectedEntityId: request.SupplierId?.ToString(),
                request.SupplierPaymentApprovalRequestId,
                isAlreadyUsedAsync: async approvalId =>
                    await _db.Set<SupplierTransaction>()
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .AnyAsync(t => t.TenantId == _scope.TenantId && t.ApprovalRequestId == approvalId, ct)
                    || await _db.Set<Purchase>()
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .AnyAsync(p => p.TenantId == _scope.TenantId && p.SupplierPaymentApprovalRequestId == approvalId, ct),
                requiredErrorCode: "supplier_payment_approval_required",
                alreadyUsedErrorCode: "supplier_payment_approval_already_used",
                ct);
        }

        var convertedQty = await UomResolutionHelper.ConvertToBaseAsync(
            _db, _scope.TenantId, request.ProductId, request.ProductVariantId,
            request.Qty, request.Unit, allowZero: false, fieldName: "Purchase quantity", ct: ct);
        var baseQty = convertedQty.BaseQty;

        var now = _clock.UtcNow;
        var purchase = Purchase.Create(_scope.TenantId, branchId, request.ProductId, baseQty,
            request.PurchaseRate, request.SupplierId, request.SupplierName, request.SupplierPhone,
            request.SupplierAddress, request.PurchaseDate, _scope.UserId, request.SupplierInvoiceNo,
            createdAt: now, deviceId: deviceId, operationId: operationId,
            productVariantId: request.ProductVariantId,
            freight: request.Freight,
            purchaseDiscount: request.PurchaseDiscount,
            nonCreditableTax: request.NonCreditableTax,
            otherAdjustments: request.OtherAdjustments,
            amountPaid: request.AmountPaid,
            paymentMode: request.PaymentMode,
            paymentAccountId: request.PaymentAccountId,
            documentClassification: request.DocumentClassification,
            supplierPaymentApprovalRequestId: approvedPaymentCheck?.Approval.Id);
        await _db.Set<Purchase>().AddAsync(purchase, ct);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ApprovalThresholdHelper.IsUniqueViolationFor(ex, "ux_purchases_supplier_payment_approval_request_id"))
        {
            throw new DomainValidationException(
                "supplier_payment_approval_already_used",
                "This SupplierPaymentThreshold approval request has already been used.");
        }
        catch (DbUpdateException ex) when (IsForeignKeyViolation(ex))
        {
            throw new DomainValidationException("supplier_not_found", "The specified supplier was not found.");
        }

        var allocation = new LandedCostBreakdown(
                request.Freight,
                request.PurchaseDiscount,
                request.NonCreditableTax,
                request.OtherAdjustments)
            .Allocate(baseQty, request.PurchaseRate);

        var recalculation = await _stockService.RecordPurchaseStockAsync(
            branchId,
            request.ProductId,
            request.ProductVariantId,
            purchase.Id,
            baseQty,
            request.PurchaseRate,
            allocation,
            now,
            _scope.UserId,
            deviceId,
            operationId,
            ct);

        var createdImeiIds = new List<Guid>();
        if (request.Imeis is { Count: > 0 })
        {
            foreach (var imeiStr in request.Imeis)
            {
                var imeiRow = InventoryImei.Create(_scope.TenantId, branchId, request.ProductId,
                    purchase.Id, imeiStr, request.PurchaseDate, allocation.RecognizedUnitCost);
                await _db.Set<InventoryImei>().AddAsync(imeiRow, ct);
                createdImeiIds.Add(imeiRow.Id);
            }
        }

        if (request.SupplierId.HasValue && purchase.TotalAmount > 0m)
        {
            var referenceNo = string.IsNullOrWhiteSpace(request.SupplierInvoiceNo)
                ? purchase.Id.ToString()
                : request.SupplierInvoiceNo.Trim();

            var billTxn = SupplierTransaction.Create(
                _scope.TenantId,
                request.SupplierId.Value,
                branchId,
                SupplierTransactionType.Bill,
                purchase.TotalAmount,
                purchase.AmountPaid == 0m ? SupplierPaymentMode.Credit : null,
                referenceNo,
                request.PurchaseDate,
                $"Purchase bill {purchase.Id}",
                _scope.UserId,
                createdAt: now,
                deviceId: deviceId,
                operationId: operationId);

            await _db.Set<SupplierTransaction>().AddAsync(billTxn, ct);
            await _supplierLedger.RecordBillAsync(
                request.SupplierId.Value,
                purchase.TotalAmount,
                branchId,
                request.PurchaseDate,
                billTxn.Id.ToString(),
                ct);

            if (purchase.AmountPaid > 0m)
            {
                var paymentTxn = SupplierTransaction.Create(
                    _scope.TenantId,
                    request.SupplierId.Value,
                    branchId,
                    SupplierTransactionType.Payment,
                    purchase.AmountPaid,
                    purchase.PaymentMode,
                    referenceNo,
                    request.PurchaseDate,
                    $"Upfront payment for purchase {purchase.Id}",
                    _scope.UserId,
                    createdAt: now,
                    deviceId: deviceId,
                    operationId: operationId,
                    paymentAccountId: purchase.PaymentAccountId,
                    approvalRequestId: approvedPaymentCheck?.Approval.Id);

                await _db.Set<SupplierTransaction>().AddAsync(paymentTxn, ct);
                await _supplierLedger.RecordPaymentAsync(
                    request.SupplierId.Value,
                    purchase.AmountPaid,
                    branchId,
                    request.PurchaseDate,
                    paymentTxn.Id.ToString(),
                    ct);
                await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
                    _db, _scope.TenantId, purchase.PaymentAccountId, branchId,
                    isInflow: false, purchase.AmountPaid, request.PurchaseDate,
                    "SupplierPayment", paymentTxn.Id.ToString(), $"Upfront payment for purchase {purchase.Id}",
                    _scope.UserId, deviceId, operationId, now, ct);
            }
        }
        else if (purchase.AmountPaid > 0m)
        {
            await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
                _db, _scope.TenantId, purchase.PaymentAccountId, branchId,
                isInflow: false, purchase.AmountPaid, request.PurchaseDate,
                "PurchasePayment", purchase.Id.ToString(), $"Unregistered purchase {purchase.Id}",
                _scope.UserId, deviceId, operationId, now, ct);
        }

        await _audit.WriteAsync(branchId, "purchase.stock_in", "Purchase", purchase.Id.ToString(),
            new
            {
                request.ProductId,
                request.ProductVariantId,
                Qty = baseQty,
                EnteredQty = convertedQty.EnteredQty,
                EnteredUnit = convertedQty.EnteredUnit,
                request.PurchaseRate,
                allocation.TotalLandedCost,
                allocation.RecognizedUnitCost,
                purchase.TotalAmount,
                purchase.AmountPaid,
                purchase.OutstandingAmount,
                purchase.PaymentMode,
                purchase.PaymentAccountId,
                purchase.DocumentClassification,
                purchase.SupplierPaymentApprovalRequestId,
                recalculation.NewAvgCost,
                ImeiCount = request.Imeis?.Count ?? 0
            }, ct);

        if (approvedPaymentCheck is not null)
        {
            await _audit.WriteAsync(
                branchId: branchId,
                action: "supplier_payment.threshold_approval_used",
                entityType: "Purchase",
                entityId: purchase.Id.ToString(),
                changes: ApprovalThresholdHelper.BuildApprovalAuditPayload("Purchase", purchase.Id, purchase.AmountPaid, approvedPaymentCheck),
                ct: ct);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ApprovalThresholdHelper.IsUniqueViolationFor(ex, "ux_supplier_transactions_approval_request_id"))
        {
            throw new DomainValidationException(
                "supplier_payment_approval_already_used",
                "This SupplierPaymentThreshold approval request has already been used.");
        }
        catch (DbUpdateException ex) when (IsImeiUniqueViolation(ex))
        {
            throw new DomainException("imei_already_active",
                "One or more IMEIs submitted in this purchase are already active in inventory.");
        }

        var newQty = await _db.Set<BranchInventory>()
            .Where(bi => bi.TenantId == _scope.TenantId
                && bi.BranchId == branchId
                && bi.ProductId == request.ProductId
                && bi.ProductVariantId == request.ProductVariantId)
            .Select(bi => bi.StockQty)
            .FirstAsync(ct);

        return new StockInResult(
            purchase.Id,
            newQty,
            createdImeiIds,
            recalculation.NewAvgCost,
            allocation.RecognizedUnitCost,
            purchase.TotalAmount,
            purchase.AmountPaid,
            purchase.OutstandingAmount,
            purchase.PaymentMode,
            purchase.PaymentAccountId,
            purchase.DocumentClassification,
            purchase.SupplierPaymentApprovalRequestId);
    }

    private static bool IsImeiUniqueViolation(DbUpdateException ex)
    {
        var current = ex.InnerException;
        while (current != null)
        {
            if (current is DbException dbEx && string.Equals(dbEx.SqlState, "23505", StringComparison.Ordinal))
            {
                return true;
            }

            if (current.Message.Contains("ux_imei_active", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("23505", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            current = current.InnerException;
        }

        return false;
    }

    private static bool IsForeignKeyViolation(DbUpdateException ex)
    {
        var current = ex.InnerException;
        while (current != null)
        {
            if (current is DbException dbEx && string.Equals(dbEx.SqlState, "23503", StringComparison.Ordinal))
            {
                return true;
            }

            if (current.Message.Contains("fk_purchases_supplier", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("23503", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            current = current.InnerException;
        }

        return false;
    }
}
