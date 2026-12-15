using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Devices.RejectDevice;

public record RejectDeviceCommand(
    Guid Id,
    string? Reason = null,
    uint? ExpectedRowVersion = null)
    : IRequest<DeviceDto>, IRequiresOwner, IOnlineOnlyOperation;
