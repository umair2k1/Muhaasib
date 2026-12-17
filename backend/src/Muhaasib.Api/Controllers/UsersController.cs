using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Identity.Users.AssignBranch;
using Muhaasib.Application.Identity.Users.AssignRole;
using Muhaasib.Application.Identity.Users.CreateUser;
using Muhaasib.Application.Identity.Users.DeactivateUser;
using Muhaasib.Application.Identity.Users.GetUsers;
using Muhaasib.Application.Identity.Users.SetDiscountLimit;
using Muhaasib.Application.Identity.Password.AdminResetPassword;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/users")]
public class UsersController : ControllerBase
{
    private readonly IMediator _mediator;
    public UsersController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
        => Ok(await _mediator.Send(new GetUsersQuery(), ct));

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateUserCommand command, CancellationToken ct)
    {
        var id = await _mediator.Send(command, ct);
        return Created($"/api/users/{id}", new { id });
    }

    [HttpPost("{id:guid}/roles")]
    public async Task<IActionResult> AssignRole(Guid id, [FromBody] AssignRoleBody body, CancellationToken ct)
    {
        await _mediator.Send(new AssignRoleCommand(id, body.RoleId, body.BranchId), ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/branches")]
    public async Task<IActionResult> AssignBranch(Guid id, [FromBody] AssignBranchBody body, CancellationToken ct)
    {
        await _mediator.Send(new AssignBranchCommand(id, body.BranchId, body.IsDefault), ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/deactivate")]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken ct)
    {
        await _mediator.Send(new DeactivateUserCommand(id), ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/reset-password")]
    public async Task<IActionResult> ResetPassword(Guid id, [FromBody] ResetPasswordBody body, CancellationToken ct)
    {
        await _mediator.Send(new AdminResetPasswordCommand(id, body.NewTemporaryPassword), ct);
        return NoContent();
    }

    [HttpPatch("{id:guid}/discount-limit")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> SetDiscountLimit(Guid id, [FromBody] SetDiscountLimitBody body, CancellationToken ct)
    {
        await _mediator.Send(new SetUserDiscountLimitCommand(id, body.MaxDiscountPercent, body.MaxDiscountAmount), ct);
        return NoContent();
    }
}

public record AssignRoleBody(Guid RoleId, Guid? BranchId = null);
public record AssignBranchBody(Guid BranchId, bool IsDefault = false);
public record ResetPasswordBody(string NewTemporaryPassword);
public record SetDiscountLimitBody(decimal? MaxDiscountPercent = null, decimal? MaxDiscountAmount = null);
