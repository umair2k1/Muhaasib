using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Api.OpenApi;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Customers.AccountPayments;
using Muhaasib.Application.Customers.AccountPayments.AllocateAllCustomerPaymentsFifo;
using Muhaasib.Application.Customers.AccountPayments.AllocateCustomerPayment;
using Muhaasib.Application.Customers.AccountPayments.AllocateCustomerPaymentFifo;
using Muhaasib.Application.Customers.AccountPayments.GetCustomerAccountPayments;
using Muhaasib.Application.Customers.AccountPayments.GetCustomerBalanceSummary;
using Muhaasib.Application.Customers.AccountPayments.RecordCustomerAccountPayment;
using Muhaasib.Application.Customers.Crud.CreateCustomer;
using Muhaasib.Application.Customers.Crud.GetCustomerById;
using Muhaasib.Application.Customers.Crud.GetCustomers;
using Muhaasib.Application.Customers.Crud.SetCustomerCreditLimit;
using Muhaasib.Application.Customers.Crud.UpdateCustomerProfile;
using Muhaasib.Application.Customers.GetCreditBalance;
using Muhaasib.Application.Customers.GetCustomerLedger;
using Muhaasib.Application.Customers.GetCustomerSales;
using Muhaasib.Application.Customers.PaymentReminders.GetCustomerPaymentReminders;
using Muhaasib.Application.Customers.PaymentReminders.GetOverdueBills;
using Muhaasib.Application.Customers.PaymentReminders.GetPaymentReminderDraft;
using Muhaasib.Application.Customers.PaymentReminders.LogPaymentReminder;
using Muhaasib.Application.Customers.Udhaari;
using Muhaasib.Application.Sales.Search;

using Muhaasib.Application.Customers.Anonymize;
namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/customers")]
public class CustomersController : ControllerBase
{
    private readonly IMediator _mediator;

    public CustomersController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<CustomerListItemDto>>> GetCustomers(
        [FromQuery] GetCustomersQuery query,
        CancellationToken ct)
    {
        var result = await _mediator.Send(query, ct);
        return Ok(result);
    }

    [HttpGet("overdue")]
    public async Task<ActionResult<OverdueBillsReportDto>> GetOverdueBills(
        [FromQuery] Guid? branchId = null,
        [FromQuery] int? minDaysOverdue = null,
        [FromQuery] bool includeUpcoming = false,
        [FromQuery] bool includeWithoutDueDate = false,
        [FromQuery] string? search = null,
        [FromQuery] string sortBy = "daysOverdue",
        [FromQuery] string sortDirection = "desc",
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(
            new GetOverdueBillsQuery(
                branchId,
                minDaysOverdue,
                includeUpcoming,
                includeWithoutDueDate,
                search,
                sortBy,
                sortDirection,
                page,
                pageSize),
            ct);
        return Ok(result);
    }

    [HttpPost]
    [ProducesResponseType(typeof(CreatedIdResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<CreatedIdResponse>> CreateCustomer(
        [FromBody] CreateCustomerCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var id = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetCustomerById), new { id }, new CreatedIdResponse(id));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CustomerDetailDto>> GetCustomerById(
        Guid id,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new GetCustomerByIdQuery(id), ct);
        return Ok(result);
    }

    [HttpPatch("{id:guid}")]
    public async Task<ActionResult> UpdateCustomerProfile(
        Guid id,
        [FromBody] UpdateCustomerProfileRequest request,
        CancellationToken ct)
    {
        await _mediator.Send(new UpdateCustomerProfileCommand(
            id,
            request.Name,
            request.Phone,
            request.Gstin,
            request.Address,
            request.Labels), ct);
        return NoContent();
    }

    [HttpPatch("{id:guid}/credit-limit")]
    public async Task<ActionResult> SetCustomerCreditLimit(
        Guid id,
        [FromBody] SetCustomerCreditLimitRequest request,
        CancellationToken ct)
    {
        await _mediator.Send(new SetCustomerCreditLimitCommand(
            id,
            request.CreditLimit,
            request.CreditLimitBreachMode), ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/credit-balance")]
    public async Task<ActionResult<CreditBalanceDto>> GetCreditBalance(
        Guid id,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new GetCreditBalanceQuery(id), ct);
        return Ok(result);
    }

    [HttpGet("{id:guid}/ledger")]
    public async Task<ActionResult<PagedResult<CustomerLedgerEntryDto>>> GetCustomerLedger(
        Guid id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] Guid? branchId = null,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetCustomerLedgerQuery(id, page, pageSize, branchId), ct);
        return Ok(result);
    }

    [HttpGet("{id:guid}/sales")]
    public async Task<ActionResult<PagedResult<SaleSummaryDto>>> GetCustomerSales(
        Guid id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] Guid? branchId = null,
        [FromQuery] bool unpaidOnly = false,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetCustomerSalesQuery(id, page, pageSize, branchId, unpaidOnly), ct);
        return Ok(result);
    }

    [HttpGet("{id:guid}/balance-summary")]
    public async Task<ActionResult<CustomerBalanceSummaryDto>> GetCustomerBalanceSummary(
        Guid id,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new GetCustomerBalanceSummaryQuery(id), ct);
        return Ok(result);
    }

    [HttpGet("{id:guid}/payments")]
    public async Task<ActionResult<CustomerPaymentsOverviewDto>> GetCustomerAccountPayments(
        Guid id,
        [FromQuery] Guid? branchId = null,
        [FromQuery] bool unallocatedOnly = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(
            new GetCustomerAccountPaymentsQuery(id, branchId, unallocatedOnly, page, pageSize), ct);
        return Ok(result);
    }

    [HttpPost("{id:guid}/payments")]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(RecordCustomerAccountPaymentResult), StatusCodes.Status201Created)]
    public async Task<ActionResult<RecordCustomerAccountPaymentResult>> RecordCustomerAccountPayment(
        Guid id,
        [FromBody] RecordCustomerAccountPaymentRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new RecordCustomerAccountPaymentCommand(
            id,
            request.Amount,
            request.PaymentMode,
            request.BranchId,
            request.Reference,
            request.Notes,
            request.Allocations,
            request.AutoAllocateFifo,
            request.FifoBranchId,
            request.PaymentAccountId)
        {
            IdempotencyKey = idempotencyKey
        };

        var result = await _mediator.Send(command, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpPost("{id:guid}/payments/{paymentId:guid}/allocate")]
    [RequiredIdempotencyKeyHeader]
    public async Task<ActionResult<AllocateCustomerPaymentResult>> AllocateCustomerPayment(
        Guid id,
        Guid paymentId,
        [FromBody] AllocateCustomerPaymentRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new AllocateCustomerPaymentCommand(
            id,
            paymentId,
            request.Allocations,
            request.Notes)
        {
            IdempotencyKey = idempotencyKey
        };

        var result = await _mediator.Send(command, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("{id:guid}/payments/{paymentId:guid}/allocate-fifo")]
    [RequiredIdempotencyKeyHeader]
    public async Task<ActionResult<AllocateCustomerPaymentResult>> AllocateCustomerPaymentFifo(
        Guid id,
        Guid paymentId,
        [FromBody] AllocateCustomerPaymentFifoRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new AllocateCustomerPaymentFifoCommand(
            id,
            paymentId,
            request?.BranchId,
            request?.Notes)
        {
            IdempotencyKey = idempotencyKey
        };

        var result = await _mediator.Send(command, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("{id:guid}/payments/allocate-fifo")]
    [RequiredIdempotencyKeyHeader]
    public async Task<ActionResult<AllocateAllCustomerPaymentsFifoResult>> AllocateAllCustomerPaymentsFifo(
        Guid id,
        [FromBody] AllocateAllCustomerPaymentsFifoRequest? request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new AllocateAllCustomerPaymentsFifoCommand(
            id,
            request?.SourceBranchId,
            request?.TargetBranchId,
            request?.Notes)
        {
            IdempotencyKey = idempotencyKey
        };

        var result = await _mediator.Send(command, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("{id:guid}/anonymize")]
    public async Task<ActionResult> AnonymizeCustomer(
        Guid id,
        CancellationToken ct)
    {
        await _mediator.Send(new AnonymizeCustomerCommand(id), ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/payment-reminder-draft")]
    public async Task<ActionResult<PaymentReminderDraftDto>> GetPaymentReminderDraft(
        Guid id,
        [FromQuery] Guid? saleId = null,
        [FromQuery] Guid? customerUdhaariId = null,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetPaymentReminderDraftQuery(id, saleId, customerUdhaariId), ct);
        return Ok(result);
    }

    [HttpGet("{id:guid}/payment-reminders")]
    public async Task<ActionResult<PagedResult<PaymentReminderDto>>> GetCustomerPaymentReminders(
        Guid id,
        [FromQuery] Guid? saleId = null,
        [FromQuery] Guid? customerUdhaariId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(
            new GetCustomerPaymentRemindersQuery(id, saleId, page, pageSize, customerUdhaariId),
            ct);
        return Ok(result);
    }

    [HttpPost("{id:guid}/payment-reminders")]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(PaymentReminderDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<PaymentReminderDto>> LogPaymentReminder(
        Guid id,
        [FromBody] LogPaymentReminderRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new LogPaymentReminderCommand(
            id,
            request.Channel,
            request.SaleId,
            request.Notes,
            request.CustomerUdhaariId)
        {
            IdempotencyKey = idempotencyKey
        };

        var result = await _mediator.Send(command, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpPost("udhaari")]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(CreateCustomerUdhaariResult), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(CreateCustomerUdhaariResult), StatusCodes.Status202Accepted)]
    public async Task<ActionResult<CreateCustomerUdhaariResult>> CreateCustomerUdhaari(
        [FromBody] CreateCustomerUdhaariRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new CreateCustomerUdhaariCommand(
            request.CustomerId,
            request.NewCustomer,
            request.BranchId,
            request.UdhaariType,
            request.Amount,
            request.EntryDate,
            request.DueDate,
            request.Notes,
            request.Reference,
            request.PaymentMode,
            request.PaymentAccountId,
            request.ConfirmDuplicatePhone)
        {
            IdempotencyKey = idempotencyKey
        };

        var result = await _mediator.Send(command, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        var statusCode = string.Equals(result.Status, "PENDING_APPROVAL", StringComparison.Ordinal)
            ? StatusCodes.Status202Accepted
            : StatusCodes.Status201Created;
        return StatusCode(statusCode, result);
    }

    [HttpGet("{id:guid}/udhaari")]
    public async Task<ActionResult<PagedResult<CustomerUdhaariDto>>> GetCustomerUdhaariList(
        Guid id,
        [FromQuery] Guid? branchId = null,
        [FromQuery] bool includeReversed = true,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(
            new GetCustomerUdhaariListQuery(id, branchId, includeReversed, page, pageSize),
            ct);
        return Ok(result);
    }

    [HttpGet("udhaari/{udhaariId:guid}")]
    public async Task<ActionResult<CustomerUdhaariDto>> GetCustomerUdhaariById(
        Guid udhaariId,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetCustomerUdhaariByIdQuery(udhaariId), ct);
        return Ok(result);
    }

    [HttpPost("udhaari/{udhaariId:guid}/reverse")]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(CustomerUdhaariReversalDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<CustomerUdhaariReversalDto>> ReverseCustomerUdhaari(
        Guid udhaariId,
        [FromBody] ReverseCustomerUdhaariRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new ReverseCustomerUdhaariCommand(udhaariId, request.Reason)
        {
            IdempotencyKey = idempotencyKey
        };

        var result = await _mediator.Send(command, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return StatusCode(StatusCodes.Status201Created, result);
    }
}

public record CreateCustomerUdhaariRequest(
    string UdhaariType,
    decimal Amount,
    string Notes,
    Guid? CustomerId = null,
    NewCustomerUdhaariInput? NewCustomer = null,
    Guid? BranchId = null,
    DateOnly? EntryDate = null,
    DateOnly? DueDate = null,
    string? Reference = null,
    string? PaymentMode = null,
    Guid? PaymentAccountId = null,
    bool ConfirmDuplicatePhone = false);

public record ReverseCustomerUdhaariRequest(string Reason);

public record LogPaymentReminderRequest(
    string Channel,
    Guid? SaleId = null,
    string? Notes = null,
    Guid? CustomerUdhaariId = null);

/// <summary>
/// Request body for updating a customer profile.
/// For <paramref name="Address"/>: <c>null</c>/omitted preserves the existing address; an empty or whitespace string clears it.
/// For <paramref name="Labels"/>: <c>null</c>/omitted preserves existing labels; an empty array (<c>[]</c>) clears all labels.
/// </summary>
public record UpdateCustomerProfileRequest(
    string Name,
    string? Phone = null,
    string? Gstin = null,
    string? Address = null,
    IReadOnlyList<string>? Labels = null);
/// <summary>
/// Request body for configuring a customer's credit limit and optional breach mode override.
/// For <paramref name="CreditLimit"/>: <c>null</c> means unlimited credit.
/// For <paramref name="CreditLimitBreachMode"/>: <c>null</c>/omitted preserves the existing override;
/// an empty or whitespace string clears the override so the customer inherits the global default;
/// otherwise must be <c>WARN_ONLY</c>, <c>REQUIRE_OWNER_APPROVAL</c>, or <c>HARD_BLOCK</c>.
/// </summary>
public record SetCustomerCreditLimitRequest(
    decimal? CreditLimit,
    string? CreditLimitBreachMode = null);

public record RecordCustomerAccountPaymentRequest(
    decimal Amount,
    string PaymentMode,
    Guid? BranchId = null,
    string? Reference = null,
    string? Notes = null,
    IReadOnlyList<PaymentAllocationLineInput>? Allocations = null,
    bool AutoAllocateFifo = false,
    Guid? FifoBranchId = null,
    Guid? PaymentAccountId = null);

public record AllocateCustomerPaymentRequest(
    IReadOnlyList<PaymentAllocationLineInput> Allocations,
    string? Notes = null);

public record AllocateCustomerPaymentFifoRequest(
    Guid? BranchId = null,
    string? Notes = null);

public record AllocateAllCustomerPaymentsFifoRequest(
    Guid? SourceBranchId = null,
    Guid? TargetBranchId = null,
    string? Notes = null);
