using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Tenancy.LocationTypes.GetLocationTypes;

public class GetLocationTypesHandler : IRequestHandler<GetLocationTypesQuery, IReadOnlyList<LocationTypeDto>>
{
    private readonly IAppDbContext _db;

    public GetLocationTypesHandler(IAppDbContext db) => _db = db;

    public async Task<IReadOnlyList<LocationTypeDto>> Handle(GetLocationTypesQuery request, CancellationToken ct)
    {
        var query = _db.Set<LocationTypeDefinition>().AsNoTracking();
        if (!request.IncludeInactive)
            query = query.Where(x => x.IsActive);

        return await query
            .OrderByDescending(x => x.IsBuiltIn)
            .ThenBy(x => x.Name)
            .Select(x => new LocationTypeDto(
                x.Id,
                x.Code,
                x.Name,
                x.MaintainsCashBalance,
                x.HoldsInventory,
                x.IsBuiltIn,
                x.IsActive))
            .ToListAsync(ct);
    }
}
