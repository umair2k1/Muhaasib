using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Inventory.Transfers.CloseTransferDiscrepancy;
using Muhaasib.Application.Inventory.Transfers.DispatchTransfer;
using Muhaasib.Application.Inventory.Transfers.GetPendingTransfers;
using Muhaasib.Application.Inventory.Transfers.GetTransferById;
using Muhaasib.Application.Inventory.Transfers.GetTransfers;
using Muhaasib.Application.Inventory.Transfers.ReceiveTransfer;
using Muhaasib.Application.Inventory.Transfers.TransferOut;

namespace Muhaasib.Api.Controllers;

public record ReceiveTransferRequest(
    decimal? ReceivedQty = null,
    decimal DamagedQty = 0m,
    decimal ShortQty = 0m,
    bool CloseRemainderAsShortage = false,
    string? DiscrepancyReason = null,
    string? Notes = null,
    IReadOnlyList<string>? ReceivedImeiStrings = null,
    IReadOnlyList<string>? DamagedImeiStrings = null,
    IReadOnlyList<string>? ShortImeiStrings = null);

public record CloseTransferDiscrepancyRequest(string Reason);

public record TransferDispatchResponse(bool Success);

[ApiController]
[Route("api/inventory/transfers")]
public class TransfersController : ControllerBase
{
    private readonly IMediator _mediator;

    public TransfersController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<InventoryTransferDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<InventoryTransferDto>>> List(
        [FromQuery] string? status = null,
        [FromQuery] string? direction = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        Ok(await _mediator.Send(new GetTransfersQuery(status, direction, branchId, page, pageSize), ct));

    [HttpPost]
    [ProducesResponseType(typeof(CreatedIdResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<CreatedIdResponse>> TransferOut(
        [FromBody] TransferOutCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var id = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Created($"/api/inventory/transfers/{id}", new CreatedIdResponse(id));
    }

    [HttpPost("{id:guid}/dispatch")]
    [ProducesResponseType(typeof(TransferDispatchResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<TransferDispatchResponse>> Dispatch(
        Guid id,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        await _mediator.Send(new DispatchTransferCommand(id) { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(new TransferDispatchResponse(true));
    }

    [HttpPost("{id:guid}/receive")]
    [ProducesResponseType(typeof(ReceiveTransferResultDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ReceiveTransferResultDto>> Receive(
        Guid id,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] ReceiveTransferRequest? body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new ReceiveTransferCommand(
            id,
            body?.ReceivedQty,
            body?.DamagedQty ?? 0m,
            body?.ShortQty ?? 0m,
            body?.CloseRemainderAsShortage ?? false,
            body?.DiscrepancyReason,
            body?.Notes,
            body?.ReceivedImeiStrings,
            body?.DamagedImeiStrings,
            body?.ShortImeiStrings)
        {
            IdempotencyKey = idempotencyKey
        };

        var result = await _mediator.Send(command, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("{id:guid}/close-discrepancy")]
    [ProducesResponseType(typeof(ReceiveTransferResultDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ReceiveTransferResultDto>> CloseDiscrepancy(
        Guid id,
        [FromBody] CloseTransferDiscrepancyRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new CloseTransferDiscrepancyCommand(id, body.Reason) { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpGet("pending")]
    [ProducesResponseType(typeof(IReadOnlyList<InventoryTransferDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<InventoryTransferDto>>> GetPending(CancellationToken ct) =>
        Ok(await _mediator.Send(new GetPendingTransfersQuery(), ct));

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(InventoryTransferDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<InventoryTransferDetailDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _mediator.Send(new GetTransferByIdQuery(id), ct));
}
