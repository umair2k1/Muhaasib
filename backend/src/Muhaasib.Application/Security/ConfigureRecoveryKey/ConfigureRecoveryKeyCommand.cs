using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Security.ConfigureRecoveryKey;

public record ConfigureRecoveryKeyCommand(string RecoveryPassphrase)
    : IRequest<TenantEncryptionKeyDto>, IRequiresOwner, IHighImpactOperation, IOnlineOnlyOperation, ISerializableRequest, ISecretBearingIdempotentRequest
{
    public string RequiredPermission => "settings:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "security.keys.recovery.configure";
    public bool IdempotencyRequired => false;
}
