using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Approvals.GetApprovalThresholds;

public record GetApprovalThresholdsQuery(
    string? OperationType = null,
    Guid? WorkerUserId = null) : IRequest<IReadOnlyList<ApprovalThresholdDto>>, IReadOnlyRequest, IRequiresOwner;

public class GetApprovalThresholdsHandler : IRequestHandler<GetApprovalThresholdsQuery, IReadOnlyList<ApprovalThresholdDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetApprovalThresholdsHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<ApprovalThresholdDto>> Handle(GetApprovalThresholdsQuery request, CancellationToken ct)
    {
        var query = _db.Set<ApprovalThreshold>()
            .AsNoTracking()
            .Where(t => t.TenantId == _scope.TenantId);

        if (!string.IsNullOrWhiteSpace(request.OperationType))
        {
            var canonicalOp = ApprovalThreshold.NormalizeOperationType(request.OperationType);
            query = query.Where(t => t.OperationType == canonicalOp);
        }

        if (request.WorkerUserId.HasValue)
        {
            query = query.Where(t => t.WorkerUserId == request.WorkerUserId.Value);
        }

        var items = await query
            .OrderBy(t => t.OperationType)
            .ThenBy(t => t.WorkerUserId.HasValue)
            .ThenBy(t => t.UpdatedAt)
            .ToListAsync(ct);

        if (items.Count == 0)
            return Array.Empty<ApprovalThresholdDto>();

        var userIds = items
            .SelectMany(x => x.WorkerUserId.HasValue
                ? new[] { x.WorkerUserId.Value, x.UpdatedByUserId }
                : new[] { x.UpdatedByUserId })
            .Distinct()
            .ToList();

        var users = await _db.Set<User>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId == _scope.TenantId && userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        return items.Select(t =>
        {
            string? workerName = null;
            if (t.WorkerUserId.HasValue)
                users.TryGetValue(t.WorkerUserId.Value, out workerName);

            users.TryGetValue(t.UpdatedByUserId, out var updatedByName);

            return new ApprovalThresholdDto(
                t.Id,
                t.OperationType,
                t.WorkerUserId,
                workerName,
                t.ThresholdAmount,
                t.UpdatedByUserId,
                updatedByName,
                t.UpdatedAt,
                t.RowVersion);
        }).ToList();
    }
}
