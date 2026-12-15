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

        if (request.LocationTypeId.HasValue || !string.IsNullOrWhiteSpace(request.LocationType))
        {
            var resolvedType = await LocationTypeResolver.ResolveAsync(
                _db, _scope.TenantId, request.LocationType, request.LocationTypeId, ct);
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
            branch.Deactivate();
        }

        await _db.SaveChangesAsync(ct);
    }
}
