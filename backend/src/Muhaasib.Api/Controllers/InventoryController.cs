using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Inventory.Adjustments;
using Muhaasib.Application.Inventory.Damaged;
using Muhaasib.Application.Inventory.Discrepancies;
using Muhaasib.Application.Inventory.Queries;
using Muhaasib.Application.Inventory.StockCounts;
using Muhaasib.Application.Inventory.Thresholds;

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

    [HttpPut("low-stock-threshold")]
    [ProducesResponseType(typeof(UpdateLowStockThresholdResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<UpdateLowStockThresholdResult>> UpdateLowStockThreshold(
        [FromBody] UpdateLowStockThresholdCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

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

    [HttpPost("damaged")]
    [ProducesResponseType(typeof(RecordDamagedStockResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<RecordDamagedStockResult>> RecordDamagedStock(
        [FromBody] RecordDamagedStockCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpGet("counts")]
    [ProducesResponseType(typeof(PagedResult<StockCountSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<StockCountSummaryDto>>> ListStockCounts(
        [FromQuery] ListStockCountsQuery query,
        CancellationToken ct) =>
        Ok(await _mediator.Send(query, ct));

    [HttpGet("counts/{sessionId:guid}")]
    [ProducesResponseType(typeof(StockCountSessionDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<StockCountSessionDto>> GetStockCount(Guid sessionId, CancellationToken ct) =>
        Ok(await _mediator.Send(new GetStockCountByIdQuery(sessionId), ct));

    [HttpPost("counts")]
    [ProducesResponseType(typeof(StockCountSessionDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<StockCountSessionDto>> CreateStockCount(
        [FromBody] CreateStockCountCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetStockCount), new { sessionId = result.Id }, result);
    }

    [HttpPut("counts/{sessionId:guid}/lines")]
    [ProducesResponseType(typeof(StockCountSessionDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<StockCountSessionDto>> UpsertStockCountLines(
        Guid sessionId,
        [FromBody] UpsertStockCountLinesRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new UpsertStockCountLinesCommand(sessionId, request.Lines)
        {
            IdempotencyKey = idempotencyKey
        };
        var result = await _mediator.Send(command, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("counts/{sessionId:guid}/reconcile")]
    [ProducesResponseType(typeof(StockCountSessionDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<StockCountSessionDto>> ReconcileStockCount(
        Guid sessionId,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new ReconcileStockCountCommand(sessionId)
        {
            IdempotencyKey = idempotencyKey
        };
        var result = await _mediator.Send(command, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("counts/{sessionId:guid}/cancel")]
    [ProducesResponseType(typeof(StockCountSessionDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<StockCountSessionDto>> CancelStockCount(
        Guid sessionId,
        [FromBody] CancelStockCountRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new CancelStockCountCommand(sessionId, request.Reason)
        {
            IdempotencyKey = idempotencyKey
        };
        var result = await _mediator.Send(command, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpGet("discrepancies")]
    [ProducesResponseType(typeof(PagedResult<PendingStockDiscrepancyDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<PendingStockDiscrepancyDto>>> ListStockDiscrepancies(
        [FromQuery] ListStockDiscrepanciesQuery query,
        CancellationToken ct) =>
        Ok(await _mediator.Send(query, ct));

    [HttpGet("discrepancies/{discrepancyId:guid}")]
    [ProducesResponseType(typeof(PendingStockDiscrepancyDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<PendingStockDiscrepancyDto>> GetStockDiscrepancy(
        Guid discrepancyId,
        CancellationToken ct) =>
        Ok(await _mediator.Send(new GetStockDiscrepancyByIdQuery(discrepancyId), ct));

    [HttpPost("discrepancies/{discrepancyId:guid}/resolve")]
    [ProducesResponseType(typeof(PendingStockDiscrepancyDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<PendingStockDiscrepancyDto>> ResolveStockDiscrepancy(
        Guid discrepancyId,
        [FromBody] ResolveStockDiscrepancyRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new ResolveStockDiscrepancyCommand(
            discrepancyId,
            request.ResolutionType,
            request.Notes,
            request.AdjustmentQty)
        {
            IdempotencyKey = idempotencyKey
        };
        var result = await _mediator.Send(command, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }
}

public record UpsertStockCountLinesRequest(IReadOnlyList<CreateStockCountLineInput> Lines);
public record CancelStockCountRequest(string Reason);
public record ResolveStockDiscrepancyRequest(string ResolutionType, string Notes, decimal? AdjustmentQty = null);
