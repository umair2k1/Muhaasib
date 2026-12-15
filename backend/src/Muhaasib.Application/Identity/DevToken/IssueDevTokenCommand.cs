using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Identity.DevToken;

public record IssueDevTokenCommand(
    Guid TenantId,
    Guid UserId,
    Guid BranchId,
    string? DeviceId = null) : IRequest<DevTokenResult>, IAnonymousTenantRequest;

public record DevTokenResult(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    Guid TenantId,
    Guid UserId,
    Guid BranchId,
    string DeviceId);

public class IssueDevTokenHandler : IRequestHandler<IssueDevTokenCommand, DevTokenResult>
{
    private readonly IAppDbContext _db;
    private readonly IJwtTokenService _jwt;

    public IssueDevTokenHandler(IAppDbContext db, IJwtTokenService jwt)
    {
        _db = db;
        _jwt = jwt;
    }

    public async Task<DevTokenResult> Handle(IssueDevTokenCommand request, CancellationToken ct)
    {
        var resolvedDeviceId = string.IsNullOrWhiteSpace(request.DeviceId)
            ? null
            : Device.NormalizeDeviceId(request.DeviceId);

        var tenantExists = await _db.Set<Tenant>().IgnoreQueryFilters()
            .AnyAsync(t => t.Id == request.TenantId, ct);

        if (tenantExists)
        {
            var approvedQuery = _db.Set<Device>().IgnoreQueryFilters()
                .AsNoTracking()
                .Where(d => d.TenantId == request.TenantId && d.Status == DeviceStatus.Approved);

            string? approvedDeviceId = resolvedDeviceId is not null
                ? await approvedQuery.Where(d => d.DeviceId == resolvedDeviceId).Select(d => d.DeviceId).FirstOrDefaultAsync(ct)
                : await approvedQuery.OrderBy(d => d.ApprovedAt).Select(d => d.DeviceId).FirstOrDefaultAsync(ct);

            if (string.IsNullOrWhiteSpace(approvedDeviceId))
            {
                throw new DomainException("device_not_approved",
                    "No approved device exists for this tenant. Enroll and approve a device before requesting a dev token.");
            }

            resolvedDeviceId = approvedDeviceId;
        }
        else
        {
            resolvedDeviceId ??= "dev-swagger-device";
        }

        var (token, expires) = _jwt.IssueAccessToken(
            request.UserId,
            request.TenantId,
            allBranches: true,
            new[] { request.BranchId },
            PermissionCatalog.All,
            tokenVersion: 1,
            isOwner: true,
            deviceId: resolvedDeviceId);

        return new DevTokenResult(token, expires, request.TenantId, request.UserId, request.BranchId, resolvedDeviceId);
    }
}
