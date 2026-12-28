using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Identity;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.Checkout;

internal static class SalePricingApprovalHelper
{
    public static async Task<(Guid? BelowMspApprovalId, Guid? ExcessDiscountApprovalId)> ValidateAsync(
        IAppDbContext db,
        IAccessScope scope,
        IReadOnlyList<ResolvedCartLine> chargeableLines,
        decimal subtotal,
        decimal invoiceDiscount,
        Guid? requestedBelowMspApprovalId,
        Guid? requestedExcessDiscountApprovalId,
        CancellationToken ct,
        decimal savingsBenefitDiscountAmount = 0m)
    {
        var hasWholesale = chargeableLines.Any(l => l.PriceTier == PriceTier.Wholesale);
        var mspLines = chargeableLines.Where(l => l.MinimumSellingPrice.HasValue).ToList();
        var lineDiscountTotal = chargeableLines.Sum(l =>
        {
            var effectiveLineTotal = l.NetLineTotal > 0m || l.DiscountAmount > 0m ? l.NetLineTotal : l.PricePerUnit * l.Qty;
            // Owner-configured savings special prices are not discretionary worker discounts.
            var baselineUnitPrice = l.IsSavingsSpecialPriceApplied && l.SavingsSpecialPriceSnapshot.HasValue
                ? Math.Min(l.StandardPricePerUnit, l.SavingsSpecialPriceSnapshot.Value)
                : l.StandardPricePerUnit;
            return Math.Max(0m, (baselineUnitPrice * l.Qty) - effectiveLineTotal);
        });
        var totalDiscountAmount = Money.Round2(lineDiscountTotal + invoiceDiscount);
        var billDiscountIncludingSavings = Money.Round2(invoiceDiscount + savingsBenefitDiscountAmount);

        if (!hasWholesale && mspLines.Count == 0 && totalDiscountAmount <= 0m)
        {
            return (null, null);
        }

        var access = await UserAccessLoader.LoadAsync(db, scope.UserId, scope.TenantId, ct);
        var hasLiveRoles = access.AllBranches || access.Permissions.Count > 0;
        var isOwner = hasLiveRoles ? access.IsOwner : scope.IsOwner;
        var permissions = hasLiveRoles ? access.Permissions : null;

        bool HasPerm(string code) =>
            isOwner || (permissions != null ? permissions.Contains(code) : scope.HasPermission(code));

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
        var hasInvoiceDiscount = billDiscountIncludingSavings > 0m && subtotal > 0m;

        foreach (var line in mspLines)
        {
            var msp = line.MinimumSellingPrice!.Value;
            // Owner-configured ExchangePrice is explicitly allowed below MinimumSellingPrice when not discounted further.
            if (line.PriceTier == PriceTier.Exchange
                && (!line.OverridePricePerUnit.HasValue || line.OverridePricePerUnit.Value >= line.StandardPricePerUnit)
                && line.DiscountAmount <= 0m
                && line.DiscountPercent <= 0m
                && !hasInvoiceDiscount)
            {
                continue;
            }
            // If an owner-configured savings special price is already below MSP and the line was not
            // overridden or discounted below that special price, allow it without worker below-MSP approval.
            if (line.IsSavingsSpecialPriceApplied && line.SavingsSpecialPriceSnapshot.HasValue)
            {
                var specialPrice = line.SavingsSpecialPriceSnapshot.Value;
                var lineEffTotal = line.NetLineTotal > 0m || line.DiscountAmount > 0m
                    ? line.NetLineTotal
                    : line.PricePerUnit * line.Qty;
                if (specialPrice < msp
                    && lineEffTotal >= specialPrice * line.Qty
                    && !hasInvoiceDiscount)
                {
                    continue;
                }
            }

            var effectiveLineTotal = line.NetLineTotal > 0m || line.DiscountAmount > 0m
                ? line.NetLineTotal
                : line.PricePerUnit * line.Qty;
            var exactUnitPrice = line.Qty > 0 ? effectiveLineTotal / line.Qty : line.PricePerUnit;
            var effectiveUnitPrice = hasInvoiceDiscount
                ? (exactUnitPrice * (subtotal - billDiscountIncludingSavings)) / subtotal
                : exactUnitPrice;

            var belowBeforeDiscount = effectiveLineTotal < msp * line.Qty;
            var belowAfterDiscount = hasInvoiceDiscount
                && (effectiveLineTotal * (subtotal - billDiscountIncludingSavings)) < (msp * line.Qty * subtotal);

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
            if (!requestedBelowMspApprovalId.HasValue)
            {
                throw new DomainValidationException(
                    "below_msp_approval_required",
                    "Selling below minimum selling price requires owner approval.");
            }

            belowMspApprovalId = await VerifyPricingApprovalAsync(
                db,
                scope,
                requestedBelowMspApprovalId.Value,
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
            var worker = await db.Set<User>()
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == scope.UserId && u.TenantId == scope.TenantId, ct);

            var standardSubtotal = chargeableLines.Sum(l =>
            {
                var effectiveLineTotal = l.NetLineTotal > 0m || l.DiscountAmount > 0m ? l.NetLineTotal : l.PricePerUnit * l.Qty;
                return Math.Max(l.StandardPricePerUnit * l.Qty, effectiveLineTotal);
            });
            var exactDiscountPercent = standardSubtotal > 0m
                ? totalDiscountAmount * 100m / standardSubtotal
                : 0m;

            var lacksDiscountPermission = !HasPerm(PermissionCatalog.SalesDiscountApply);
            var exceedsPercent = worker?.MaxDiscountPercent.HasValue == true && exactDiscountPercent > worker.MaxDiscountPercent.Value;
            var exceedsAmount = worker?.MaxDiscountAmount.HasValue == true && totalDiscountAmount > worker.MaxDiscountAmount.Value;

            if (lacksDiscountPermission || exceedsPercent || exceedsAmount)
            {
                if (!requestedExcessDiscountApprovalId.HasValue)
                {
                    throw new DomainValidationException(
                        "excess_discount_approval_required",
                        "Discount exceeds your configured limit and requires owner approval.");
                }

                excessDiscountApprovalId = await VerifyPricingApprovalAsync(
                    db,
                    scope,
                    requestedExcessDiscountApprovalId.Value,
                    ApprovalOperationTypes.ExcessDiscount,
                    "excess_discount_approval_required",
                    approval => approval.RequestedValue.HasValue && totalDiscountAmount <= approval.RequestedValue.Value,
                    "Approved discount amount is missing or does not cover the requested discount.",
                    ct);
            }
        }

        return (belowMspApprovalId, excessDiscountApprovalId);
    }

    private static async Task<Guid> VerifyPricingApprovalAsync(
        IAppDbContext db,
        IAccessScope scope,
        Guid approvalRequestId,
        string expectedOperationType,
        string errorCode,
        Func<ApprovalRequest, bool> valuePredicate,
        string valueMismatchMessage,
        CancellationToken ct)
    {
        var approval = await db.Set<ApprovalRequest>()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == approvalRequestId && a.TenantId == scope.TenantId, ct);

        if (approval is null
            || approval.OperationType != expectedOperationType
            || approval.Decision != ApprovalDecision.Approved
            || approval.RequesterUserId != scope.UserId
            || !approval.ApproverUserId.HasValue
            || approval.ApproverUserId.Value == approval.RequesterUserId
            || !await UserAccessLoader.IsLiveOwnerAsync(db, scope.TenantId, approval.ApproverUserId.Value, ct))
        {
            throw new DomainValidationException(
                errorCode,
                $"A valid owner-approved {expectedOperationType} request for the current user is required.");
        }

        var alreadyUsed = await db.Set<Sale>()
            .AsNoTracking()
            .AnyAsync(s => s.TenantId == scope.TenantId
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
