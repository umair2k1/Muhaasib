using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.FinanceOps.ExpenseCategories;
using Muhaasib.Application.FinanceOps.ExpenseCategories.CreateExpenseCategory;
using Muhaasib.Application.FinanceOps.ExpenseCategories.GetExpenseCategories;
using Muhaasib.Application.FinanceOps.ExpenseCategories.SetExpenseCategoryStatus;
using Muhaasib.Application.FinanceOps.ExpenseCategories.UpdateExpenseCategory;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/expense-categories")]
public class ExpenseCategoriesController : ControllerBase
{
    private readonly IMediator _mediator;

    public ExpenseCategoriesController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ExpenseCategoryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ExpenseCategoryDto>>> List(
        [FromQuery] bool includeInactive = false,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetExpenseCategoriesQuery(includeInactive), ct));

    [HttpPost]
    [ProducesResponseType(typeof(ExpenseCategoryDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ExpenseCategoryDto>> Create(
        [FromBody] CreateExpenseCategoryCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Created($"/api/expense-categories/{result.Id}", result);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ExpenseCategoryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ExpenseCategoryDto>> Update(
        Guid id,
        [FromBody] UpdateExpenseCategoryBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new UpdateExpenseCategoryCommand(id, body.Name, body.IsActive) { IdempotencyKey = idempotencyKey },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("{id:guid}/deactivate")]
    [ProducesResponseType(typeof(ExpenseCategoryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ExpenseCategoryDto>> Deactivate(
        Guid id,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new SetExpenseCategoryStatusCommand(id, IsActive: false) { IdempotencyKey = idempotencyKey },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("{id:guid}/activate")]
    [ProducesResponseType(typeof(ExpenseCategoryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ExpenseCategoryDto>> Activate(
        Guid id,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new SetExpenseCategoryStatusCommand(id, IsActive: true) { IdempotencyKey = idempotencyKey },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }
}

public record UpdateExpenseCategoryBody(string Name, bool? IsActive = null);
