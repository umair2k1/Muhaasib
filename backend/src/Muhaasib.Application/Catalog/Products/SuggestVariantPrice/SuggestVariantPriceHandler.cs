using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Products.SuggestVariantPrice;

public class SuggestVariantPriceHandler : IRequestHandler<SuggestVariantPriceCommand, ApprovalRequestDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly IAuditWriter _audit;

    public SuggestVariantPriceHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IBusinessClock clock,
        IClientRequestContext clientContext,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _clock = clock;
        _clientContext = clientContext;
        _audit = audit;
    }

    public async Task<ApprovalRequestDto> Handle(SuggestVariantPriceCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        if (_clientContext.IsOfflineSync)
        {
            throw new DomainValidationException(
                "offline_approval_not_allowed",
                "Price suggestion requests cannot be processed as offline sync.");
        }

        if (string.IsNullOrWhiteSpace(_clientContext.DeviceId))
        {
            throw new DomainValidationException(
                "device_id_required",
                "A non-empty X-Device-Id header is required to submit a price suggestion.");
        }

        var variant = await _db.Set<ProductVariant>()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                v => v.Id == request.VariantId && v.ProductId == request.ProductId && v.TenantId == _scope.TenantId,
                ct);

        if (variant is null)
            throw new DomainException("variant_not_found", $"Variant '{request.VariantId}' was not found.");

        var payloadJson = JsonSerializer.Serialize(new PriceSuggestionPayload(
            request.SellPrice,
            request.WholesalePrice,
            request.MinimumSellingPrice));

        var approval = ApprovalRequest.Create(
            _scope.TenantId,
            _branchContext.CurrentBranchId,
            ApprovalOperationTypes.PriceSuggestion,
            "ProductVariant",
            variant.Id.ToString(),
            _scope.UserId,
            _clientContext.DeviceId,
            _clock.UtcNow,
            requestedValue: request.SellPrice ?? request.WholesalePrice ?? request.MinimumSellingPrice,
            baselineValue: variant.SellPrice,
            requestReason: request.Reason,
            metadataJson: payloadJson);

        await _db.Set<ApprovalRequest>().AddAsync(approval, ct);

        await _audit.WriteAsync(
            branchId: _branchContext.CurrentBranchId,
            action: "price_suggestion_requested",
            entityType: "ProductVariant",
            entityId: variant.Id.ToString(),
            changes: new
            {
                ApprovalRequestId = approval.Id,
                CurrentSellPrice = variant.SellPrice,
                CurrentWholesalePrice = variant.WholesalePrice,
                CurrentMinimumSellingPrice = variant.MinimumSellingPrice,
                SuggestedSellPrice = request.SellPrice,
                SuggestedWholesalePrice = request.WholesalePrice,
                SuggestedMinimumSellingPrice = request.MinimumSellingPrice,
                request.Reason
            },
            ct: ct);

        await _db.SaveChangesAsync(ct);
        return await ApprovalQueryHelper.MapOneAsync(_db, approval, ct);
    }
}
