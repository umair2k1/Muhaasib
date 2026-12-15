using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Devices.GetDevices;

public record GetDevicesQuery(string? Status = null)
    : IRequest<IReadOnlyList<DeviceDto>>, IReadOnlyRequest, IRequiresOwner;
