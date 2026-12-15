using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Tenancy.Branches.CreateBranch;

public class CreateBranchHandler : IRequestHandler<CreateBranchCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;

    public CreateBranchHandler(IAppDbContext db, IAccessScope scope, IBusinessClock clock)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
    }

    public async Task<Guid> Handle(CreateBranchCommand request, CancellationToken ct)
    {
        var normalizedCode = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        var exists = await _db.Set<Branch>().AnyAsync(b => b.Code == normalizedCode, ct);
        if (exists) throw new DomainException("branch_code_taken", $"Branch code '{normalizedCode}' is already in use.");

        var resolvedType = await LocationTypeResolver.ResolveAsync(
            _db, _scope.TenantId, request.LocationType, request.LocationTypeId, ct);

        var branch = Branch.Create(
            _scope.TenantId,
            normalizedCode,
            request.Name,
            _clock.UtcNow,
            resolvedType.Code,
            resolvedType.MaintainsCashBalance,
            resolvedType.HoldsInventory,
            resolvedType.LocationTypeId);
        branch.UpdateProfile(request.Name, request.Address, request.Phone, request.Email, request.Gstin);

        await _db.Set<Branch>().AddAsync(branch, ct);
        await _db.SaveChangesAsync(ct);
        return branch.Id;
    }
}
