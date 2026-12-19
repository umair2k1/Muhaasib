using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Customers.Crud.CreateCustomer;
using Muhaasib.Application.Customers.Crud.GetCustomerById;
using Muhaasib.Application.Customers.Crud.GetCustomers;
using Muhaasib.Application.Customers.Crud.SetCustomerCreditLimit;
using Muhaasib.Application.Customers.Crud.UpdateCustomerProfile;
using Muhaasib.Application.Customers.GetCreditBalance;
using Muhaasib.Application.Customers.GetCustomerLedger;
using Muhaasib.Application.Customers.GetCustomerSales;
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
        await _mediator.Send(new SetCustomerCreditLimitCommand(id, request.CreditLimit), ct);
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
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetCustomerSalesQuery(id, page, pageSize), ct);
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
}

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
public record SetCustomerCreditLimitRequest(decimal? CreditLimit);
