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
using Muhaasib.Application.Catalog.Barcodes;
using Muhaasib.Application.Catalog.Barcodes.AddProductBarcode;
using Muhaasib.Application.Catalog.Barcodes.DeleteProductBarcode;
using Muhaasib.Application.Catalog.Barcodes.GenerateInternalBarcode;
using Muhaasib.Application.Catalog.Barcodes.GetAllBarcodes;
using Muhaasib.Application.Catalog.Barcodes.GetBarcodeLabel;
using Muhaasib.Application.Catalog.Barcodes.GetVariantBarcodes;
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
            body.ClearMinimumSellingPrice,
            body.IsSerialized,
            body.WarrantyMonths,
            body.ClearWarrantyMonths,
            body.RequiresSerialForWarranty,
            body.UnitOfMeasure,
            body.AllowDecimalQty,
            body.SecondaryUnitOfMeasure,
            body.SecondaryToBaseFactor,
            body.ClearSecondaryUnit,
            body.ClearCategory,
            body.Mrp,
            body.ExchangePrice,
            body.ClearMrp,
            body.ClearExchangePrice), ct);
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
            body.MinimumSellingPrice,
            body.UnitOfMeasure,
            body.AllowDecimalQty,
            body.SecondaryUnitOfMeasure,
            body.SecondaryToBaseFactor,
            body.Mrp,
            body.ExchangePrice), ct);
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
            body.ClearMinimumSellingPrice,
            body.UnitOfMeasure,
            body.AllowDecimalQty,
            body.SecondaryUnitOfMeasure,
            body.SecondaryToBaseFactor,
            body.ClearUnitOfMeasureOverrides,
            body.ClearSecondaryUnit,
            body.Mrp,
            body.ExchangePrice,
            body.ClearMrp,
            body.ClearExchangePrice), ct);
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

    [HttpGet("barcodes")]
    [ProducesResponseType(typeof(IReadOnlyList<ProductBarcodeDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ProductBarcodeDto>>> ListAllBarcodes(CancellationToken ct) =>
        Ok(await _mediator.Send(new GetAllBarcodesQuery(), ct));

    [HttpGet("{id:guid}/variants/{variantId:guid}/barcodes")]
    [ProducesResponseType(typeof(IReadOnlyList<ProductBarcodeDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ProductBarcodeDto>>> ListVariantBarcodes(
        Guid id,
        Guid variantId,
        CancellationToken ct) =>
        Ok(await _mediator.Send(new GetVariantBarcodesQuery(id, variantId), ct));

    [HttpPost("{id:guid}/variants/{variantId:guid}/barcodes")]
    [ProducesResponseType(typeof(ProductBarcodeDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ProductBarcodeDto>> AddVariantBarcode(
        Guid id,
        Guid variantId,
        [FromBody] AddProductBarcodeBody body,
        CancellationToken ct)
    {
        var dto = await _mediator.Send(new AddProductBarcodeCommand(
            id,
            variantId,
            body.Barcode,
            body.BarcodeType,
            body.Format,
            body.IsPrimary), ct);
        return CreatedAtAction(nameof(ListVariantBarcodes), new { id, variantId }, dto);
    }

    [HttpPost("{id:guid}/variants/{variantId:guid}/barcodes/generate")]
    [ProducesResponseType(typeof(ProductBarcodeDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ProductBarcodeDto>> GenerateInternalBarcode(
        Guid id,
        Guid variantId,
        [FromBody] GenerateInternalBarcodeBody? body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var dto = await _mediator.Send(new GenerateInternalBarcodeCommand(
            id,
            variantId,
            body?.Format,
            body?.IsPrimary ?? false)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        return CreatedAtAction(nameof(ListVariantBarcodes), new { id, variantId }, dto);
    }

    [HttpDelete("{id:guid}/variants/{variantId:guid}/barcodes/{barcodeId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteVariantBarcode(
        Guid id,
        Guid variantId,
        Guid barcodeId,
        CancellationToken ct)
    {
        await _mediator.Send(new DeleteProductBarcodeCommand(id, variantId, barcodeId), ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/variants/{variantId:guid}/barcodes/{barcodeId:guid}/label")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetBarcodeLabel(
        Guid id,
        Guid variantId,
        Guid barcodeId,
        [FromQuery] int quantity = 1,
        CancellationToken ct = default)
    {
        var pdfBytes = await _mediator.Send(new GetBarcodeLabelQuery(id, variantId, barcodeId, quantity), ct);
        return File(pdfBytes, "application/pdf", $"barcode-{barcodeId}.pdf");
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
    bool ClearMinimumSellingPrice = false,
    bool? IsSerialized = null,
    int? WarrantyMonths = null,
    bool ClearWarrantyMonths = false,
    bool? RequiresSerialForWarranty = null,
    string? UnitOfMeasure = null,
    bool? AllowDecimalQty = null,
    string? SecondaryUnitOfMeasure = null,
    decimal? SecondaryToBaseFactor = null,
    bool ClearSecondaryUnit = false,
    bool ClearCategory = false,
    decimal? Mrp = null,
    decimal? ExchangePrice = null,
    bool ClearMrp = false,
    bool ClearExchangePrice = false);

public record AddProductVariantBody(
    string Sku,
    string Name,
    decimal SellPrice,
    decimal PurchasePrice,
    IReadOnlyDictionary<string, string?>? AttributeValues = null,
    bool IsDefault = false,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    string? UnitOfMeasure = null,
    bool? AllowDecimalQty = null,
    string? SecondaryUnitOfMeasure = null,
    decimal? SecondaryToBaseFactor = null,
    decimal? Mrp = null,
    decimal? ExchangePrice = null);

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
    bool ClearMinimumSellingPrice = false,
    string? UnitOfMeasure = null,
    bool? AllowDecimalQty = null,
    string? SecondaryUnitOfMeasure = null,
    decimal? SecondaryToBaseFactor = null,
    bool ClearUnitOfMeasureOverrides = false,
    bool ClearSecondaryUnit = false,
    decimal? Mrp = null,
    decimal? ExchangePrice = null,
    bool ClearMrp = false,
    bool ClearExchangePrice = false);

public record SetBranchPriceBody(Guid BranchId, decimal? SellPriceOverride = null);

public record SuggestVariantPriceBody(
    decimal? SellPrice = null,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    string? Reason = null);

public record AddProductBarcodeBody(
    string Barcode,
    string BarcodeType = "Manufacturer",
    string? Format = null,
    bool IsPrimary = false);

public record GenerateInternalBarcodeBody(
    string? Format = null,
    bool IsPrimary = false);
