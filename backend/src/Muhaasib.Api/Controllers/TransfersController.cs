using MediatR;
using Microsoft.AspNetCore.Mvc;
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
    public async Task<IActionResult> TransferOut([FromBody] TransferOutCommand command, CancellationToken ct)
    {
        var id = await _mediator.Send(command, ct);
        return Created($"/api/inventory/transfers/{id}", new { id });
    }

    [HttpPost("{id:guid}/receive")]
    public async Task<IActionResult> Receive(Guid id, CancellationToken ct)
    {
        await _mediator.Send(new ReceiveTransferCommand(id), ct);
        return Ok(new { success = true });
    }

    [HttpGet("pending")]
    public async Task<IActionResult> GetPending(CancellationToken ct) =>
        Ok(await _mediator.Send(new GetPendingTransfersQuery(), ct));
}
