using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Thresholds;

public record UpdateLowStockThresholdCommand(
    Guid ProductId,
    decimal LowStockThreshold,
    Guid? ProductVariantId = null)
    : IRequest<UpdateLowStockThresholdResult>, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "inventory:adjustments";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"inventory.threshold:{ProductId}";
    public bool IdempotencyRequired => true;
}

public record UpdateLowStockThresholdResult(
    Guid BranchId,
    Guid ProductId,
    Guid? ProductVariantId,
    decimal LowStockThreshold);
