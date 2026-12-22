using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Suppliers.CreateSupplier;
using Muhaasib.Application.Suppliers.GetSupplierById;
using Muhaasib.Application.Suppliers.GetSupplierPayable;
using Muhaasib.Application.Suppliers.GetSuppliers;
using Muhaasib.Application.Suppliers.GetSupplierTransactions;
using Muhaasib.Application.Suppliers.RecordTransaction;
using Muhaasib.Application.Suppliers.UpdateSupplier;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/suppliers")]
public class SuppliersController : ControllerBase
{
    private readonly IMediator _mediator;

    public SuppliersController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] GetSuppliersQuery query, CancellationToken ct) =>
        Ok(await _mediator.Send(query, ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct) =>
        Ok(await _mediator.Send(new GetSupplierByIdQuery(id), ct));

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateSupplierCommand command, CancellationToken ct)
    {
        var id = await _mediator.Send(command, ct);
        return CreatedAtAction(nameof(GetById), new { id }, new { id });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateSupplierBody body, CancellationToken ct)
    {
        await _mediator.Send(new UpdateSupplierCommand(
            id,
            body.Name,
            body.Phone,
            body.Address,
            body.BrandOrCategory,
            body.Notes), ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/transactions")]
    public async Task<IActionResult> RecordTransaction(
        Guid id,
        [FromBody] RecordSupplierTransactionBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var txnId = await _mediator.Send(new RecordSupplierTransactionCommand(
            id,
            body.Type,
            body.Amount,
            body.PaymentMode,
            body.ReferenceNo,
            body.TxnDate,
            body.Notes,
            body.PaymentAccountId,
            body.ApprovalRequestId)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(new { id = txnId });
    }

    [HttpGet("{id:guid}/ledger")]
    [HttpGet("{id:guid}/payable")]
    public async Task<IActionResult> GetPayable(Guid id, CancellationToken ct) =>
        Ok(await _mediator.Send(new GetSupplierPayableQuery(id), ct));

    [HttpGet("{id:guid}/transactions")]
    public async Task<IActionResult> GetTransactions(
        Guid id,
        [FromQuery] DateOnly? fromDate,
        [FromQuery] DateOnly? toDate,
        [FromQuery] string? type,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetSupplierTransactionsQuery(
            id,
            fromDate,
            toDate,
            type,
            page,
            pageSize), ct);
        return Ok(result);
    }
}

public record UpdateSupplierBody(
    string Name,
    string? Phone = null,
    string? Address = null,
    string? BrandOrCategory = null,
    string? Notes = null);

public record RecordSupplierTransactionBody(
    string Type,
    decimal Amount,
    string? PaymentMode = null,
    string? ReferenceNo = null,
    DateOnly TxnDate = default,
    string? Notes = null,
    Guid? PaymentAccountId = null,
    Guid? ApprovalRequestId = null);
