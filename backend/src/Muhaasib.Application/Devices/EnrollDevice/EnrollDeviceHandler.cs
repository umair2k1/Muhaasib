using MediatR;
using Microsoft.Extensions.Caching.Memory;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Identity;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Devices.EnrollDevice;

public class EnrollDeviceHandler : IRequestHandler<EnrollDeviceCommand, DeviceEnrollmentResult>
{
    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly ICorrelationContextAccessor _correlation;
    private readonly IMemoryCache? _cache;
    private readonly DeviceStatusCacheCoordinator? _deviceCoordinator;
    private readonly TransactionPostCommitContext? _postCommit;
    private readonly IOperationContext? _operationContext;

    public EnrollDeviceHandler(
        IAppDbContext db,
        IPasswordHasher hasher,
        IBusinessClock clock,
        IClientRequestContext clientContext,
        ICorrelationContextAccessor correlation,
        IMemoryCache? cache = null,
        DeviceStatusCacheCoordinator? deviceCoordinator = null,
        TransactionPostCommitContext? postCommit = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _hasher = hasher;
        _clock = clock;
        _clientContext = clientContext;
        _correlation = correlation;
        _cache = cache;
        _deviceCoordinator = deviceCoordinator;
        _postCommit = postCommit;
        _operationContext = operationContext;
    }

    public async Task<DeviceEnrollmentResult> Handle(EnrollDeviceCommand request, CancellationToken ct)
    {
        var deviceId = DeviceEnrollmentHelper.ResolveDeviceId(request.DeviceId, _clientContext);
        var (user, access) = await DeviceEnrollmentHelper.AuthenticateAsync(
            _db, _hasher, request.TenantId, request.Email, request.Password, ct);

        var (device, mutated) = await DeviceEnrollmentHelper.EnsureEnrolledOrBootstrapAsync(
            _db,
            user,
            access,
            deviceId,
            request.FriendlyName,
            request.Platform,
            _clock.UtcNow,
            _correlation.CorrelationId,
            allowReRequestRejected: true,
            ct,
            _cache,
            _deviceCoordinator,
            _postCommit,
            RequestAttribution.ResolveOperationId(_operationContext, _clientContext));

        if (device.Status == DeviceStatus.Revoked)
        {
            throw new DomainValidationException(
                "device_revoked",
                "This device has been revoked and cannot be re-enrolled with the same device identifier.");
        }

        if (mutated)
        {
            await _db.SaveChangesAsync(ct);
        }

        return new DeviceEnrollmentResult(
            device.Id,
            device.DeviceId,
            device.FriendlyName,
            device.Platform,
            device.Status,
            device.EnrolledAt);
    }
}
