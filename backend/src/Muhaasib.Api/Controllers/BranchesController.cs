using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Tenancy.Branches;
using Muhaasib.Application.Tenancy.Branches.CreateBranch;
using Muhaasib.Application.Tenancy.Branches.GetBranchById;
using Muhaasib.Application.Tenancy.Branches.GetBranches;
using Muhaasib.Application.Tenancy.Branches.UpdateBranch;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/branches")]
public class BranchesController : ControllerBase
{
    private readonly IMediator _mediator;
    public BranchesController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<BranchDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<BranchDto>>> List(CancellationToken ct) =>
        Ok(await _mediator.Send(new GetBranchesQuery(), ct));

    [HttpPost]
    [ProducesResponseType(typeof(CreatedIdResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<CreatedIdResponse>> Create([FromBody] CreateBranchCommand command, CancellationToken ct)
    {
        var id = await _mediator.Send(command, ct);
        return CreatedAtAction(nameof(GetById), new { id }, new CreatedIdResponse(id));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(BranchDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<BranchDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _mediator.Send(new GetBranchByIdQuery(id), ct));

    [HttpPatch("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateBranchBody body, CancellationToken ct)
    {
        await _mediator.Send(new UpdateBranchCommand(id, body.Name, body.Address, body.Phone,
            body.Email, body.Gstin, body.IsActive, body.LocationType, body.LocationTypeId), ct);
        return NoContent();
    }
}

public record UpdateBranchBody(
    string Name,
    string? Address,
    string? Phone,
    string? Email,
    string? Gstin,
    bool IsActive,
    string? LocationType = null,
    Guid? LocationTypeId = null);
