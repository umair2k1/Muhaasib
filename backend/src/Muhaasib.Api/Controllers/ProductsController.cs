using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Catalog.Products;
using Muhaasib.Application.Catalog.Products.AddProductVariant;
using Muhaasib.Application.Catalog.Products.CreateProduct;
using Muhaasib.Application.Catalog.Products.GetProductById;
using Muhaasib.Application.Catalog.Products.GetProducts;
using Muhaasib.Application.Catalog.Products.GetProductVariants;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.Catalog.Products.SetBranchSellPrice;
using Muhaasib.Application.Catalog.Products.SuggestVariantPrice;
using Muhaasib.Application.Catalog.Products.UpdateProduct;
using Muhaasib.Application.Catalog.Products.UpdateProductVariant;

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
            body.IsTaxable,
            body.CategoryId,
            body.AttributeValues,
            body.WholesalePrice,
            body.MinimumSellingPrice,
            body.ClearWholesalePrice,
            body.ClearMinimumSellingPrice), ct);
        return NoContent();
    }

    [HttpPatch("{id:guid}/branch-price")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> SetBranchPrice(Guid id, [FromBody] SetBranchPriceBody body, CancellationToken ct)
    {
        await _mediator.Send(new SetBranchSellPriceCommand(id, body.BranchId, body.SellPriceOverride), ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/variants")]
    [ProducesResponseType(typeof(IReadOnlyList<ProductVariantDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ProductVariantDto>>> ListVariants(
        Guid id,
        [FromQuery] bool? isActive,
        CancellationToken ct) =>
        Ok(await _mediator.Send(new GetProductVariantsQuery(id, isActive), ct));

    [HttpPost("{id:guid}/variants")]
    [ProducesResponseType(typeof(CreatedIdResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<CreatedIdResponse>> AddVariant(
        Guid id,
        [FromBody] AddProductVariantBody body,
        CancellationToken ct)
    {
        var variantId = await _mediator.Send(new AddProductVariantCommand(
            id,
            body.Sku,
            body.Name,
            body.SellPrice,
            body.PurchasePrice,
            body.AttributeValues,
            body.IsDefault,
            body.WholesalePrice,
            body.MinimumSellingPrice), ct);
        return CreatedAtAction(nameof(ListVariants), new { id }, new CreatedIdResponse(variantId));
    }

    [HttpPatch("{id:guid}/variants/{variantId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> UpdateVariant(
        Guid id,
        Guid variantId,
        [FromBody] UpdateProductVariantBody body,
        CancellationToken ct)
    {
        await _mediator.Send(new UpdateProductVariantCommand(
            id,
            variantId,
            body.Sku,
            body.Name,
            body.SellPrice,
            body.PurchasePrice,
            body.AttributeValues,
            body.IsDefault,
            body.IsActive,
            body.WholesalePrice,
            body.MinimumSellingPrice,
            body.ClearWholesalePrice,
            body.ClearMinimumSellingPrice), ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/variants/{variantId:guid}/price-suggestions")]
    [ProducesResponseType(typeof(ApprovalRequestDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ApprovalRequestDto>> SuggestVariantPrice(
        Guid id,
        Guid variantId,
        [FromBody] SuggestVariantPriceBody body,
        CancellationToken ct)
    {
        var dto = await _mediator.Send(new SuggestVariantPriceCommand(
            id,
            variantId,
            body.SellPrice,
            body.WholesalePrice,
            body.MinimumSellingPrice,
            body.Reason), ct);
        return Created($"/api/approvals/{dto.Id}", dto);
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
    bool? IsTaxable = null,
    Guid? CategoryId = null,
    IReadOnlyDictionary<string, string?>? AttributeValues = null,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    bool ClearWholesalePrice = false,
    bool ClearMinimumSellingPrice = false);

public record AddProductVariantBody(
    string Sku,
    string Name,
    decimal SellPrice,
    decimal PurchasePrice,
    IReadOnlyDictionary<string, string?>? AttributeValues = null,
    bool IsDefault = false,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null);

public record UpdateProductVariantBody(
    string? Sku = null,
    string? Name = null,
    decimal? SellPrice = null,
    decimal? PurchasePrice = null,
    IReadOnlyDictionary<string, string?>? AttributeValues = null,
    bool? IsDefault = null,
    bool? IsActive = null,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    bool ClearWholesalePrice = false,
    bool ClearMinimumSellingPrice = false);

public record SetBranchPriceBody(Guid BranchId, decimal? SellPriceOverride = null);

public record SuggestVariantPriceBody(
    decimal? SellPrice = null,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    string? Reason = null);
