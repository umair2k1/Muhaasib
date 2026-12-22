using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.EmployeeAdvances.GetEmployeeAdvances;

public record GetEmployeeAdvancesQuery(
    Guid? EmployeeUserId = null,
    Guid? BranchId = null,
    string? AdvanceType = null,
    string? Status = null,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<EmployeeAdvanceDto>>, IRequiresOwner;

public class GetEmployeeAdvancesHandler : IRequestHandler<GetEmployeeAdvancesQuery, PagedResult<EmployeeAdvanceDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetEmployeeAdvancesHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<PagedResult<EmployeeAdvanceDto>> Handle(GetEmployeeAdvancesQuery request, CancellationToken ct)
    {
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 200);

        var query = _db.Set<EmployeeAdvance>()
            .AsNoTracking()
            .Where(a => a.TenantId == _scope.TenantId);

        if (request.EmployeeUserId.HasValue)
            query = query.Where(a => a.EmployeeUserId == request.EmployeeUserId.Value);

        if (request.BranchId.HasValue)
            query = query.Where(a => a.BranchId == request.BranchId.Value);

        if (!string.IsNullOrWhiteSpace(request.AdvanceType))
        {
            var normalizedType = EmployeeAdvanceType.ValidateOrThrow(request.AdvanceType);
            query = query.Where(a => a.AdvanceType == normalizedType);
        }

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var normalizedStatus = EmployeeAdvanceStatus.ValidateOrThrow(request.Status);
            query = query.Where(a => a.Status == normalizedStatus);
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(a => a.AdvanceDate)
            .ThenByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = await EmployeeAdvanceHelper.MapAdvanceDtosAsync(_db, _scope.TenantId, rows, ct);
        return new PagedResult<EmployeeAdvanceDto>(items, total, page, pageSize);
    }
}
