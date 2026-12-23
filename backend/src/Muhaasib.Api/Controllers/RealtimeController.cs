using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Realtime;
using Muhaasib.Application.Realtime.AuthorizeRealtimeSubscription;

namespace Muhaasib.Api.Controllers;

/// <summary>
/// Server-Sent Events (SSE) endpoint emitting business-scoped, display-trigger-only refresh hints
/// after server database transactions commit (requirements.md §16.1, §24, invariant 22).
/// </summary>
[ApiController]
[Route("api/realtime")]
public class RealtimeController : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan KeepaliveInterval = TimeSpan.FromSeconds(25);

    private readonly IMediator _mediator;
    private readonly IRealtimeEventStream _stream;
    private readonly IBusinessClock _clock;
    private readonly IAccessScope _scope;
    private readonly TokenVersionCacheCoordinator _tokenVersionCoordinator;
    private readonly DeviceStatusCacheCoordinator _deviceStatusCoordinator;

    public RealtimeController(
        IMediator mediator,
        IRealtimeEventStream stream,
        IBusinessClock clock,
        IAccessScope scope,
        TokenVersionCacheCoordinator tokenVersionCoordinator,
        DeviceStatusCacheCoordinator deviceStatusCoordinator)
    {
        _mediator = mediator;
        _stream = stream;
        _clock = clock;
        _scope = scope;
        _tokenVersionCoordinator = tokenVersionCoordinator;
        _deviceStatusCoordinator = deviceStatusCoordinator;
    }

    [HttpGet("events")]
    [AllowNullBranchContext]
    [Produces("text/event-stream")]
    [ProducesResponseType(typeof(RealtimeRefreshEvent), StatusCodes.Status200OK, "text/event-stream")]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task StreamEvents(
        [FromQuery] Guid? branchId,
        [FromHeader(Name = "Last-Event-ID")] string? lastEventId,
        CancellationToken ct)
    {
        var tokenExpiresAt = ParseTokenExpiryDeadline();
        if (tokenExpiresAt.HasValue && tokenExpiresAt.Value <= _clock.UtcNow)
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        // Capture invalidation epochs BEFORE live-DB auth so a revocation committing between
        // authorization and hub registration cannot leave a stale subscription alive.
        var preAuthUserEpoch = _scope.IsAuthenticated && _scope.UserId != Guid.Empty
            ? _tokenVersionCoordinator.GetEpoch(_scope.UserId)
            : (long?)null;
        var preAuthDeviceId = _scope.DeviceId;
        var preAuthDeviceEpoch = _scope.IsAuthenticated
            && _scope.TenantId != Guid.Empty
            && !string.IsNullOrWhiteSpace(preAuthDeviceId)
            ? _deviceStatusCoordinator.GetEpoch(_scope.TenantId, preAuthDeviceId)
            : (long?)null;

        // Authorize and check live token version / device approval BEFORE flushing SSE headers.
        var context = await _mediator.Send(new AuthorizeRealtimeSubscriptionQuery(branchId), ct);

        using var subscription = _stream.Subscribe(context, lastEventId, ct);

        // Re-check invalidation epochs AFTER registering in the hub (post-subscribe revocations
        // already find and cancel the entry via DisconnectUser/DisconnectDevice).
        if ((preAuthUserEpoch.HasValue && _tokenVersionCoordinator.GetEpoch(context.UserId) != preAuthUserEpoch.Value)
            || (preAuthDeviceEpoch.HasValue
                && string.Equals(preAuthDeviceId, context.DeviceId, StringComparison.Ordinal)
                && _deviceStatusCoordinator.GetEpoch(context.TenantId, context.DeviceId) != preAuthDeviceEpoch.Value))
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-cache, no-store";
        Response.Headers["X-Accel-Buffering"] = "no";
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        var streamCt = subscription.DisconnectToken;
        try
        {
            await WriteEventAsync(subscription.InitialEvent, streamCt);
            foreach (var missed in subscription.MissedEvents)
            {
                await WriteEventAsync(missed, streamCt);
            }

            while (!streamCt.IsCancellationRequested)
            {
                var waitInterval = KeepaliveInterval;
                if (tokenExpiresAt.HasValue)
                {
                    var remaining = tokenExpiresAt.Value - _clock.UtcNow;
                    if (remaining <= TimeSpan.Zero)
                    {
                        break;
                    }
                    if (remaining < waitInterval)
                    {
                        waitInterval = remaining;
                    }
                }

                using var keepaliveCts = CancellationTokenSource.CreateLinkedTokenSource(streamCt);
                keepaliveCts.CancelAfter(waitInterval);
                try
                {
                    var hasData = await subscription.Reader.WaitToReadAsync(keepaliveCts.Token);
                    if (!hasData)
                    {
                        break;
                    }

                    while (subscription.Reader.TryRead(out var nextEvent))
                    {
                        if (tokenExpiresAt.HasValue && tokenExpiresAt.Value <= _clock.UtcNow)
                        {
                            return;
                        }
                        await WriteEventAsync(nextEvent, streamCt);
                    }
                }
                catch (OperationCanceledException) when (!streamCt.IsCancellationRequested)
                {
                    if (tokenExpiresAt.HasValue && tokenExpiresAt.Value <= _clock.UtcNow)
                    {
                        break;
                    }
                    await Response.WriteAsync(": keepalive\n\n", streamCt);
                    await Response.Body.FlushAsync(streamCt);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on client disconnect, token expiry, or live revocation disconnect.
        }
    }

    private DateTimeOffset? ParseTokenExpiryDeadline()
    {
        var expClaim = User.FindFirst("exp")?.Value;
        if (long.TryParse(expClaim, out var expSeconds))
        {
            return DateTimeOffset.FromUnixTimeSeconds(expSeconds);
        }
        return null;
    }

    private async Task WriteEventAsync(RealtimeRefreshEvent evt, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(evt, JsonOptions);
        await Response.WriteAsync($"id: {evt.EventId}\nevent: {evt.Type}\ndata: {payload}\n\n", ct);
        await Response.Body.FlushAsync(ct);
    }
}
