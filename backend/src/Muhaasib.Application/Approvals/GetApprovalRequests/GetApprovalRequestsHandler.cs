using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Approvals.GetApprovalRequests;

public class GetApprovalRequestsHandler : IRequestHandler<GetApprovalRequestsQuery, PagedResult<ApprovalRequestDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetApprovalRequestsHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<PagedResult<ApprovalRequestDto>> Handle(GetApprovalRequestsQuery request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var query = _db.Set<ApprovalRequest>()
            .AsNoTracking()
            .Where(x => x.TenantId == _scope.TenantId);

        if (!_scope.IsOwner)
        {
            query = query.Where(x => x.RequesterUserId == _scope.UserId);
        }

        if (!string.IsNullOrWhiteSpace(request.Decision))
        {
            var decisionFilter = request.Decision.Trim().ToLowerInvariant();
            query = query.Where(x => x.Decision.ToLower() == decisionFilter);
        }

        if (!string.IsNullOrWhiteSpace(request.OperationType))
        {
            var opFilter = request.OperationType.Trim().ToLowerInvariant();
            query = query.Where(x => x.OperationType.ToLower() == opFilter);
        }

        if (request.BranchId.HasValue)
        {
            query = query.Where(x => x.BranchId == request.BranchId.Value);
        }

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : Math.Min(request.PageSize, 100);

        var totalCount = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(x => x.RequestedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = await ApprovalQueryHelper.MapManyAsync(_db, rows, ct);
        return new PagedResult<ApprovalRequestDto>(items, totalCount, page, pageSize);
    }
}
