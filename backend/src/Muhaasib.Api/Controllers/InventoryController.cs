using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Inventory.Queries;
using Muhaasib.Application.Inventory.Adjustments;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/inventory")]
public class InventoryController : ControllerBase
{
    private readonly IMediator _mediator;

    public InventoryController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<InventoryLineDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<InventoryLineDto>>> List([FromQuery] GetInventoryQuery query, CancellationToken ct) =>
        Ok(await _mediator.Send(query, ct));

    [HttpGet("categories")]
    [ProducesResponseType(typeof(IReadOnlyList<string>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<string>>> Categories(CancellationToken ct) =>
        Ok(await _mediator.Send(new GetInventoryCategoriesQuery(), ct));

    [HttpGet("low-stock")]
    [ProducesResponseType(typeof(IReadOnlyList<InventoryLineDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<InventoryLineDto>>> LowStock([FromQuery] GetLowStockQuery query, CancellationToken ct) =>
        Ok(await _mediator.Send(query, ct));

    [HttpGet("valuation")]
    [ProducesResponseType(typeof(ValuationDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ValuationDto>> Valuation([FromQuery] GetValuationQuery query, CancellationToken ct) =>
        Ok(await _mediator.Send(query, ct));

    [HttpPost("adjustments")]
    [ProducesResponseType(typeof(AdjustStockResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdjustStockResult>> AdjustStock(
        [FromBody] AdjustStockCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }
}
