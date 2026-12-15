using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Common;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Tenancy.LocationTypes.CreateLocationType;

public class CreateLocationTypeHandler : IRequestHandler<CreateLocationTypeCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;

    public CreateLocationTypeHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
    }

    public async Task<Guid> Handle(CreateLocationTypeCommand request, CancellationToken ct)
    {
        string normalizedCode;
        try
        {
            normalizedCode = LocationTypeCodes.Normalize(request.Code);
        }
        catch (ArgumentException ex)
        {
            throw new DomainValidationException("invalid_location_type", ex.Message);
        }

        var exists = await _db.Set<LocationTypeDefinition>()
            .AnyAsync(x => x.TenantId == _scope.TenantId && x.Code.ToLower() == normalizedCode.ToLower(), ct);
        if (exists)
            throw new DomainValidationException("location_type_code_taken",
                $"Location type code '{normalizedCode}' already exists.");

        var def = LocationTypeDefinition.Create(
            _scope.TenantId,
            normalizedCode,
            request.Name,
            request.MaintainsCashBalance,
            request.HoldsInventory,
            isBuiltIn: LocationTypeCodes.IsBuiltIn(normalizedCode),
            createdAt: _clock.UtcNow);

        await _db.Set<LocationTypeDefinition>().AddAsync(def, ct);

        await _audit.WriteAsync(
            branchId: null,
            action: "location_type_created",
            entityType: "LocationTypeDefinition",
            entityId: def.Id.ToString(),
            changes: new
            {
                def.Code,
                def.Name,
                def.MaintainsCashBalance,
                def.HoldsInventory
            },
            ct: ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PersistenceExceptionHelper.IsUniqueViolation(
            ex, "ux_location_types_tenant_code", "ux_location_types_tenant_lower_code"))
        {
            throw new DomainValidationException("location_type_code_taken",
                $"Location type code '{normalizedCode}' already exists.");
        }
        return def.Id;
    }
}
