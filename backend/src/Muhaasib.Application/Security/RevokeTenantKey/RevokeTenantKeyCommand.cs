using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Security.RevokeTenantKey;

public record RevokeTenantKeyCommand(
    int KeyVersion,
    string? Reason = null,
    string? ReplacementRecoveryPassphrase = null)
    : IRequest<RevokeTenantKeyResult>, IRequiresOwner, IHighImpactOperation, IOnlineOnlyOperation, ISerializableRequest, ISecretBearingIdempotentRequest
{
    public string RequiredPermission => "settings:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"security.keys.revoke:{KeyVersion}";
    public bool IdempotencyRequired => false;
}
