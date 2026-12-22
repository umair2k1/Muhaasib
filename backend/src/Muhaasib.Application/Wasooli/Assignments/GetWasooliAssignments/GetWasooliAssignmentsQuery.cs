using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli.Assignments.GetWasooliAssignments;

public record GetWasooliAssignmentsQuery(
    Guid? WorkerUserId = null,
    Guid? CustomerId = null,
    Guid? BranchId = null,
    string? Status = null,
    int RecentPaymentsLimit = 10,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<WasooliAssignmentDto>>, IReadOnlyRequest, IRequiresAnyPermission
{
    private static readonly IReadOnlyList<string> AllowedPermissions =
        [PermissionCatalog.WasooliCollect, PermissionCatalog.WasooliManage];
    public IReadOnlyList<string> RequiredAnyPermissions => AllowedPermissions;
}

public class GetWasooliAssignmentsHandler
    : IRequestHandler<GetWasooliAssignmentsQuery, PagedResult<WasooliAssignmentDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetWasooliAssignmentsHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<PagedResult<WasooliAssignmentDto>> Handle(
        GetWasooliAssignmentsQuery request,
        CancellationToken ct)
    {
        var access = await WasooliHelper.LoadLiveAccessAsync(_db, _scope, ct);
        var isManager = WasooliHelper.HasManageAccess(access);

        if (!isManager && !WasooliHelper.HasCollectAccess(access))
            throw new DomainException("forbidden", "You do not have permission to view wasooli assignments.");

        Guid? effectiveWorkerId = request.WorkerUserId;
        if (!isManager)
        {
            if (request.WorkerUserId.HasValue && request.WorkerUserId.Value != _scope.UserId)
                throw new DomainException("forbidden", "Workers can only view their own assigned customers.");
            effectiveWorkerId = _scope.UserId;
        }

        var query = _db.Set<WasooliAssignment>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == _scope.TenantId);

        if (effectiveWorkerId.HasValue)
            query = query.Where(a => a.WorkerUserId == effectiveWorkerId.Value);

        if (request.CustomerId.HasValue)
            query = query.Where(a => a.CustomerId == request.CustomerId.Value);

        if (request.BranchId.HasValue)
            query = query.Where(a => a.BranchId == request.BranchId.Value);

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!WasooliAssignmentStatus.TryNormalize(request.Status, out var canonicalStatus))
                throw new DomainValidationException("invalid_wasooli_assignment_status", $"Invalid assignment status '{request.Status}'.");
            query = query.Where(a => a.Status == canonicalStatus);
        }

        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 200);
        var recentLimit = Math.Clamp(request.RecentPaymentsLimit, 0, 50);

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(a => a.Status == WasooliAssignmentStatus.Active)
            .ThenBy(a => a.DueDate == null)
            .ThenBy(a => a.DueDate)
            .ThenByDescending(a => a.CreatedAt)
            .Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue))
            .Take(pageSize)
            .ToListAsync(ct);

        var items = await WasooliHelper.BuildAssignmentDtosAsync(_db, _scope.TenantId, rows, recentLimit, ct);
        return new PagedResult<WasooliAssignmentDto>(items, total, page, pageSize);
    }
}
