using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Platform.Diagnostics;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/diagnostics")]
public class DiagnosticsController : ControllerBase
{
    private readonly IMediator _mediator;

    public DiagnosticsController(IMediator mediator) => _mediator = mediator;

    [HttpPost("client-errors")]
    [ProducesResponseType(typeof(UploadClientDiagnosticsResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<UploadClientDiagnosticsResult>> UploadClientErrors(
        [FromBody] UploadClientDiagnosticsCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpGet("logs")]
    [ProducesResponseType(typeof(DiagnosticLogsPageDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DiagnosticLogsPageDto>> SearchLogs(
        [FromQuery] string? correlationId,
        [FromQuery] string? operationId,
        [FromQuery] string? deviceId,
        [FromQuery] Guid? userId,
        [FromQuery] string? module,
        [FromQuery] string? severity,
        [FromQuery] string? source,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetDiagnosticLogsQuery(
            correlationId,
            operationId,
            deviceId,
            userId,
            module,
            severity,
            source,
            from,
            to,
            search,
            page,
            pageSize), ct);
        return Ok(result);
    }

    [HttpGet("export")]
    [Produces("application/json")]
    public async Task<IActionResult> ExportBundle(
        [FromQuery] string? correlationId,
        [FromQuery] string? operationId,
        [FromQuery] string? deviceId,
        [FromQuery] Guid? userId,
        [FromQuery] string? module,
        [FromQuery] string? severity,
        [FromQuery] string? source,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] string? search,
        [FromQuery] int limit = 1000,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new ExportDiagnosticsBundleQuery(
            correlationId,
            operationId,
            deviceId,
            userId,
            module,
            severity,
            source,
            from,
            to,
            search,
            limit), ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(result.Content, result.ContentType, result.FileName);
    }
}
