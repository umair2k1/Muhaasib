using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Catalog.Products;
using Muhaasib.Application.Catalog.Products.CreateProduct;
using Muhaasib.Application.Catalog.Products.GetProductById;
using Muhaasib.Application.Catalog.Products.GetProducts;
using Muhaasib.Application.Catalog.Products.SetBranchSellPrice;
using Muhaasib.Application.Catalog.Products.UpdateProduct;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/products")]
public class ProductsController : ControllerBase
{
    private readonly IMediator _mediator;

    public ProductsController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<ProductDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<ProductDto>>> List([FromQuery] GetProductsQuery query, CancellationToken ct) =>
        Ok(await _mediator.Send(query, ct));

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProductDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _mediator.Send(new GetProductByIdQuery(id), ct));

    [HttpPost]
    [ProducesResponseType(typeof(CreatedIdResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<CreatedIdResponse>> Create([FromBody] CreateProductCommand command, CancellationToken ct)
    {
        var id = await _mediator.Send(command, ct);
        return CreatedAtAction(nameof(GetById), new { id }, new CreatedIdResponse(id));
    }

    [HttpPatch("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateProductBody body, CancellationToken ct)
    {
        await _mediator.Send(new UpdateProductCommand(
            id,
            body.Name,
            body.SellPrice,
            body.PurchasePrice,
            body.GstRate,
            body.Description,
            body.IsActive,
            body.Category,
            body.HsnCode,
            body.IsTaxable), ct);
        return NoContent();
    }

    [HttpPatch("{id:guid}/branch-price")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> SetBranchPrice(Guid id, [FromBody] SetBranchPriceBody body, CancellationToken ct)
    {
        await _mediator.Send(new SetBranchSellPriceCommand(id, body.BranchId, body.SellPriceOverride), ct);
        return NoContent();
    }
}

public record UpdateProductBody(
    string? Name = null,
    decimal? SellPrice = null,
    decimal? PurchasePrice = null,
    decimal? GstRate = null,
    string? Description = null,
    bool? IsActive = null,
    string? Category = null,
    string? HsnCode = null,
    bool? IsTaxable = null);

public record SetBranchPriceBody(Guid BranchId, decimal? SellPriceOverride = null);
