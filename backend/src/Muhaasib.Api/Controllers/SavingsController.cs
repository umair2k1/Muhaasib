using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Savings;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/savings")]
public class SavingsController : ControllerBase
{
    private readonly IMediator _mediator;

    public SavingsController(IMediator mediator) => _mediator = mediator;

    [HttpGet("accounts")]
    public async Task<ActionResult<IReadOnlyList<CustomerSavingsAccountDto>>> GetAccounts(
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetSavingsAccountsQuery(status, search), ct));

    [HttpGet("customers/{customerId:guid}")]
    public async Task<ActionResult<CustomerSavingsSummaryDto>> GetCustomerSummary(
        Guid customerId,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetCustomerSavingsSummaryQuery(customerId), ct));

    [HttpGet("customers/{customerId:guid}/ledger")]
    public async Task<ActionResult<IReadOnlyList<CustomerSavingsLedgerEntryDto>>> GetCustomerLedger(
        Guid customerId,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetCustomerSavingsLedgerQuery(customerId, fromDate, toDate), ct));

    [HttpPost("enroll")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(CustomerSavingsAccountDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<CustomerSavingsAccountDto>> Enroll(
        [FromBody] EnrollSavingsBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new EnrollSavingsCustomerCommand(body.CustomerId)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("customers/{customerId:guid}/close")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(CustomerSavingsAccountDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<CustomerSavingsAccountDto>> CloseAccount(
        Guid customerId,
        [FromBody] CloseSavingsBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new CloseSavingsAccountCommand(customerId, body.Reason)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("deposits")]
    [ProducesResponseType(typeof(SavingsTransactionResult), StatusCodes.Status201Created)]
    public async Task<ActionResult<SavingsTransactionResult>> RecordDeposit(
        [FromBody] RecordSavingsDepositBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new RecordSavingsDepositCommand(
            body.CustomerId,
            body.Amount,
            body.PaymentMode,
            body.EntryDate,
            body.BranchId,
            body.PaymentAccountId,
            body.Reference,
            body.Notes)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetCustomerSummary), new { customerId = result.Account.CustomerId }, result);
    }

    [HttpPost("bonuses")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(SavingsTransactionResult), StatusCodes.Status201Created)]
    public async Task<ActionResult<SavingsTransactionResult>> RecordBonus(
        [FromBody] RecordSavingsBonusBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new RecordSavingsBonusCommand(
            body.CustomerId,
            body.Amount,
            body.EntryDate,
            body.BranchId,
            body.Reference,
            body.Notes)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetCustomerSummary), new { customerId = result.Account.CustomerId }, result);
    }

    [HttpPost("withdrawals")]
    [ProducesResponseType(typeof(SavingsTransactionResult), StatusCodes.Status201Created)]
    public async Task<ActionResult<SavingsTransactionResult>> RecordWithdrawal(
        [FromBody] RecordSavingsWithdrawalBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new RecordSavingsWithdrawalCommand(
            body.CustomerId,
            body.Amount,
            body.PaymentMode,
            body.ApprovalRequestId,
            body.EntryDate,
            body.BranchId,
            body.PaymentAccountId,
            body.Reference,
            body.Notes)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetCustomerSummary), new { customerId = result.Account.CustomerId }, result);
    }

    [HttpPost("transfers")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(SavingsTransferResult), StatusCodes.Status201Created)]
    public async Task<ActionResult<SavingsTransferResult>> Transfer(
        [FromBody] TransferCustomerSavingsBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new TransferCustomerSavingsCommand(
            body.FromCustomerId,
            body.ToCustomerId,
            body.Amount,
            body.ApprovalRequestId,
            body.EntryDate,
            body.BranchId,
            body.Reference,
            body.Notes)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetCustomerSummary), new { customerId = result.FromAccount.CustomerId }, result);
    }

    [HttpPost("settle-udhaar")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(SavingsUdhaarSettlementResult), StatusCodes.Status201Created)]
    public async Task<ActionResult<SavingsUdhaarSettlementResult>> SettleUdhaar(
        [FromBody] SettleSavingsAgainstUdhaarBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new SettleSavingsAgainstUdhaarCommand(
            body.CustomerId,
            body.Amount,
            body.ApprovalRequestId,
            body.EntryDate,
            body.BranchId,
            body.Reference,
            body.Notes)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetCustomerSummary), new { customerId = result.Account.CustomerId }, result);
    }

    [HttpGet("gifts")]
    public async Task<ActionResult<IReadOnlyList<SavingsGiftDto>>> GetGifts(
        [FromQuery] Guid? customerId = null,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetSavingsGiftsQuery(customerId, fromDate, toDate), ct));

    [HttpPost("gifts")]
    [ProducesResponseType(typeof(SavingsGiftDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<SavingsGiftDto>> RecordGift(
        [FromBody] RecordSavingsGiftBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new RecordSavingsGiftCommand(
            body.CustomerId,
            body.GiftType,
            body.ItemDescription,
            body.Quantity,
            body.EstimatedValue,
            body.SaleId,
            body.OccasionName,
            body.ProductId,
            body.ProductVariantId,
            body.DeductStock,
            body.GivenDate,
            body.BranchId,
            body.Notes,
            body.Unit)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetGifts), new { customerId = result.CustomerId }, result);
    }

    [HttpGet("settings")]
    public async Task<ActionResult<SavingsSchemePolicyDto>> GetSettings(CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetSavingsSettingsQuery(), ct));

    [HttpPut("settings")]
    [AllowNullBranchContext]
    public async Task<ActionResult<SavingsSchemePolicyDto>> UpdateSettings(
        [FromBody] UpdateSavingsSettingsBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new UpdateSavingsSettingsCommand(body.BenefitDiscountPercent, body.AllowDiscountStacking)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPut("products/{productId:guid}/special-price")]
    [AllowNullBranchContext]
    public async Task<ActionResult<SavingsSpecialPriceResult>> SetProductSpecialPrice(
        Guid productId,
        [FromBody] SetSavingsSpecialPriceBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new SetSavingsSpecialPriceCommand(productId, body.ProductVariantId, body.SpecialPrice)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    public record EnrollSavingsBody(Guid CustomerId);
    public record CloseSavingsBody(string? Reason = null);
    public record RecordSavingsDepositBody(
        Guid CustomerId,
        decimal Amount,
        string PaymentMode,
        DateOnly? EntryDate = null,
        Guid? BranchId = null,
        Guid? PaymentAccountId = null,
        string? Reference = null,
        string? Notes = null);
    public record RecordSavingsBonusBody(
        Guid CustomerId,
        decimal Amount,
        DateOnly? EntryDate = null,
        Guid? BranchId = null,
        string? Reference = null,
        string? Notes = null);
    public record RecordSavingsWithdrawalBody(
        Guid CustomerId,
        decimal Amount,
        string PaymentMode,
        Guid? ApprovalRequestId = null,
        DateOnly? EntryDate = null,
        Guid? BranchId = null,
        Guid? PaymentAccountId = null,
        string? Reference = null,
        string? Notes = null);
    public record TransferCustomerSavingsBody(
        Guid FromCustomerId,
        Guid ToCustomerId,
        decimal Amount,
        Guid? ApprovalRequestId = null,
        DateOnly? EntryDate = null,
        Guid? BranchId = null,
        string? Reference = null,
        string? Notes = null);
    public record SettleSavingsAgainstUdhaarBody(
        Guid CustomerId,
        decimal Amount,
        Guid? ApprovalRequestId = null,
        DateOnly? EntryDate = null,
        Guid? BranchId = null,
        string? Reference = null,
        string? Notes = null);
    public record RecordSavingsGiftBody(
        Guid CustomerId,
        string GiftType,
        string ItemDescription,
        decimal Quantity = 1m,
        decimal EstimatedValue = 0m,
        Guid? SaleId = null,
        string? OccasionName = null,
        Guid? ProductId = null,
        Guid? ProductVariantId = null,
        bool DeductStock = false,
        DateOnly? GivenDate = null,
        Guid? BranchId = null,
        string? Notes = null,
        string? Unit = null);
    public record UpdateSavingsSettingsBody(decimal BenefitDiscountPercent, bool AllowDiscountStacking);
    public record SetSavingsSpecialPriceBody(decimal? SpecialPrice, Guid? ProductVariantId = null);
}
