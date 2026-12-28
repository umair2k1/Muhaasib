using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Devices.RevokeDevice;

public record RevokeDeviceCommand(
    Guid Id,
    string? Reason = null,
    uint? ExpectedRowVersion = null)
    : IRequest<DeviceDto>, IRequiresOwner, IOnlineOnlyOperation, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"devices.revoke:{Id}";
    public bool IdempotencyRequired => false;
}
