using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.OfflineSync;
using Muhaasib.Application.OfflineSync.EvaluateOfflineQueuePolicy;
using Muhaasib.Application.OfflineSync.GetOfflineQueueLimits;
using Muhaasib.Application.OfflineSync.SetOfflineQueueLimits;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/sync")]
public class OfflineSyncController : ControllerBase
{
    private readonly IMediator _mediator;

    public OfflineSyncController(IMediator mediator) => _mediator = mediator;

    [HttpGet("limits")]
    public async Task<ActionResult<OfflineQueueLimitsDto>> GetLimits([FromQuery] Guid? branchId, CancellationToken ct)
        => Ok(await _mediator.Send(new GetOfflineQueueLimitsQuery(branchId), ct));

    [HttpPut("limits")]
    [AllowNullBranchContext]
    public async Task<ActionResult<OfflineQueueLimitsDto>> SetLimits(
        [FromBody] SetOfflineQueueLimitsBody body,
        CancellationToken ct)
    {
        var defaultRule = body.Default ?? new OfflineQueueLimitRuleDto();
        var scoped = body.Scoped ?? Array.Empty<OfflineQueueScopedLimitDto>();
        return Ok(await _mediator.Send(new SetOfflineQueueLimitsCommand(defaultRule, scoped), ct));
    }

    [HttpPost("policy/evaluate")]
    public async Task<ActionResult<OfflineQueuePolicyDecisionDto>> EvaluatePolicy(
        [FromBody] EvaluateOfflineQueuePolicyBody body,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new EvaluateOfflineQueuePolicyCommand(
            body.OperationId,
            body.BranchId,
            body.PendingValue,
            body.PendingCount,
            body.OfflineSince), ct);
        return Ok(result);
    }
}