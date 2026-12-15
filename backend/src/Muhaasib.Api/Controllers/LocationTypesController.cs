using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Tenancy.LocationTypes.CreateLocationType;
using Muhaasib.Application.Tenancy.LocationTypes.GetLocationTypes;
using Muhaasib.Application.Tenancy.LocationTypes.UpdateLocationType;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/location-types")]
public class LocationTypesController : ControllerBase
{
    private readonly IMediator _mediator;
    public LocationTypesController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool includeInactive = false, CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetLocationTypesQuery(includeInactive), ct));

    [HttpPost]
    [ProducesResponseType(typeof(LocationTypeCreatedDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<LocationTypeCreatedDto>> Create([FromBody] CreateLocationTypeCommand command, CancellationToken ct)
    {
        var id = await _mediator.Send(command, ct);
        return Created($"/api/location-types/{id}", new LocationTypeCreatedDto(id));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateLocationTypeBody body, CancellationToken ct)
    {
        await _mediator.Send(
            new UpdateLocationTypeCommand(id, body.Name, body.MaintainsCashBalance, body.HoldsInventory, body.IsActive),
            ct);
        return NoContent();
    }
}

public record LocationTypeCreatedDto(Guid Id);

public record UpdateLocationTypeBody(
    string Name,
    bool MaintainsCashBalance,
    bool HoldsInventory,
    bool IsActive = true);
