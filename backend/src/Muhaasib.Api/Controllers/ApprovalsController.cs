using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.Approvals.ApproveApprovalRequest;
using Muhaasib.Application.Approvals.CancelApprovalRequest;
using Muhaasib.Application.Approvals.CreateApprovalRequest;
using Muhaasib.Application.Approvals.DeleteApprovalThreshold;
using Muhaasib.Application.Approvals.GetApprovalRequestById;
using Muhaasib.Application.Approvals.GetApprovalRequests;
using Muhaasib.Application.Approvals.GetApprovalThresholds;
using Muhaasib.Application.Approvals.RejectApprovalRequest;
using Muhaasib.Application.Approvals.SetApprovalThreshold;
using Muhaasib.Application.Behaviors;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/approvals")]
public class ApprovalsController : ControllerBase
{
    private readonly IMediator _mediator;
    public ApprovalsController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<ActionResult<PagedResult<ApprovalRequestDto>>> List(
        [FromQuery] string? decision = null,
        [FromQuery] string? operationType = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetApprovalRequestsQuery(decision, operationType, branchId, page, pageSize), ct));

    [HttpGet("thresholds")]
    [ProducesResponseType(typeof(IReadOnlyList<ApprovalThresholdDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ApprovalThresholdDto>>> ListThresholds(
        [FromQuery] string? operationType = null,
        [FromQuery] Guid? workerUserId = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetApprovalThresholdsQuery(operationType, workerUserId), ct));

    [HttpPut("thresholds")]
    [ProducesResponseType(typeof(ApprovalThresholdDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApprovalThresholdDto>> SetThreshold(
        [FromBody] SetApprovalThresholdBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var dto = await _mediator.Send(new SetApprovalThresholdCommand(
            body.OperationType,
            body.ThresholdAmount,
            body.WorkerUserId)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(dto);
    }

    [HttpDelete("thresholds")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteThreshold(
        [FromQuery] string operationType,
        [FromQuery] Guid? workerUserId = null,
        CancellationToken ct = default)
    {
        await _mediator.Send(new DeleteApprovalThresholdCommand(operationType, workerUserId), ct);
        return NoContent();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApprovalRequestDto>> GetById(Guid id, CancellationToken ct)
        => Ok(await _mediator.Send(new GetApprovalRequestByIdQuery(id), ct));

    [HttpPost]
    [ProducesResponseType(typeof(ApprovalRequestDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ApprovalRequestDto>> Create(
        [FromBody] CreateApprovalBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var dto = await _mediator.Send(new CreateApprovalRequestCommand(
            body.OperationType,
            body.EntityType,
            body.EntityId,
            body.BranchId,
            body.RequestedValue,
            body.BaselineValue,
            body.RequestReason,
            body.MetadataJson,
            body.IsOffline)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Created($"/api/approvals/{dto.Id}", dto);
    }

    [HttpPost("{id:guid}/approve")]
    public async Task<ActionResult<ApprovalRequestDto>> Approve(Guid id, [FromBody] DecideApprovalBody? body, CancellationToken ct)
        => Ok(await _mediator.Send(new ApproveApprovalRequestCommand(id, body?.Comment, body?.IsOffline ?? false, body?.ExpectedRowVersion), ct));

    [HttpPost("{id:guid}/reject")]
    public async Task<ActionResult<ApprovalRequestDto>> Reject(Guid id, [FromBody] DecideApprovalBody? body, CancellationToken ct)
        => Ok(await _mediator.Send(new RejectApprovalRequestCommand(id, body?.Comment, body?.IsOffline ?? false, body?.ExpectedRowVersion), ct));

    [HttpPost("{id:guid}/cancel")]
    public async Task<ActionResult<ApprovalRequestDto>> Cancel(Guid id, [FromBody] CancelApprovalBody? body, CancellationToken ct)
        => Ok(await _mediator.Send(new CancelApprovalRequestCommand(id, body?.Comment, body?.ExpectedRowVersion), ct));
}

public record CreateApprovalBody(
    string OperationType,
    string EntityType,
    string? EntityId = null,
    Guid? BranchId = null,
    decimal? RequestedValue = null,
    decimal? BaselineValue = null,
    string? RequestReason = null,
    string? MetadataJson = null,
    bool IsOffline = false);

public record DecideApprovalBody(string? Comment = null, bool IsOffline = false, uint? ExpectedRowVersion = null);

public record CancelApprovalBody(string? Comment = null, uint? ExpectedRowVersion = null);

public record SetApprovalThresholdBody(
    string OperationType,
    decimal ThresholdAmount,
    Guid? WorkerUserId = null);
