using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Security;

namespace Muhaasib.Application.Security.RotateTenantKey;

public class RotateTenantKeyHandler : IRequestHandler<RotateTenantKeyCommand, TenantEncryptionKeyDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IHybridEncryptionService _crypto;

    public RotateTenantKeyHandler(
        IAppDbContext db,
        IAccessScope scope,
        IClientRequestContext clientContext,
        IBusinessClock clock,
        IAuditWriter audit,
        IHybridEncryptionService crypto)
    {
        _db = db;
        _scope = scope;
        _clientContext = clientContext;
        _clock = clock;
        _audit = audit;
        _crypto = crypto;
    }

    public async Task<TenantEncryptionKeyDto> Handle(RotateTenantKeyCommand request, CancellationToken ct)
    {
        var currentActive = await _db.Set<TenantEncryptionKey>()
            .FirstOrDefaultAsync(k => k.TenantId == _scope.TenantId && k.Status == EncryptionKeyStatus.Active, ct);

        var auditAction = currentActive is null ? "encryption_key.initialized" : "encryption_key.rotated";
        if (currentActive is not null)
        {
            currentActive.RotateOut(_scope.UserId, _clock.UtcNow);
        }

        var maxVersion = await KeyLifecycleHelper.GetMaxKeyVersionAsync(_db, _scope.TenantId, ct);
        var nextKey = await KeyLifecycleHelper.CreateNextActiveKeyAsync(
            _db,
            _crypto,
            _scope,
            _clientContext,
            _clock,
            _audit,
            maxVersion + 1,
            request.RecoveryPassphrase,
            auditAction,
            request.Reason,
            ct);

        await _db.SaveChangesAsync(ct);
        return KeyLifecycleHelper.ToDto(nextKey);
    }
}
