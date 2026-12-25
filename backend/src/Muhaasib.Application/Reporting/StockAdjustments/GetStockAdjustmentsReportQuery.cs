using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Cash;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Reporting.StockAdjustments;

/// <summary>
/// Filterable stock adjustments history report (requirements §14.2) covering manual adjustments,
/// physical-count variance postings, and damaged write-offs with user, device, and reason attribution.
/// </summary>
public record GetStockAdjustmentsReportQuery(
    DateOnly From,
    DateOnly To,
    Guid[]? BranchIds = null,
    string[]? MovementTypes = null,
    Guid? ProductId = null,
    Guid? UserId = null,
    string? DeviceId = null)
    : IRequest<StockAdjustmentsReportDto>, IReportingRequest;

public static class StockAdjustmentMovementTypes
{
    public static readonly IReadOnlyList<string> Ordered = new[]
    {
        MovementType.Adjustment,
        MovementType.StockCountAdjustment,
        MovementType.DamagedAdjustment
    };

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>(Ordered, StringComparer.OrdinalIgnoreCase);

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        foreach (var item in Ordered)
        {
            if (string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                canonical = item;
                return true;
            }
        }
        return false;
    }
}

public class GetStockAdjustmentsReportValidator : AbstractValidator<GetStockAdjustmentsReportQuery>
{
    public GetStockAdjustmentsReportValidator()
    {
        RuleFor(x => x.From)
            .LessThanOrEqualTo(x => x.To)
            .WithMessage("Start date must be on or before end date.");

        RuleFor(x => x.To)
            .LessThan(DateOnly.MaxValue)
            .WithMessage("End date must be earlier than 9999-12-31.");

        RuleFor(x => x)
            .Must(x => x.To.DayNumber - x.From.DayNumber < ReportAggregationHelpers.MaxRangeDays)
            .When(x => x.From <= x.To)
            .WithMessage($"Date range cannot exceed {ReportAggregationHelpers.MaxRangeDays} days.");

        RuleForEach(x => x.MovementTypes)
            .Must(t => StockAdjustmentMovementTypes.TryNormalize(t, out _))
            .WithMessage((_, value) => $"Unsupported stock adjustment movement type '{value}'. Allowed: Adjustment, StockCountAdjustment, DamagedAdjustment.")
            .When(x => x.MovementTypes is { Length: > 0 });

        RuleFor(x => x.DeviceId)
            .Must(d => !d!.Contains('\0') && d.Trim().Length <= 128)
            .WithMessage("Device ID filter must be 128 characters or fewer and contain no NUL characters.")
            .When(x => !string.IsNullOrWhiteSpace(x.DeviceId));
    }
}

public record StockAdjustmentEntryDto(
    long MovementId,
    DateOnly Date,
    DateTimeOffset OccurredAt,
    Guid BranchId,
    string BranchName,
    Guid ProductId,
    string ProductName,
    Guid? ProductVariantId,
    string? VariantName,
    string? Sku,
    string MovementType,
    decimal QtyDelta,
    decimal UnitCost,
    decimal ValueDelta,
    string RefType,
    string RefId,
    string? ReferenceLabel,
    string? Reason,
    Guid? CreatedBy,
    string? CreatedByName,
    string? DeviceId,
    string? OperationId);

public record StockAdjustmentTypeSummaryDto(
    string MovementType,
    int Count,
    decimal QtyAdded,
    decimal QtyRemoved,
    decimal NetQtyDelta,
    decimal NetValueDelta);

public record StockAdjustmentBranchSummaryDto(
    Guid BranchId,
    string BranchName,
    int Count,
    decimal QtyAdded,
    decimal QtyRemoved,
    decimal NetQtyDelta,
    decimal NetValueDelta);

public record StockAdjustmentsReportDto(
    DateOnly From,
    DateOnly To,
    int TotalMovements,
    decimal TotalQtyAdded,
    decimal TotalQtyRemoved,
    decimal NetQtyDelta,
    decimal NetValueDelta,
    IReadOnlyList<StockAdjustmentTypeSummaryDto> ByMovementType,
    IReadOnlyList<StockAdjustmentBranchSummaryDto> ByBranch,
    IReadOnlyList<StockAdjustmentEntryDto> Entries);

public class GetStockAdjustmentsReportHandler
    : IRequestHandler<GetStockAdjustmentsReportQuery, StockAdjustmentsReportDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetStockAdjustmentsReportHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<StockAdjustmentsReportDto> Handle(GetStockAdjustmentsReportQuery request, CancellationToken ct)
    {
        var tz = await ReportAggregationHelpers.ResolveTenantTimeZoneAsync(_db, _scope.TenantId, ct);
        var (startUtc, endUtc) = ReportAggregationHelpers.GetUtcDateRange(request.From, request.To, tz);

        var branches = await ReportAggregationHelpers.ResolveAuthorizedBranchesAsync(_db, _scope, request.BranchIds, ct);
        var branchMap = branches.ToDictionary(b => b.Id, b => b.Name);
        var branchIds = branchMap.Keys.ToHashSet();

        if (branchIds.Count == 0)
        {
            return new StockAdjustmentsReportDto(
                request.From, request.To, 0, 0, 0, 0, 0m,
                Array.Empty<StockAdjustmentTypeSummaryDto>(),
                Array.Empty<StockAdjustmentBranchSummaryDto>(),
                Array.Empty<StockAdjustmentEntryDto>());
        }

        var movementTypes = request.MovementTypes is { Length: > 0 }
            ? request.MovementTypes
                .Select(t => StockAdjustmentMovementTypes.TryNormalize(t, out var canonical) ? canonical : t)
                .Distinct(StringComparer.Ordinal)
                .ToList()
            : StockAdjustmentMovementTypes.Ordered.ToList();

        var query = _db.Set<InventoryMovement>().AsNoTracking()
            .Where(m => movementTypes.Contains(m.MovementType)
                     && m.CreatedAt >= startUtc
                     && m.CreatedAt < endUtc
                     && branchIds.Contains(m.BranchId));

        if (request.ProductId.HasValue)
        {
            query = query.Where(m => m.ProductId == request.ProductId.Value);
        }
        if (request.UserId.HasValue)
        {
            query = query.Where(m => m.CreatedBy == request.UserId.Value);
        }
        if (!string.IsNullOrWhiteSpace(request.DeviceId))
        {
            var deviceFilter = request.DeviceId.Trim();
            query = query.Where(m => m.DeviceId == deviceFilter);
        }

        var movements = await query
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .ToListAsync(ct);

        if (movements.Count == 0)
        {
            return new StockAdjustmentsReportDto(
                request.From, request.To, 0, 0, 0, 0, 0m,
                Array.Empty<StockAdjustmentTypeSummaryDto>(),
                Array.Empty<StockAdjustmentBranchSummaryDto>(),
                Array.Empty<StockAdjustmentEntryDto>());
        }

        // Load lookup names in bulk.
        var productIds = movements.Select(m => m.ProductId).Distinct().ToList();
        var productNames = await _db.Set<Product>().AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        var variantIds = movements.Where(m => m.ProductVariantId.HasValue).Select(m => m.ProductVariantId!.Value).Distinct().ToList();
        var variantMap = variantIds.Count == 0
            ? new Dictionary<Guid, VariantLookup>()
            : await _db.Set<ProductVariant>().AsNoTracking()
                .Where(v => variantIds.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, v => new VariantLookup(v.Name, v.Sku), ct);

        var userIds = movements.Where(m => m.CreatedBy.HasValue).Select(m => m.CreatedBy!.Value).Distinct().ToList();
        var userMap = userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Set<User>().AsNoTracking()
                .Where(u => u.TenantId == _scope.TenantId && userIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        // Load reason sources: StockCountSession, PendingStockDiscrepancy, and AuditLogEntry.
        var stockCountIds = movements
            .Where(m => string.Equals(m.RefType, "StockCount", StringComparison.OrdinalIgnoreCase) && Guid.TryParse(m.RefId, out _))
            .Select(m => Guid.Parse(m.RefId))
            .Distinct()
            .ToList();

        var stockCountMap = stockCountIds.Count == 0
            ? new Dictionary<Guid, StockCountLookup>()
            : await _db.Set<StockCountSession>().AsNoTracking()
                .Where(sc => stockCountIds.Contains(sc.Id))
                .ToDictionaryAsync(sc => sc.Id, sc => new StockCountLookup(sc.CountNumber, sc.Notes), ct);

        var discrepancyIds = movements
            .Where(m => string.Equals(m.RefType, "StockDiscrepancyResolution", StringComparison.OrdinalIgnoreCase) && Guid.TryParse(m.RefId, out _))
            .Select(m => Guid.Parse(m.RefId))
            .Distinct()
            .ToList();

        var discrepancyMap = discrepancyIds.Count == 0
            ? new Dictionary<Guid, DiscrepancyLookup>()
            : await _db.Set<PendingStockDiscrepancy>().AsNoTracking()
                .Where(d => discrepancyIds.Contains(d.Id))
                .ToDictionaryAsync(d => d.Id, d => new DiscrepancyLookup(d.InvoiceNumber, d.ResolutionNotes), ct);

        var canViewCost = await CashHelper.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.InventoryCostView, ct)
            || await CashHelper.HasLiveOwnerOrPermissionAsync(
                _db, _scope.TenantId, _scope.UserId, PermissionCatalog.ReportsProfitView, ct);

        var auditEntityIds = productIds.Select(id => id.ToString()).ToList();
        var auditEvents = await _db.Set<AuditLogEntry>().AsNoTracking()
            .Where(a => a.EntityType == "Product"
                     && (a.Action == "inventory.adjusted" || a.Action == "inventory.damaged_recorded")
                     && auditEntityIds.Contains(a.EntityId)
                     && a.OccurredAt >= startUtc.AddSeconds(-10)
                     && a.OccurredAt < endUtc.AddSeconds(10))
            .Select(a => new AuditLookup(a.BranchId, a.UserId, a.EntityId, a.Action, a.OperationId, a.ChangesJson, a.OccurredAt))
            .ToListAsync(ct);

        var auditByRefId = new Dictionary<string, AuditLookup>(StringComparer.Ordinal);
        foreach (var a in auditEvents)
        {
            var auditRefId = ReportAggregationHelpers.TryReadStringProperty(a.ChangesJson, "RefId");
            if (!string.IsNullOrWhiteSpace(auditRefId))
                auditByRefId.TryAdd(auditRefId, a);
        }

        var auditByOp = auditEvents
            .Where(a => !string.IsNullOrWhiteSpace(a.OperationId))
            .GroupBy(a => a.OperationId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        string? ResolveAuditReason(InventoryMovement m)
        {
            var expectedAction = m.MovementType == MovementType.DamagedAdjustment
                ? "inventory.damaged_recorded"
                : "inventory.adjusted";
            var prodKey = m.ProductId.ToString();

            // 1. Prefer deterministic RefId link written by AdjustStockHandler / RecordDamagedStockHandler.
            if (!string.IsNullOrWhiteSpace(m.RefId)
                && auditByRefId.TryGetValue(m.RefId, out var byRef)
                && byRef.EntityId == prodKey
                && byRef.BranchId == m.BranchId
                && byRef.Action == expectedAction)
            {
                return FormatAuditReason(byRef.ChangesJson);
            }

            // 2. Match exact OperationId + actor/variant/action when unambiguous.
            if (!string.IsNullOrWhiteSpace(m.OperationId) && auditByOp.TryGetValue(m.OperationId, out var opMatches))
            {
                var exactCandidates = opMatches
                    .Where(a => a.EntityId == prodKey
                             && a.BranchId == m.BranchId
                             && a.Action == expectedAction
                             && a.UserId == m.CreatedBy
                             && VariantMatchesAudit(a.ChangesJson, m.ProductVariantId)
                             && QtyMatchesAudit(a.ChangesJson, m.MovementType, m.QtyDelta))
                    .ToList();
                if (exactCandidates.Count == 1)
                    return FormatAuditReason(exactCandidates[0].ChangesJson);
            }

            // 3. Historical fallback without RefId/OperationId: require exact actor, variant, qty, and a single unambiguous event within 10s.
            var strictNearby = auditEvents
                .Where(a => a.EntityId == prodKey
                         && a.BranchId == m.BranchId
                         && a.Action == expectedAction
                         && a.UserId == m.CreatedBy
                         && VariantMatchesAudit(a.ChangesJson, m.ProductVariantId)
                         && QtyMatchesAudit(a.ChangesJson, m.MovementType, m.QtyDelta)
                         && Math.Abs((a.OccurredAt - m.CreatedAt).TotalSeconds) <= 10)
                .ToList();

            return strictNearby.Count == 1 ? FormatAuditReason(strictNearby[0].ChangesJson) : null;
        }

        static bool VariantMatchesAudit(string? changesJson, Guid? movementVariantId)
        {
            var (present, auditVariantId) = ReportAggregationHelpers.TryReadGuidProperty(changesJson, "ProductVariantId");
            return !present || auditVariantId == movementVariantId;
        }

        static bool QtyMatchesAudit(string? changesJson, string movementType, decimal movementQtyDelta)
        {
            var auditQty = ReportAggregationHelpers.TryReadDecimalProperty(changesJson, "QtyDelta");
            if (!auditQty.HasValue) return true;
            return movementType == MovementType.DamagedAdjustment
                ? Math.Abs(auditQty.Value) == Math.Abs(movementQtyDelta)
                : auditQty.Value == movementQtyDelta;
        }

        static string? FormatAuditReason(string? changesJson)
        {
            var reason = ReportAggregationHelpers.TryReadStringProperty(changesJson, "Reason");
            var action = ReportAggregationHelpers.TryReadStringProperty(changesJson, "Action");
            if (!string.IsNullOrWhiteSpace(action) && !string.IsNullOrWhiteSpace(reason))
                return $"{action}: {reason}";
            return !string.IsNullOrWhiteSpace(reason) ? reason : action;
        }

        var entries = new List<StockAdjustmentEntryDto>(movements.Count);
        foreach (var m in movements)
        {
            string? refLabel = null;
            string? reason = null;

            if (string.Equals(m.RefType, "StockCount", StringComparison.OrdinalIgnoreCase)
                && Guid.TryParse(m.RefId, out var scId)
                && stockCountMap.TryGetValue(scId, out var sc))
            {
                refLabel = sc.CountNumber;
                reason = sc.Notes;
            }
            else if (string.Equals(m.RefType, "StockDiscrepancyResolution", StringComparison.OrdinalIgnoreCase)
                && Guid.TryParse(m.RefId, out var dId)
                && discrepancyMap.TryGetValue(dId, out var disc))
            {
                refLabel = disc.InvoiceNumber;
                reason = disc.ResolutionNotes;
            }
            else
            {
                reason = ResolveAuditReason(m);
            }

            var vi = m.ProductVariantId.HasValue && variantMap.TryGetValue(m.ProductVariantId.Value, out var foundVariant)
                ? foundVariant
                : null;
            var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(m.CreatedAt, tz).DateTime);
            var unitCost = canViewCost ? m.UnitCost : 0m;
            var valueDelta = canViewCost ? Money.Round2(m.QtyDelta * m.UnitCost) : 0m;

            entries.Add(new StockAdjustmentEntryDto(
                MovementId: m.Id,
                Date: localDate,
                OccurredAt: m.CreatedAt,
                BranchId: m.BranchId,
                BranchName: branchMap.GetValueOrDefault(m.BranchId, string.Empty),
                ProductId: m.ProductId,
                ProductName: productNames.GetValueOrDefault(m.ProductId, string.Empty),
                ProductVariantId: m.ProductVariantId,
                VariantName: vi?.Name,
                Sku: vi?.Sku,
                MovementType: m.MovementType,
                QtyDelta: m.QtyDelta,
                UnitCost: unitCost,
                ValueDelta: valueDelta,
                RefType: m.RefType,
                RefId: m.RefId,
                ReferenceLabel: refLabel,
                Reason: reason,
                CreatedBy: m.CreatedBy,
                CreatedByName: m.CreatedBy.HasValue ? userMap.GetValueOrDefault(m.CreatedBy.Value) : null,
                DeviceId: m.DeviceId,
                OperationId: m.OperationId));
        }

        var byMovementType = entries
            .GroupBy(e => e.MovementType, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new StockAdjustmentTypeSummaryDto(
                MovementType: g.Key,
                Count: g.Count(),
                QtyAdded: g.Where(e => e.QtyDelta > 0).Sum(e => e.QtyDelta),
                QtyRemoved: g.Where(e => e.QtyDelta < 0).Sum(e => -e.QtyDelta),
                NetQtyDelta: g.Sum(e => e.QtyDelta),
                NetValueDelta: canViewCost ? g.Sum(e => e.ValueDelta) : 0m))
            .ToList();

        var byBranch = entries
            .GroupBy(e => new { e.BranchId, e.BranchName })
            .OrderBy(g => g.Key.BranchName, StringComparer.OrdinalIgnoreCase)
            .Select(g => new StockAdjustmentBranchSummaryDto(
                BranchId: g.Key.BranchId,
                BranchName: g.Key.BranchName,
                Count: g.Count(),
                QtyAdded: g.Where(e => e.QtyDelta > 0).Sum(e => e.QtyDelta),
                QtyRemoved: g.Where(e => e.QtyDelta < 0).Sum(e => -e.QtyDelta),
                NetQtyDelta: g.Sum(e => e.QtyDelta),
                NetValueDelta: canViewCost ? g.Sum(e => e.ValueDelta) : 0m))
            .ToList();

        return new StockAdjustmentsReportDto(
            From: request.From,
            To: request.To,
            TotalMovements: entries.Count,
            TotalQtyAdded: entries.Where(e => e.QtyDelta > 0).Sum(e => e.QtyDelta),
            TotalQtyRemoved: entries.Where(e => e.QtyDelta < 0).Sum(e => -e.QtyDelta),
            NetQtyDelta: entries.Sum(e => e.QtyDelta),
            NetValueDelta: canViewCost ? entries.Sum(e => e.ValueDelta) : 0m,
            ByMovementType: byMovementType,
            ByBranch: byBranch,
            Entries: entries);
    }

    private sealed record VariantLookup(string Name, string Sku);
    private sealed record StockCountLookup(string CountNumber, string? Notes);
    private sealed record DiscrepancyLookup(string InvoiceNumber, string? ResolutionNotes);
    private sealed record AuditLookup(Guid? BranchId, Guid? UserId, string EntityId, string Action, string? OperationId, string? ChangesJson, DateTimeOffset OccurredAt);
}
