using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Devices;
using Muhaasib.Application.Devices.ApproveDevice;
using Muhaasib.Application.Devices.DeleteDevice;
using Muhaasib.Application.Devices.EnrollDevice;
using Muhaasib.Application.Devices.GetDevices;
using Muhaasib.Application.Devices.RejectDevice;
using Muhaasib.Application.Devices.RevokeDevice;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/devices")]
public class DevicesController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly ITenantResolver _tenantResolver;

    public DevicesController(IMediator mediator, ITenantResolver tenantResolver)
    {
        _mediator = mediator;
        _tenantResolver = tenantResolver;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<DeviceDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<DeviceDto>>> List(
        [FromQuery] string? status = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetDevicesQuery(status), ct));

    [HttpPost("enroll")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    [ProducesResponseType(typeof(DeviceEnrollmentResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<DeviceEnrollmentResult>> Enroll([FromBody] EnrollDeviceBody body, CancellationToken ct)
    {
        var tenantId = body.TenantId ?? Guid.Empty;
        if (tenantId == Guid.Empty)
        {
            var profile = (Request.Host.HasValue
                    ? await _tenantResolver.ResolveFromHostAsync(Request.Host.Value ?? string.Empty, ct)
                    : null)
                ?? await _tenantResolver.ResolveActiveBusinessAsync(ct);

            if (profile is null || profile.TenantId == Guid.Empty)
            {
                throw new DomainException("tenant_not_found", "No active business could be resolved for this deployment.");
            }

            tenantId = profile.TenantId;
        }

        var result = await _mediator.Send(new EnrollDeviceCommand(
            body.Email,
            body.Password,
            body.FriendlyName,
            body.Platform,
            body.DeviceId,
            tenantId), ct);

        return Ok(result);
    }

    [HttpPost("{id:guid}/approve")]
    [ProducesResponseType(typeof(DeviceDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DeviceDto>> Approve(Guid id, [FromBody] ApproveDeviceBody? body, CancellationToken ct)
        => Ok(await _mediator.Send(new ApproveDeviceCommand(id, body?.FriendlyName, body?.ExpectedRowVersion), ct));

    [HttpPost("{id:guid}/reject")]
    [ProducesResponseType(typeof(DeviceDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DeviceDto>> Reject(Guid id, [FromBody] DeviceDecisionReasonBody? body, CancellationToken ct)
        => Ok(await _mediator.Send(new RejectDeviceCommand(id, body?.Reason, body?.ExpectedRowVersion), ct));

    [HttpPost("{id:guid}/revoke")]
    [ProducesResponseType(typeof(DeviceDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DeviceDto>> Revoke(Guid id, [FromBody] DeviceDecisionReasonBody? body, CancellationToken ct)
        => Ok(await _mediator.Send(new RevokeDeviceCommand(id, body?.Reason, body?.ExpectedRowVersion), ct));

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(
        Guid id,
        [FromQuery] uint? expectedRowVersion = null,
        [FromQuery] string? reason = null,
        CancellationToken ct = default)
    {
        await _mediator.Send(new DeleteDeviceCommand(id, expectedRowVersion, reason), ct);
        return NoContent();
    }
}

public record EnrollDeviceBody(
    string Email,
    string Password,
    string? FriendlyName = null,
    string? Platform = null,
    string? DeviceId = null,
    Guid? TenantId = null);

public record ApproveDeviceBody(string? FriendlyName = null, uint? ExpectedRowVersion = null);

public record DeviceDecisionReasonBody(string? Reason = null, uint? ExpectedRowVersion = null);
