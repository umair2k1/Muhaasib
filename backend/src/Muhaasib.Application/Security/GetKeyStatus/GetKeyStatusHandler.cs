using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Security;

namespace Muhaasib.Application.Security.GetKeyStatus;

public class GetKeyStatusHandler : IRequestHandler<GetKeyStatusQuery, IReadOnlyList<TenantEncryptionKeyDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetKeyStatusHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<TenantEncryptionKeyDto>> Handle(GetKeyStatusQuery request, CancellationToken ct)
    {
        var keys = await _db.Set<TenantEncryptionKey>()
            .AsNoTracking()
            .Where(k => k.TenantId == _scope.TenantId)
            .OrderByDescending(k => k.KeyVersion)
            .ToListAsync(ct);

        return keys.Select(KeyLifecycleHelper.ToDto).ToList();
    }
}
