using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Identity.Roles.CreateRole;
using Muhaasib.Application.Identity.Roles.GetRoles;
using Muhaasib.Application.Identity.Roles.UpdateRole;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/roles")]
public class RolesController : ControllerBase
{
    private readonly IMediator _mediator;
    public RolesController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
        => Ok(await _mediator.Send(new GetRolesQuery(), ct));

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateRoleCommand command, CancellationToken ct)
    {
        var id = await _mediator.Send(command, ct);
        return Created($"/api/roles/{id}", new { id });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateRoleBody body, CancellationToken ct)
    {
        await _mediator.Send(new UpdateRoleCommand(id, body.Name, body.PermissionCodes), ct);
        return NoContent();
    }
}

public record UpdateRoleBody(string Name, IReadOnlyList<string> PermissionCodes);
