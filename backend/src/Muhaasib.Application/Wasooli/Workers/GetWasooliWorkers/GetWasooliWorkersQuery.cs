using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Wasooli.Workers.GetWasooliWorkers;

public record GetWasooliWorkersQuery(bool IncludeInactive = false)
    : IRequest<IReadOnlyList<WasooliWorkerOptionDto>>, IReadOnlyRequest, IRequiresPermission
{
    public string RequiredPermission => PermissionCatalog.WasooliManage;
}

public class GetWasooliWorkersHandler
    : IRequestHandler<GetWasooliWorkersQuery, IReadOnlyList<WasooliWorkerOptionDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetWasooliWorkersHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<WasooliWorkerOptionDto>> Handle(
        GetWasooliWorkersQuery request,
        CancellationToken ct)
    {
        await WasooliHelper.EnsureManageAccessAsync(
            _db, _scope, "You do not have permission to list wasooli workers.", ct);

        var query = _db.Set<User>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId == _scope.TenantId);

        if (!request.IncludeInactive)
            query = query.Where(u => u.IsActive);

        return await query
            .OrderBy(u => u.DisplayName)
            .ThenBy(u => u.Id)
            .Select(u => new WasooliWorkerOptionDto(u.Id, u.DisplayName, u.IsActive))
            .ToListAsync(ct);
    }
}
