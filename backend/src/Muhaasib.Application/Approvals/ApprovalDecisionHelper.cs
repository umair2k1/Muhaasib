using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Catalog.Products.SuggestVariantPrice;
using Muhaasib.Application.Customers.Udhaari;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Approvals;

internal static class ApprovalDecisionHelper
{
    public static async Task<ApprovalRequestDto> DecideAsync(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IClientRequestContext clientContext,
        IAuditWriter audit,
        Guid approvalRequestId,
        bool approve,
        string? comment,
        bool isOfflineBody,
        uint? expectedRowVersion,
        CancellationToken ct)
    {
        if (isOfflineBody || clientContext.IsOfflineSync)
        {
            throw new DomainValidationException(
                "offline_approval_not_allowed",
                "Owner approval decisions are online-only and cannot execute offline.");
        }

        if (string.IsNullOrWhiteSpace(clientContext.DeviceId))
        {
            throw new DomainValidationException(
                "device_id_required",
                "A non-empty X-Device-Id header is required to decide an approval request.");
        }

        var entity = await db.Set<ApprovalRequest>()
            .FirstOrDefaultAsync(x => x.Id == approvalRequestId && x.TenantId == scope.TenantId, ct);
        if (entity is null)
            throw new DomainValidationException("approval_not_found", $"Approval request '{approvalRequestId}' was not found.");

        if (expectedRowVersion.HasValue && entity.RowVersion != expectedRowVersion.Value)
        {
            throw new DomainValidationException(
                "approval_stale_state",
                "This approval request was modified or replaced since you opened it. Please reload and review again.");
        }

        var decidedAt = clock.UtcNow;
        if (approve)
        {
            entity.Approve(scope.UserId, clientContext.DeviceId, decidedAt, comment);
            if (entity.OperationType == ApprovalOperationTypes.PriceSuggestion)
            {
                await ApplyApprovedPriceSuggestionAsync(db, scope.TenantId, entity, audit, ct);
            }
            else if (CustomerUdhaariPostingService.IsStandaloneUdhaariApproval(entity))
            {
                await CustomerUdhaariPostingService.ExecuteApprovedAsync(
                    db, entity, scope.UserId, clientContext.DeviceId, decidedAt, audit, ct);
            }
        }
        else
            entity.Reject(scope.UserId, clientContext.DeviceId, decidedAt, comment);

        await audit.WriteAsync(
            branchId: entity.BranchId,
            action: approve ? "approval_approved" : "approval_rejected",
            entityType: "ApprovalRequest",
            entityId: entity.Id.ToString(),
            changes: new
            {
                entity.OperationType,
                entity.EntityType,
                entity.EntityId,
                entity.RequesterUserId,
                entity.RequesterDeviceId,
                entity.ApproverUserId,
                entity.ApproverDeviceId,
                entity.RequestedValue,
                entity.BaselineValue,
                entity.Decision,
                entity.DecidedAt,
                entity.DecisionComment
            },
            ct: ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainValidationException(
                "approval_not_pending",
                "This approval request was already decided concurrently.");
        }

        return await ApprovalQueryHelper.MapOneAsync(db, entity, ct);
    }

    private static async Task ApplyApprovedPriceSuggestionAsync(
        IAppDbContext db,
        Guid tenantId,
        ApprovalRequest approval,
        IAuditWriter audit,
        CancellationToken ct)
    {
        if (!Guid.TryParse(approval.EntityId, out var variantId))
        {
            throw new DomainValidationException(
                "invalid_approval_record",
                "Price suggestion approval must reference a valid ProductVariant ID.");
        }

        var variant = await db.Set<ProductVariant>()
            .FirstOrDefaultAsync(v => v.Id == variantId && v.TenantId == tenantId, ct);
        if (variant is null)
        {
            throw new DomainException("variant_not_found", $"Variant '{variantId}' was not found.");
        }

        PriceSuggestionPayload? payload = null;
        if (!string.IsNullOrWhiteSpace(approval.MetadataJson))
        {
            try
            {
                payload = JsonSerializer.Deserialize<PriceSuggestionPayload>(approval.MetadataJson);
            }
            catch (JsonException)
            {
                throw new DomainValidationException("invalid_approval_record", "Price suggestion metadata JSON is malformed.");
            }
        }

        var newSellPrice = payload != null
            ? (payload.SellPrice ?? variant.SellPrice)
            : (approval.RequestedValue ?? variant.SellPrice);
        var newWholesalePrice = payload?.WholesalePrice ?? variant.WholesalePrice;
        var newMsp = payload?.MinimumSellingPrice ?? variant.MinimumSellingPrice;

        variant.UpdatePricingTiers(newSellPrice, newWholesalePrice, newMsp, variant.PurchasePrice);

        if (variant.IsDefault)
        {
            var product = await db.Set<Product>()
                .FirstOrDefaultAsync(p => p.Id == variant.ProductId && p.TenantId == tenantId, ct);
            product?.UpdatePricingTiers(newSellPrice, newWholesalePrice, newMsp, product.PurchasePrice, product.GstRate);
        }

        await audit.WriteAsync(
            branchId: approval.BranchId,
            action: "price_suggestion_applied",
            entityType: "ProductVariant",
            entityId: variant.Id.ToString(),
            changes: new
            {
                ApprovalRequestId = approval.Id,
                NewSellPrice = newSellPrice,
                NewWholesalePrice = newWholesalePrice,
                NewMinimumSellingPrice = newMsp
            },
            ct: ct);
    }
}
