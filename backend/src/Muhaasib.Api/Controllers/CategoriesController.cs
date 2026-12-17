using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Catalog.Categories;
using Muhaasib.Application.Catalog.Categories.CreateCategory;
using Muhaasib.Application.Catalog.Categories.GetCategories;
using Muhaasib.Application.Catalog.Categories.GetCategoryById;
using Muhaasib.Application.Catalog.Categories.UpdateCategory;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/categories")]
public class CategoriesController : ControllerBase
{
    private readonly IMediator _mediator;

    public CategoriesController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<CategoryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<CategoryDto>>> List(
        [FromQuery] bool? isActive,
        [FromQuery] string? search,
        CancellationToken ct) =>
        Ok(await _mediator.Send(new GetCategoriesQuery(isActive, search), ct));

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(CategoryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<CategoryDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _mediator.Send(new GetCategoryByIdQuery(id), ct));

    [HttpPost]
    [ProducesResponseType(typeof(CreatedIdResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<CreatedIdResponse>> Create([FromBody] CreateCategoryCommand command, CancellationToken ct)
    {
        var id = await _mediator.Send(command, ct);
        return CreatedAtAction(nameof(GetById), new { id }, new CreatedIdResponse(id));
    }

    [HttpPatch("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateCategoryBody body, CancellationToken ct)
    {
        await _mediator.Send(new UpdateCategoryCommand(
            id,
            body.Name,
            body.Description,
            body.IsActive,
            body.Attributes), ct);
        return NoContent();
    }
}

public record UpdateCategoryBody(
    string? Name = null,
    string? Description = null,
    bool? IsActive = null,
    IReadOnlyList<CategoryAttributeInput>? Attributes = null);
