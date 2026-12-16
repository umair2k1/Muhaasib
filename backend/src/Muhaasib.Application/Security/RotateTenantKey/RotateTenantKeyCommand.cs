using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Security.RotateTenantKey;

public record RotateTenantKeyCommand(
    string? RecoveryPassphrase = null,
    string? Reason = null)
    : IRequest<TenantEncryptionKeyDto>, IRequiresOwner, IHighImpactOperation, IOnlineOnlyOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "settings:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "security.keys.rotate";
    public bool IdempotencyRequired => false;
}
