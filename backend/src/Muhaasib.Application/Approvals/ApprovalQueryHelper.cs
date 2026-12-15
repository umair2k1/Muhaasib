using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Approvals;

internal static class ApprovalQueryHelper
{
    public static async Task<ApprovalRequestDto> MapOneAsync(
        IAppDbContext db,
        ApprovalRequest item,
        CancellationToken ct)
    {
        var mapped = await MapManyCoreAsync(db, new[] { item }, ct);
        return mapped[0];
    }

    public static async Task<IReadOnlyList<ApprovalRequestDto>> MapManyAsync(
        IAppDbContext db,
        IReadOnlyList<ApprovalRequest> items,
        CancellationToken ct)
    {
        if (items.Count == 0)
            return Array.Empty<ApprovalRequestDto>();

        return await MapManyCoreAsync(db, items, ct);
    }

    private static async Task<IReadOnlyList<ApprovalRequestDto>> MapManyCoreAsync(
        IAppDbContext db,
        IReadOnlyList<ApprovalRequest> items,
        CancellationToken ct)
    {
        var tenantId = items[0].TenantId;

        var branchIds = items
            .Where(x => x.BranchId.HasValue)
            .Select(x => x.BranchId!.Value)
            .Distinct()
            .ToList();

        var branches = branchIds.Count == 0
            ? new Dictionary<Guid, (string Code, string Name)>()
            : await db.Set<Branch>().IgnoreQueryFilters().AsNoTracking()
                .Where(b => b.TenantId == tenantId && branchIds.Contains(b.Id))
                .ToDictionaryAsync(b => b.Id, b => (b.Code, b.Name), ct);

        var userIds = items
            .SelectMany(x => x.ApproverUserId.HasValue
                ? new[] { x.RequesterUserId, x.ApproverUserId.Value }
                : new[] { x.RequesterUserId })
            .Distinct()
            .ToList();

        var users = userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<User>().IgnoreQueryFilters().AsNoTracking()
                .Where(u => u.TenantId == tenantId && userIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        return items.Select(ar =>
        {
            string? branchCode = null;
            string? branchName = null;
            if (ar.BranchId.HasValue && branches.TryGetValue(ar.BranchId.Value, out var bInfo))
            {
                branchCode = bInfo.Code;
                branchName = bInfo.Name;
            }

            users.TryGetValue(ar.RequesterUserId, out var reqName);
            string? appName = null;
            if (ar.ApproverUserId.HasValue)
            {
                users.TryGetValue(ar.ApproverUserId.Value, out appName);
            }

            return new ApprovalRequestDto(
                ar.Id,
                ar.TenantId,
                ar.BranchId,
                branchCode,
                branchName,
                ar.OperationType,
                ar.EntityType,
                ar.EntityId,
                ar.RequesterUserId,
                reqName,
                ar.RequesterDeviceId,
                ar.RequestedAt,
                ar.RequestedValue,
                ar.BaselineValue,
                ar.RequestReason,
                ar.MetadataJson,
                ar.Decision,
                ar.ApproverUserId,
                appName,
                ar.ApproverDeviceId,
                ar.DecidedAt,
                ar.DecisionComment,
                ar.RowVersion);
        }).ToList();
    }
}
