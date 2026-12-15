using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Tenancy.Branches.UpdateBranch;

public class UpdateBranchHandler : IRequestHandler<UpdateBranchCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public UpdateBranchHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task Handle(UpdateBranchCommand request, CancellationToken ct)
    {
        var branch = await _db.Set<Branch>().FirstOrDefaultAsync(b => b.Id == request.Id, ct);
        if (branch is null)
            throw new DomainException("branch_not_found", $"Branch with ID '{request.Id}' was not found.");

        branch.UpdateProfile(request.Name, request.Address, request.Phone, request.Email, request.Gstin);

        var isSameTypeById = request.LocationTypeId.HasValue && branch.LocationTypeId == request.LocationTypeId.Value;
        string? normalizedRequestType = null;
        if (!request.LocationTypeId.HasValue && !string.IsNullOrWhiteSpace(request.LocationType))
        {
            try
            {
                normalizedRequestType = LocationTypeCodes.Normalize(request.LocationType);
            }
            catch (ArgumentException)
            {
                // Let ResolveAsync validate invalid syntax and throw DomainValidationException.
            }
        }
        var isSameTypeByCode = !request.LocationTypeId.HasValue
            && normalizedRequestType is not null
            && string.Equals(normalizedRequestType, branch.LocationType, StringComparison.OrdinalIgnoreCase);

        if ((request.LocationTypeId.HasValue || !string.IsNullOrWhiteSpace(request.LocationType))
            && !isSameTypeById
            && !isSameTypeByCode)
        {
            var resolvedType = await LocationTypeResolver.ResolveAsync(
                _db, _scope.TenantId, request.LocationType, request.LocationTypeId, ct);

            if (branch.HoldsInventory && !resolvedType.HoldsInventory)
            {
                await LocationTypeResolver.EnsureCanDisableHoldsInventoryAsync(
                    _db, _scope.TenantId, new[] { branch.Id }, ct);
            }

            branch.UpdateLocationType(
                resolvedType.Code,
                resolvedType.MaintainsCashBalance,
                resolvedType.HoldsInventory,
                resolvedType.LocationTypeId);
        }

        if (request.IsActive && !branch.IsActive)
        {
            branch.Activate();
        }
        else if (!request.IsActive && branch.IsActive)
        {
            await LocationTypeResolver.EnsureCanDeactivateBranchAsync(_db, _scope.TenantId, branch.Id, ct);
            branch.Deactivate();
        }

        await _db.SaveChangesAsync(ct);
    }
}
