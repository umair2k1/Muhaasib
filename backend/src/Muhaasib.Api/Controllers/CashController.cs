using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Api.Middleware;
using Muhaasib.Api.OpenApi;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Cash;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/cash")]
public class CashController : ControllerBase
{
    private readonly IMediator _mediator;

    public CashController(IMediator mediator)
    {
        _mediator = mediator;
    }

    // ─── Financial Accounts (§12.1) ───────────────────────────────────────────

    [HttpGet("accounts")]
    [ProducesResponseType(typeof(IReadOnlyList<FinancialAccountDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<FinancialAccountDto>>> GetAccounts(
        [FromQuery] string? accountType = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] bool includeInactive = false,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetFinancialAccountsQuery(accountType, branchId, includeInactive), ct));

    [HttpPost("accounts/ensure-defaults")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(IReadOnlyList<FinancialAccountDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<FinancialAccountDto>>> EnsureDefaultAccounts(
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new EnsureDefaultFinancialAccountsCommand(), ct));

    [HttpPost("accounts")]
    [AllowNullBranchContext]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(FinancialAccountDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<FinancialAccountDto>> CreateAccount(
        [FromBody] CreateFinancialAccountRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new CreateFinancialAccountCommand(
            body.Code,
            body.Name,
            body.AccountType,
            body.BranchId,
            body.OwnerUserId,
            body.BankName,
            body.AccountNumberLast4,
            body.UpiVpa)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetAccounts), new { branchId = result.BranchId }, result);
    }

    [HttpPut("accounts/{accountId:guid}")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(FinancialAccountDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<FinancialAccountDto>> UpdateAccount(
        Guid accountId,
        [FromBody] UpdateFinancialAccountRequest body,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new UpdateFinancialAccountCommand(
            accountId,
            body.Name,
            body.BankName,
            body.AccountNumberLast4,
            body.UpiVpa,
            body.ExpectedRowVersion), ct));

    [HttpPatch("accounts/{accountId:guid}/status")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(FinancialAccountDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<FinancialAccountDto>> SetAccountStatus(
        Guid accountId,
        [FromBody] SetFinancialAccountActiveRequest body,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new SetFinancialAccountActiveCommand(
            accountId,
            body.IsActive,
            body.ExpectedRowVersion), ct));

    [HttpGet("accounts/{accountId:guid}/ledger")]
    [ProducesResponseType(typeof(FinancialAccountLedgerResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<FinancialAccountLedgerResponseDto>> GetAccountLedger(
        Guid accountId,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetFinancialAccountLedgerQuery(accountId, fromDate, toDate), ct));

    // ─── Internal Transfers (§12.2) ───────────────────────────────────────────

    [HttpGet("transfers")]
    [ProducesResponseType(typeof(IReadOnlyList<InternalTransferDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<InternalTransferDto>>> GetTransfers(
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] Guid? accountId = null,
        [FromQuery] Guid? branchId = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetInternalTransfersQuery(fromDate, toDate, accountId, branchId), ct));

    [HttpGet("transfers/{transferId:guid}")]
    [ProducesResponseType(typeof(InternalTransferDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<InternalTransferDto>> GetTransferById(
        Guid transferId,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetInternalTransferByIdQuery(transferId), ct));

    [HttpPost("transfers")]
    [AllowNullBranchContext]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(InternalTransferDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<InternalTransferDto>> CreateTransfer(
        [FromBody] CreateInternalTransferRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new CreateInternalTransferCommand(
            body.FromAccountId,
            body.ToAccountId,
            body.Amount,
            body.TransferDate,
            body.Reference,
            body.Notes)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetTransferById), new { transferId = result.Id }, result);
    }

    [HttpPost("transfers/{transferId:guid}/reverse")]
    [AllowNullBranchContext]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(InternalTransferDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<InternalTransferDto>> ReverseTransfer(
        Guid transferId,
        [FromBody] ReverseInternalTransferRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new ReverseInternalTransferCommand(
            transferId,
            body.Reason,
            body.ReversalDate)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetTransferById), new { transferId = result.Id }, result);
    }

    // ─── Daily Opening / Closing Cash (§12.3) ─────────────────────────────────

    [HttpGet("sessions")]
    [ProducesResponseType(typeof(IReadOnlyList<DailyCashSessionDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<DailyCashSessionDto>>> GetSessions(
        [FromQuery] Guid? branchId = null,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] string? status = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetDailyCashSessionsQuery(branchId, fromDate, toDate, status), ct));

    [HttpGet("sessions/{sessionId:guid}")]
    [ProducesResponseType(typeof(DailyCashSessionDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DailyCashSessionDetailDto>> GetSessionById(
        Guid sessionId,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetDailyCashSessionByIdQuery(sessionId), ct));

    [HttpPost("sessions/open")]
    [AllowNullBranchContext]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(DailyCashSessionDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<DailyCashSessionDto>> OpenSession(
        [FromBody] OpenDailyCashSessionRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new OpenDailyCashSessionCommand(
            body.BranchId,
            body.OpeningCash,
            body.BusinessDate,
            body.Notes)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetSessionById), new { sessionId = result.Id }, result);
    }

    [HttpPost("sessions/{sessionId:guid}/submit-closing")]
    [AllowNullBranchContext]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(DailyCashSessionDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DailyCashSessionDto>> SubmitClosing(
        Guid sessionId,
        [FromBody] SubmitDailyCashClosingRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new SubmitDailyCashClosingCommand(
            sessionId,
            body.CountedClosingCash,
            body.DiscrepancyReason,
            body.ExpectedRowVersion)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("sessions/{sessionId:guid}/approve")]
    [AllowNullBranchContext]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(DailyCashSessionDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DailyCashSessionDto>> ApproveClosing(
        Guid sessionId,
        [FromBody] ApproveDailyCashClosingRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new ApproveDailyCashClosingCommand(
            sessionId,
            body.Notes,
            body.ExpectedRowVersion)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("sessions/{sessionId:guid}/reject")]
    [AllowNullBranchContext]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(DailyCashSessionDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DailyCashSessionDto>> RejectClosing(
        Guid sessionId,
        [FromBody] RejectDailyCashClosingRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new RejectDailyCashClosingCommand(
            sessionId,
            body.Reason,
            body.ExpectedRowVersion)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("sessions/{sessionId:guid}/reopen")]
    [AllowNullBranchContext]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(DailyCashSessionDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DailyCashSessionDto>> ReopenSession(
        Guid sessionId,
        [FromBody] ReopenDailyCashSessionRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new ReopenDailyCashSessionCommand(
            sessionId,
            body.Reason,
            body.ExpectedRowVersion)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    // ─── Request Records ──────────────────────────────────────────────────────

    public record CreateFinancialAccountRequest(
        string Code,
        string Name,
        string AccountType,
        Guid? BranchId = null,
        Guid? OwnerUserId = null,
        string? BankName = null,
        string? AccountNumberLast4 = null,
        string? UpiVpa = null);

    public record UpdateFinancialAccountRequest(
        string Name,
        string? BankName = null,
        string? AccountNumberLast4 = null,
        string? UpiVpa = null,
        uint? ExpectedRowVersion = null);

    public record SetFinancialAccountActiveRequest(
        bool IsActive,
        uint? ExpectedRowVersion = null);

    public record CreateInternalTransferRequest(
        Guid FromAccountId,
        Guid ToAccountId,
        decimal Amount,
        DateOnly? TransferDate = null,
        string? Reference = null,
        string? Notes = null);

    public record ReverseInternalTransferRequest(
        string Reason,
        DateOnly? ReversalDate = null);

    public record OpenDailyCashSessionRequest(
        Guid BranchId,
        decimal OpeningCash,
        DateOnly? BusinessDate = null,
        string? Notes = null);

    public record SubmitDailyCashClosingRequest(
        decimal CountedClosingCash,
        string? DiscrepancyReason = null,
        uint? ExpectedRowVersion = null);

    public record ApproveDailyCashClosingRequest(
        string? Notes = null,
        uint? ExpectedRowVersion = null);

    public record RejectDailyCashClosingRequest(
        string Reason,
        uint? ExpectedRowVersion = null);

    public record ReopenDailyCashSessionRequest(
        string Reason,
        uint? ExpectedRowVersion = null);
}
