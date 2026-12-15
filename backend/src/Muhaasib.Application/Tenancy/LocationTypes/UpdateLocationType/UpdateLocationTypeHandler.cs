using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Tenancy.LocationTypes.UpdateLocationType;

public class UpdateLocationTypeHandler : IRequestHandler<UpdateLocationTypeCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;

    public UpdateLocationTypeHandler(IAppDbContext db, IAccessScope scope, IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _audit = audit;
    }

    public async Task Handle(UpdateLocationTypeCommand request, CancellationToken ct)
    {
        var def = await _db.Set<LocationTypeDefinition>()
            .FirstOrDefaultAsync(x => x.Id == request.Id && x.TenantId == _scope.TenantId, ct);
        if (def is null)
            throw new DomainValidationException("location_type_not_found",
                $"Location type '{request.Id}' was not found.");

        var wasHoldingInventory = def.HoldsInventory;
        def.Update(request.Name, request.MaintainsCashBalance, request.HoldsInventory, request.IsActive);

        // Keep linked branches (and legacy branches matching by canonical code without LocationTypeId) synchronized.
        var defCodeLower = def.Code.ToLowerInvariant();
        var linkedBranches = await _db.Set<Branch>()
            .Where(b => b.TenantId == _scope.TenantId
                     && (b.LocationTypeId == def.Id || (b.LocationTypeId == null && b.LocationType.ToLower() == defCodeLower)))
            .ToListAsync(ct);

        if (wasHoldingInventory && !def.HoldsInventory && linkedBranches.Count > 0)
        {
            await LocationTypeResolver.EnsureCanDisableHoldsInventoryAsync(
                _db, _scope.TenantId, linkedBranches.Select(b => b.Id).ToList(), ct);
        }

        foreach (var branch in linkedBranches)
        {
            branch.UpdateLocationType(def.Code, def.MaintainsCashBalance, def.HoldsInventory, def.Id);
        }

        await _audit.WriteAsync(
            branchId: null,
            action: "location_type_updated",
            entityType: "LocationTypeDefinition",
            entityId: def.Id.ToString(),
            changes: new
            {
                def.Code,
                def.Name,
                def.MaintainsCashBalance,
                def.HoldsInventory,
                def.IsActive
            },
            ct: ct);

        await _db.SaveChangesAsync(ct);
    }
}
