using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Devices.ApproveDevice;

public record ApproveDeviceCommand(
    Guid Id,
    string? FriendlyName = null,
    uint? ExpectedRowVersion = null)
    : IRequest<DeviceDto>, IRequiresOwner, IOnlineOnlyOperation;
