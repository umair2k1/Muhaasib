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
}
