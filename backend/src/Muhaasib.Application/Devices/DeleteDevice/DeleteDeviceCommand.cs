using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Devices.DeleteDevice;

public record DeleteDeviceCommand(
    Guid Id,
    uint? ExpectedRowVersion = null,
    string? Reason = null)
    : IRequest, IRequiresOwner, IOnlineOnlyOperation, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"devices.delete:{Id}";
    public bool IdempotencyRequired => false;
}
