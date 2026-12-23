using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Abstractions;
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

    public RealtimeController(
        IMediator mediator,
        IRealtimeEventStream stream,
        IBusinessClock clock)
    {
        _mediator = mediator;
        _stream = stream;
        _clock = clock;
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
        // Authorize and check live token version / device approval BEFORE flushing SSE headers.
        var context = await _mediator.Send(new AuthorizeRealtimeSubscriptionQuery(branchId), ct);

        using var expiryCts = CreateTokenExpiryCts(ct);
        using var subscription = _stream.Subscribe(context, lastEventId, expiryCts.Token);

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
                using var keepaliveCts = CancellationTokenSource.CreateLinkedTokenSource(streamCt);
                keepaliveCts.CancelAfter(KeepaliveInterval);
                try
                {
                    var hasData = await subscription.Reader.WaitToReadAsync(keepaliveCts.Token);
                    if (!hasData)
                    {
                        break;
                    }

                    while (subscription.Reader.TryRead(out var nextEvent))
                    {
                        await WriteEventAsync(nextEvent, streamCt);
                    }
                }
                catch (OperationCanceledException) when (!streamCt.IsCancellationRequested)
                {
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

    private CancellationTokenSource CreateTokenExpiryCts(CancellationToken requestCt)
    {
        var linked = CancellationTokenSource.CreateLinkedTokenSource(requestCt);
        var expClaim = User.FindFirst("exp")?.Value;
        if (long.TryParse(expClaim, out var expSeconds))
        {
            var remaining = DateTimeOffset.FromUnixTimeSeconds(expSeconds) - _clock.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                linked.Cancel();
            }
            else if (remaining < TimeSpan.FromDays(1))
            {
                linked.CancelAfter(remaining);
            }
        }

        return linked;
    }

    private async Task WriteEventAsync(RealtimeRefreshEvent evt, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(evt, JsonOptions);
        await Response.WriteAsync($"id: {evt.EventId}\nevent: {evt.Type}\ndata: {payload}\n\n", ct);
        await Response.Body.FlushAsync(ct);
    }
}
