using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Sales.Warranties;
using Muhaasib.Application.Sales.Warranties.ActivateWarranty;
using Muhaasib.Application.Sales.Warranties.AttachSerial;
using Muhaasib.Application.Sales.Warranties.GetWarrantyById;
using Muhaasib.Application.Sales.Warranties.GetWarrantyRegistrations;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/warranties")]
public class WarrantiesController : ControllerBase
{
    private readonly IMediator _mediator;

    public WarrantiesController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<WarrantyRegistrationDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<WarrantyRegistrationDto>>> List(
        [FromQuery] GetWarrantyRegistrationsQuery query,
        CancellationToken ct) =>
        Ok(await _mediator.Send(query, ct));

    [HttpGet("missing-serials")]
    [ProducesResponseType(typeof(PagedResult<WarrantyRegistrationDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<WarrantyRegistrationDto>>> MissingSerials(
        [FromQuery] Guid? branchId,
        [FromQuery] Guid? customerId,
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        Ok(await _mediator.Send(new GetWarrantyRegistrationsQuery(
            BranchId: branchId,
            CustomerId: customerId,
            Search: search,
            MissingSerialsOnly: true,
            Page: page,
            PageSize: pageSize), ct));

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(WarrantyRegistrationDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<WarrantyRegistrationDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _mediator.Send(new GetWarrantyByIdQuery(id), ct));

    public record AttachSerialBody(string SerialNumber, bool ActivateWarranty = true);

    [HttpPost("{id:guid}/attach-serial")]
    [ProducesResponseType(typeof(WarrantyRegistrationDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<WarrantyRegistrationDto>> AttachSerial(
        Guid id,
        [FromBody] AttachSerialBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new AttachSerialCommand(id, body.SerialNumber, body.ActivateWarranty)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    public record ActivateWarrantyBody(int? WarrantyMonthsOverride = null);

    [HttpPost("{id:guid}/activate")]
    [ProducesResponseType(typeof(WarrantyRegistrationDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<WarrantyRegistrationDto>> ActivateWarranty(
        Guid id,
        [FromBody] ActivateWarrantyBody? body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new ActivateWarrantyCommand(id, body?.WarrantyMonthsOverride)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }
}
