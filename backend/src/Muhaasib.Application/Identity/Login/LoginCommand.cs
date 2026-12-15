using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Login;

public record LoginCommand(
    string Email,
    string Password,
    Guid TenantId = default,
    string? DeviceId = null,
    string? DeviceName = null,
    string? Platform = null)
    : IRequest<LoginResult>, IAnonymousTenantRequest, IOnlineOnlyOperation, ISerializableRequest;

public record LoginResult(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    Guid UserId,
    string DisplayName,
    Guid TenantId,
    bool AllBranches,
    IReadOnlyList<Guid> BranchIds,
    IReadOnlyList<string> Permissions,
    string RawRefreshToken,
    bool IsOwner = false,
    string? DeviceId = null,
    string? DenialCode = null,
    string? DenialMessage = null,
    string? DeviceStatus = null);
