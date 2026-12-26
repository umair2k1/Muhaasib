using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Sales.PaymentVerifications;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/payment-verifications")]
public class PaymentVerificationsController : ControllerBase
{
    private readonly IMediator _mediator;

    public PaymentVerificationsController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    [AllowNullBranchContext]
    public async Task<ActionResult<PaymentVerificationSummaryDto>> List(
        [FromQuery] string? status,
        [FromQuery] Guid? branchId,
        [FromQuery] DateOnly? fromDate,
        [FromQuery] DateOnly? toDate,
        CancellationToken ct)
        => Ok(await _mediator.Send(new ListPaymentVerificationsQuery(status, branchId, fromDate, toDate), ct));

    [HttpGet("{id:guid}")]
    [AllowNullBranchContext]
    public async Task<ActionResult<PaymentVerificationDto>> GetById(Guid id, CancellationToken ct)
        => Ok(await _mediator.Send(new GetPaymentVerificationByIdQuery(id), ct));

    [HttpPost("{id:guid}/verify")]
    [AllowNullBranchContext]
    public async Task<ActionResult<PaymentVerificationDto>> Verify(
        Guid id,
        [FromBody] VerifyPaymentVerificationBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new VerifyPaymentVerificationCommand(
                id,
                body.SettlementAccountId,
                body.Evidence,
                body.PaymentReference,
                body.SettlementDate)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("{id:guid}/flag-mismatch")]
    [AllowNullBranchContext]
    public async Task<ActionResult<PaymentVerificationDto>> FlagMismatch(
        Guid id,
        [FromBody] FlagPaymentVerificationExceptionBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new FlagPaymentVerificationExceptionCommand(
                id,
                body.ExceptionStatus,
                body.Reason,
                body.Evidence,
                body.ActualSettledAmount)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }
}
