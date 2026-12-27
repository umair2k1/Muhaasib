using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Catalog.Barcodes;
using Muhaasib.Application.Catalog.Barcodes.ResolveBarcode;
using Muhaasib.Application.Sales.Search;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/pos")]
public class PosController : ControllerBase
{
    private readonly IMediator _mediator;

    public PosController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet("search")]
    public async Task<ActionResult<IReadOnlyList<PosSearchResultDto>>> Search([FromQuery] string? q, CancellationToken ct)
    {
        var result = await _mediator.Send(new PosSearchQuery(q ?? string.Empty), ct);
        return Ok(result);
    }

    [HttpGet("barcode")]
    [ProducesResponseType(typeof(IReadOnlyList<PosBarcodeLookupDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PosBarcodeLookupDto>>> ResolveBarcodeByQuery(
        [FromQuery] string? code,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new ResolveBarcodeQuery(code ?? string.Empty), ct);
        return Ok(result);
    }

    [HttpGet("barcode/{code}")]
    [ProducesResponseType(typeof(IReadOnlyList<PosBarcodeLookupDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PosBarcodeLookupDto>>> ResolveBarcode(string code, CancellationToken ct)
    {
        var result = await _mediator.Send(new ResolveBarcodeQuery(code), ct);
        return Ok(result);
    }

    [HttpGet("product/{id:guid}")]
    public async Task<ActionResult<PosProductDetailDto>> GetProduct(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new GetPosProductQuery(id), ct);
        return Ok(result);
    }

    [HttpPost("checkout")]
    [ProducesResponseType(typeof(Muhaasib.Application.Sales.Checkout.CheckoutResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(Muhaasib.Application.Sales.Checkout.CheckoutResult), StatusCodes.Status201Created)]
    public async Task<ActionResult<Muhaasib.Application.Sales.Checkout.CheckoutResult>> Checkout(
        [FromBody] Muhaasib.Application.Sales.Checkout.CheckoutCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] Muhaasib.Application.Behaviors.IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return BadRequest(new
            {
                code = "idempotency_key_required",
                message = "POST /pos/checkout requires an Idempotency-Key header."
            });
        }

        var cmdWithKey = command with { IdempotencyKey = idempotencyKey };
        var result = await _mediator.Send(cmdWithKey, ct);

        if (replayFlag.Replayed)
        {
            Response.Headers["Idempotent-Replayed"] = "true";
        }

        return Created($"/api/sales/{result.SaleId}", result);
    }

    public record CreateEstimateBody(
        IReadOnlyList<Muhaasib.Application.Sales.Checkout.CheckoutCartLine> Lines,
        Guid? CustomerId,
        string? WalkInCustomerName,
        decimal InvoiceDiscount,
        IReadOnlyList<Muhaasib.Application.Sales.Checkout.CheckoutPayment> Payments,
        string? Description,
        Guid? BelowMspApprovalRequestId = null,
        Guid? ExcessDiscountApprovalRequestId = null,
        string? PlaceOfSupplyStateCode = null,
        decimal? InvoiceDiscountPercent = null);

    [HttpPost("estimate")]
    [ProducesResponseType(typeof(Muhaasib.Application.Sales.Checkout.CheckoutResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(Muhaasib.Application.Sales.Checkout.CheckoutResult), StatusCodes.Status201Created)]
    public async Task<ActionResult<Muhaasib.Application.Sales.Checkout.CheckoutResult>> CreateEstimate(
        [FromBody] CreateEstimateBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] Muhaasib.Application.Behaviors.IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new Muhaasib.Application.Sales.Checkout.CheckoutCommand(
            body.Lines,
            body.CustomerId,
            body.WalkInCustomerName,
            body.InvoiceDiscount,
            Muhaasib.Domain.Sales.InvoiceType.Estimate,
            body.Payments,
            body.Description,
            body.BelowMspApprovalRequestId,
            body.ExcessDiscountApprovalRequestId,
            PlaceOfSupplyStateCode: body.PlaceOfSupplyStateCode,
            InvoiceDiscountPercent: body.InvoiceDiscountPercent)
        {
            IdempotencyKey = idempotencyKey,
            IdempotencyRequired = false
        };

        var result = await _mediator.Send(command, ct);

        if (replayFlag.Replayed)
        {
            Response.Headers["Idempotent-Replayed"] = "true";
        }

        return Created($"/api/sales/{result.SaleId}", result);
    }

    [HttpPost("quotation")]
    [ProducesResponseType(typeof(Muhaasib.Application.Sales.Checkout.CheckoutResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(Muhaasib.Application.Sales.Checkout.CheckoutResult), StatusCodes.Status201Created)]
    public async Task<ActionResult<Muhaasib.Application.Sales.Checkout.CheckoutResult>> CreateQuotation(
        [FromBody] CreateEstimateBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] Muhaasib.Application.Behaviors.IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var command = new Muhaasib.Application.Sales.Checkout.CheckoutCommand(
            body.Lines,
            body.CustomerId,
            body.WalkInCustomerName,
            body.InvoiceDiscount,
            Muhaasib.Domain.Sales.InvoiceType.Quotation,
            body.Payments,
            body.Description,
            body.BelowMspApprovalRequestId,
            body.ExcessDiscountApprovalRequestId,
            PlaceOfSupplyStateCode: body.PlaceOfSupplyStateCode,
            InvoiceDiscountPercent: body.InvoiceDiscountPercent)
        {
            IdempotencyKey = idempotencyKey,
            IdempotencyRequired = false
        };

        var result = await _mediator.Send(command, ct);

        if (replayFlag.Replayed)
        {
            Response.Headers["Idempotent-Replayed"] = "true";
        }

        return Created($"/api/sales/{result.SaleId}", result);
    }

    [HttpPost("quotation/{id:guid}/convert")]
    [ProducesResponseType(typeof(ConvertEstimateResponse), StatusCodes.Status201Created)]
    public Task<ActionResult<ConvertEstimateResponse>> ConvertQuotation(
        Guid id,
        [FromBody] ConvertEstimateBody? body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] Muhaasib.Application.Behaviors.IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
        => ConvertEstimate(id, body, idempotencyKey, replayFlag, ct);

    public record ConvertEstimateBody(
        IReadOnlyList<Muhaasib.Application.Sales.Checkout.CheckoutPayment>? Payments,
        Guid? CreditLimitApprovalRequestId = null);

    [HttpPost("estimate/{id:guid}/convert")]
    [ProducesResponseType(typeof(ConvertEstimateResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<ConvertEstimateResponse>> ConvertEstimate(
        Guid id,
        [FromBody] ConvertEstimateBody? body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] Muhaasib.Application.Behaviors.IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return BadRequest(new
            {
                code = "idempotency_key_required",
                message = "POST /pos/estimate/{id}/convert requires an Idempotency-Key header."
            });
        }

        var payments = body?.Payments ?? Array.Empty<Muhaasib.Application.Sales.Checkout.CheckoutPayment>();
        var command = new Muhaasib.Application.Sales.ConvertEstimate.ConvertEstimateCommand(
            id,
            payments,
            body?.CreditLimitApprovalRequestId)
        {
            IdempotencyKey = idempotencyKey
        };

        var result = await _mediator.Send(command, ct);

        if (replayFlag.Replayed)
        {
            Response.Headers["Idempotent-Replayed"] = "true";
        }

        return Created($"/api/sales/{result.NewSaleId}", new ConvertEstimateResponse(
            SaleId: result.NewSaleId,
            InvoiceNumber: result.InvoiceNumber,
            GrandTotal: result.GrandTotal,
            AmountPaid: result.AmountPaid,
            Balance: result.Balance,
            CreditLimitWarning: result.CreditLimitWarning));
    }
}

public record ConvertEstimateResponse(
    Guid SaleId,
    string InvoiceNumber,
    decimal GrandTotal,
    decimal AmountPaid,
    decimal Balance,
    Muhaasib.Application.Sales.Checkout.CreditLimitWarningDto? CreditLimitWarning = null);
