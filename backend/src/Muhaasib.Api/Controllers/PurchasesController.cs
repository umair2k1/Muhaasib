using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Purchasing.GetPurchases;
using Muhaasib.Application.Purchasing.StockIn;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/purchases")]
public class PurchasesController : ControllerBase
{
    private readonly IMediator _mediator;

    public PurchasesController(IMediator mediator) => _mediator = mediator;

    [HttpPost]
    [ProducesResponseType(typeof(StockInResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<StockInResult>> StockIn(
        [FromBody] StockInCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] GetPurchasesQuery query, CancellationToken ct) =>
        Ok(await _mediator.Send(query, ct));
}
