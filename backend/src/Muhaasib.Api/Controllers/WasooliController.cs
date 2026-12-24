using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Api.OpenApi;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Wasooli;
using Muhaasib.Application.Wasooli.Assignments.CancelWasooliAssignment;
using Muhaasib.Application.Wasooli.Assignments.CreateWasooliAssignments;
using Muhaasib.Application.Wasooli.Assignments.GetWasooliAssignmentById;
using Muhaasib.Application.Wasooli.Assignments.GetWasooliAssignments;
using Muhaasib.Application.Wasooli.Assignments.UpdateWasooliAssignment;
using Muhaasib.Application.Wasooli.Collections.GetWasooliCollections;
using Muhaasib.Application.Wasooli.Collections.RecordDirectOwnerCollection;
using Muhaasib.Application.Wasooli.Collections.RecordWasooliCollection;
using Muhaasib.Application.Wasooli.Deposits.GetWasooliDeposits;
using Muhaasib.Application.Wasooli.Deposits.RejectWasooliDeposit;
using Muhaasib.Application.Wasooli.Deposits.SubmitWasooliDeposit;
using Muhaasib.Application.Wasooli.Deposits.VerifyWasooliDeposit;
using Muhaasib.Application.Wasooli.Reports.GetWasooliWorkerReport;
using Muhaasib.Application.Wasooli.Reports.GetWorkerCashLedger;
using Muhaasib.Application.Wasooli.Workers.GetWasooliWorkers;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/wasooli")]
public class WasooliController : ControllerBase
{
    private readonly IMediator _mediator;

    public WasooliController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet("assignments")]
    public async Task<ActionResult<PagedResult<WasooliAssignmentDto>>> ListAssignments(
        [FromQuery] Guid? workerUserId = null,
        [FromQuery] Guid? customerId = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] string? status = null,
        [FromQuery] int recentPaymentsLimit = 10,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetWasooliAssignmentsQuery(
            workerUserId, customerId, branchId, status, recentPaymentsLimit, page, pageSize), ct));

    [HttpGet("assignments/{id:guid}")]
    public async Task<ActionResult<WasooliAssignmentDto>> GetAssignment(
        Guid id,
        [FromQuery] int recentPaymentsLimit = 20,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetWasooliAssignmentByIdQuery(id, recentPaymentsLimit), ct));

    [HttpPost("assignments")]
    [ProducesResponseType(typeof(IReadOnlyList<WasooliAssignmentDto>), StatusCodes.Status201Created)]
    public async Task<ActionResult<IReadOnlyList<WasooliAssignmentDto>>> CreateAssignments(
        [FromBody] CreateWasooliAssignmentsBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new CreateWasooliAssignmentsCommand(body.WorkerUserId, body.Items)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpPatch("assignments/{id:guid}")]
    public async Task<ActionResult<WasooliAssignmentDto>> UpdateAssignment(
        Guid id,
        [FromBody] UpdateWasooliAssignmentBody body,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new UpdateWasooliAssignmentCommand(
            id,
            body.TargetAmount,
            body.UpdateTargetAmount,
            body.DueDate,
            body.UpdateDueDate,
            body.Notes,
            body.UpdateNotes,
            body.MarkCompleted,
            body.ExpectedRowVersion), ct));

    [HttpPost("assignments/{id:guid}/cancel")]
    public async Task<ActionResult<WasooliAssignmentDto>> CancelAssignment(
        Guid id,
        [FromBody] CancelWasooliAssignmentBody? body,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new CancelWasooliAssignmentCommand(id, body?.Reason, body?.ExpectedRowVersion), ct));

    [HttpGet("collections")]
    public async Task<ActionResult<PagedResult<WasooliCollectionDto>>> ListCollections(
        [FromQuery] Guid? workerUserId = null,
        [FromQuery] Guid? customerId = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] string? source = null,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetWasooliCollectionsQuery(
            workerUserId, customerId, branchId, source, fromDate, toDate, page, pageSize), ct));

    [HttpPost("collections")]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(WasooliCollectionDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<WasooliCollectionDto>> RecordCollection(
        [FromBody] RecordWasooliCollectionBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new RecordWasooliCollectionCommand(
            body.CustomerId,
            body.Amount,
            body.PaymentMode,
            body.BranchId,
            body.AssignmentId,
            body.Reference,
            body.Notes)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpPost("collections/direct-entry")]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(WasooliCollectionDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<WasooliCollectionDto>> RecordDirectOwnerCollection(
        [FromBody] RecordDirectOwnerCollectionBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new RecordDirectOwnerCollectionCommand(
            body.WorkerUserId,
            body.CustomerId,
            body.Amount,
            body.PaymentMode,
            body.BranchId,
            body.AssignmentId,
            body.DepositImmediately,
            body.Reference,
            body.Notes)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpGet("deposits")]
    public async Task<ActionResult<PagedResult<WasooliDepositDto>>> ListDeposits(
        [FromQuery] Guid? workerUserId = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] string? status = null,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetWasooliDepositsQuery(
            workerUserId, branchId, status, fromDate, toDate, page, pageSize), ct));

    [HttpPost("deposits")]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(WasooliDepositDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<WasooliDepositDto>> SubmitDeposit(
        [FromBody] SubmitWasooliDepositBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new SubmitWasooliDepositCommand(
            body.DeclaredDepositAmount,
            body.BranchId,
            body.WorkerUserId,
            body.Notes)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpPost("deposits/{id:guid}/verify")]
    [RequiredIdempotencyKeyHeader]
    public async Task<ActionResult<WasooliDepositDto>> VerifyDeposit(
        Guid id,
        [FromBody] VerifyWasooliDepositBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new VerifyWasooliDepositCommand(
            id,
            body.VerifiedAmount,
            body.Notes,
            body.ExpectedRowVersion)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("deposits/{id:guid}/reject")]
    [RequiredIdempotencyKeyHeader]
    public async Task<ActionResult<WasooliDepositDto>> RejectDeposit(
        Guid id,
        [FromBody] RejectWasooliDepositBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new RejectWasooliDepositCommand(
            id,
            body.Reason,
            body.ExpectedRowVersion)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpGet("cash-ledger")]
    public async Task<ActionResult<WorkerCashLedgerResultDto>> GetWorkerCashLedger(
        [FromQuery] Guid? workerUserId = null,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetWorkerCashLedgerQuery(workerUserId, fromDate, toDate), ct));

    [HttpGet("workers")]
    public async Task<ActionResult<IReadOnlyList<WasooliWorkerOptionDto>>> ListWorkers(
        [FromQuery] bool includeInactive = false,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetWasooliWorkersQuery(includeInactive), ct));

    [HttpGet("reports/workers")]
    public async Task<ActionResult<WasooliWorkerReportDto>> GetWorkerReport(
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] Guid? workerUserId = null,
        [FromQuery] Guid? branchId = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetWasooliWorkerReportQuery(fromDate, toDate, workerUserId, branchId), ct));
}

public record CreateWasooliAssignmentsBody(
    Guid WorkerUserId,
    IReadOnlyList<WasooliAssignmentItemInput> Items);

public record UpdateWasooliAssignmentBody(
    decimal? TargetAmount = null,
    bool UpdateTargetAmount = false,
    DateOnly? DueDate = null,
    bool UpdateDueDate = false,
    string? Notes = null,
    bool UpdateNotes = false,
    bool MarkCompleted = false,
    uint? ExpectedRowVersion = null);

public record CancelWasooliAssignmentBody(
    string? Reason = null,
    uint? ExpectedRowVersion = null);

public record RecordWasooliCollectionBody(
    Guid CustomerId,
    decimal Amount,
    string PaymentMode,
    Guid? BranchId = null,
    Guid? AssignmentId = null,
    string? Reference = null,
    string? Notes = null);

public record RecordDirectOwnerCollectionBody(
    Guid WorkerUserId,
    Guid CustomerId,
    decimal Amount,
    string PaymentMode,
    Guid? BranchId = null,
    Guid? AssignmentId = null,
    bool DepositImmediately = true,
    string? Reference = null,
    string? Notes = null);

public record SubmitWasooliDepositBody(
    decimal DeclaredDepositAmount,
    Guid? BranchId = null,
    Guid? WorkerUserId = null,
    string? Notes = null);

public record VerifyWasooliDepositBody(
    decimal VerifiedAmount,
    string? Notes = null,
    uint? ExpectedRowVersion = null);

public record RejectWasooliDepositBody(
    string Reason,
    uint? ExpectedRowVersion = null);
