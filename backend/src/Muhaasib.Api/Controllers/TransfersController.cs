using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Inventory.Transfers.GetPendingTransfers;
using Muhaasib.Application.Inventory.Transfers.ReceiveTransfer;
using Muhaasib.Application.Inventory.Transfers.TransferOut;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/inventory/transfers")]
public class TransfersController : ControllerBase
{
    private readonly IMediator _mediator;

    public TransfersController(IMediator mediator) => _mediator = mediator;

    [HttpPost]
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

    [HttpPost("{id:guid}/receive")]
    public async Task<IActionResult> Receive(
        Guid id,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        await _mediator.Send(new ReceiveTransferCommand(id) { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(new { success = true });
    }

    [HttpGet("pending")]
    public async Task<IActionResult> GetPending(CancellationToken ct) =>
        Ok(await _mediator.Send(new GetPendingTransfersQuery(), ct));
}
