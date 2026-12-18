using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Inventory.Transfers.CloseTransferDiscrepancy;
using Muhaasib.Application.Inventory.Transfers.DispatchTransfer;
using Muhaasib.Application.Inventory.Transfers.GetPendingTransfers;
using Muhaasib.Application.Inventory.Transfers.GetTransferById;
using Muhaasib.Application.Inventory.Transfers.ReceiveTransfer;
using Muhaasib.Application.Inventory.Transfers.TransferOut;

namespace Muhaasib.Api.Controllers;

public record ReceiveTransferRequest(
    int? ReceivedQty = null,
    int DamagedQty = 0,
    int ShortQty = 0,
    bool CloseRemainderAsShortage = false,
    string? DiscrepancyReason = null,
    string? Notes = null,
    IReadOnlyList<string>? ReceivedImeiStrings = null,
    IReadOnlyList<string>? DamagedImeiStrings = null,
    IReadOnlyList<string>? ShortImeiStrings = null);

public record CloseTransferDiscrepancyRequest(string Reason);

[ApiController]
[Route("api/inventory/transfers")]
public class TransfersController : ControllerBase
{
    private readonly IMediator _mediator;

    public TransfersController(IMediator mediator) => _mediator = mediator;

    [HttpPost]
    [ProducesResponseType(StatusCodes.Status201Created)]
    public async Task<IActionResult> TransferOut(
        [FromBody] TransferOutCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var id = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Created($"/api/inventory/transfers/{id}", new { id });
    }

    [HttpPost("{id:guid}/dispatch")]
    public async Task<IActionResult> Dispatch(
        Guid id,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        await _mediator.Send(new DispatchTransferCommand(id) { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(new { success = true });
    }

    [HttpPost("{id:guid}/receive")]
    public async Task<IActionResult> Receive(
        Guid id,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] ReceiveTransferRequest? body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new ReceiveTransferCommand(
            id,
            body?.ReceivedQty,
            body?.DamagedQty ?? 0,
            body?.ShortQty ?? 0,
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
    public async Task<IActionResult> CloseDiscrepancy(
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
    public async Task<IActionResult> GetPending(CancellationToken ct) =>
        Ok(await _mediator.Send(new GetPendingTransfersQuery(), ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct) =>
        Ok(await _mediator.Send(new GetTransferByIdQuery(id), ct));
}
