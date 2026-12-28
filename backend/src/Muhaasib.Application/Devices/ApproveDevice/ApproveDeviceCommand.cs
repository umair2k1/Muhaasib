using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Devices.ApproveDevice;

public record ApproveDeviceCommand(
    Guid Id,
    string? FriendlyName = null,
    uint? ExpectedRowVersion = null)
    : IRequest<DeviceDto>, IRequiresOwner, IOnlineOnlyOperation, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"devices.approve:{Id}";
    public bool IdempotencyRequired => false;
}
