using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Devices.EnrollDevice;

public record EnrollDeviceCommand(
    string Email,
    string Password,
    string? FriendlyName = null,
    string? Platform = null,
    string? DeviceId = null,
    Guid TenantId = default)
    : IRequest<DeviceEnrollmentResult>, IAnonymousTenantRequest, IOnlineOnlyOperation, ISerializableRequest;
