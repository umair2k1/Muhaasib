using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.FinanceOps.EmployeeAdvances;
using Muhaasib.Application.FinanceOps.EmployeeAdvances.CancelEmployeeAdvance;
using Muhaasib.Application.FinanceOps.EmployeeAdvances.CreateEmployeeAdvance;
using Muhaasib.Application.FinanceOps.EmployeeAdvances.DisburseEmployeeAdvance;
using Muhaasib.Application.FinanceOps.EmployeeAdvances.GetEmployeeAdvanceById;
using Muhaasib.Application.FinanceOps.EmployeeAdvances.GetEmployeeAdvances;
using Muhaasib.Application.FinanceOps.EmployeeAdvances.RecordEmployeeAdvanceRepayment;
using Muhaasib.Application.FinanceOps.EmployeeAdvances.ReverseEmployeeAdvanceLedgerEntry;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/employee-advances")]
public class EmployeeAdvancesController : ControllerBase
{
    private readonly IMediator _mediator;

    public EmployeeAdvancesController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<ActionResult<PagedResult<EmployeeAdvanceDto>>> List(
        [FromQuery] Guid? employeeUserId = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] string? advanceType = null,
        [FromQuery] string? status = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetEmployeeAdvancesQuery(
            employeeUserId, branchId, advanceType, status, page, pageSize), ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<EmployeeAdvanceDetailDto>> GetById(Guid id, CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetEmployeeAdvanceByIdQuery(id), ct));

    [HttpPost]
    [ProducesResponseType(typeof(EmployeeAdvanceDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<EmployeeAdvanceDto>> Create(
        [FromBody] CreateEmployeeAdvanceBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new CreateEmployeeAdvanceCommand(
            body.EmployeeUserId,
            body.AdvanceType,
            body.PrincipalAmount,
            body.AdvanceDate,
            body.BranchId,
            body.Notes)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
    }

    [HttpPost("{id:guid}/disburse")]
    [ProducesResponseType(typeof(EmployeeAdvanceDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<EmployeeAdvanceDetailDto>> Disburse(
        Guid id,
        [FromBody] DisburseEmployeeAdvanceBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new DisburseEmployeeAdvanceCommand(
            id,
            body.PaymentMode,
            body.DisbursementDate,
            body.BranchId,
            body.PaymentAccountId,
            body.Reference,
            body.Notes,
            body.ExpectedRowVersion)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("{id:guid}/repayments")]
    [ProducesResponseType(typeof(EmployeeAdvanceDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<EmployeeAdvanceDetailDto>> RecordRepayment(
        Guid id,
        [FromBody] RecordEmployeeAdvanceRepaymentBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new RecordEmployeeAdvanceRepaymentCommand(
            id,
            body.EntryType,
            body.Amount,
            body.EntryDate,
            body.PaymentMode,
            body.BranchId,
            body.PaymentAccountId,
            body.LinkedExpenseId,
            body.Reference,
            body.Notes,
            body.ExpectedRowVersion)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("{id:guid}/entries/{entryId:guid}/reverse")]
    [ProducesResponseType(typeof(EmployeeAdvanceDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<EmployeeAdvanceDetailDto>> ReverseEntry(
        Guid id,
        Guid entryId,
        [FromBody] ReverseEmployeeAdvanceEntryBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new ReverseEmployeeAdvanceLedgerEntryCommand(
            id,
            entryId,
            body.Reason,
            body.ReversalDate,
            body.ExpectedRowVersion)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType(typeof(EmployeeAdvanceDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<EmployeeAdvanceDto>> Cancel(
        Guid id,
        [FromBody] CancelEmployeeAdvanceBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new CancelEmployeeAdvanceCommand(
            id,
            body.Reason,
            body.ExpectedRowVersion)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }
}

public record CreateEmployeeAdvanceBody(
    Guid EmployeeUserId,
    string AdvanceType,
    decimal PrincipalAmount,
    DateOnly? AdvanceDate = null,
    Guid? BranchId = null,
    string? Notes = null);

public record DisburseEmployeeAdvanceBody(
    string PaymentMode,
    DateOnly? DisbursementDate = null,
    Guid? BranchId = null,
    Guid? PaymentAccountId = null,
    string? Reference = null,
    string? Notes = null,
    uint? ExpectedRowVersion = null);

public record RecordEmployeeAdvanceRepaymentBody(
    string EntryType,
    decimal Amount,
    DateOnly? EntryDate = null,
    string? PaymentMode = null,
    Guid? BranchId = null,
    Guid? PaymentAccountId = null,
    Guid? LinkedExpenseId = null,
    string? Reference = null,
    string? Notes = null,
    uint? ExpectedRowVersion = null);

public record ReverseEmployeeAdvanceEntryBody(
    string Reason,
    DateOnly? ReversalDate = null,
    uint? ExpectedRowVersion = null);

public record CancelEmployeeAdvanceBody(
    string Reason,
    uint? ExpectedRowVersion = null);
