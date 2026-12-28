using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Devices.RejectDevice;

public record RejectDeviceCommand(
    Guid Id,
    string? Reason = null,
    uint? ExpectedRowVersion = null)
    : IRequest<DeviceDto>, IRequiresOwner, IOnlineOnlyOperation, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"devices.reject:{Id}";
    public bool IdempotencyRequired => false;
}
