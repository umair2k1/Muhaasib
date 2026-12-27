using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Catalog.Barcodes;
using Muhaasib.Application.Catalog.Barcodes.LookupExternalBarcode;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/catalog")]
public class CatalogLookupController : ControllerBase
{
    private readonly IMediator _mediator;

    public CatalogLookupController(IMediator mediator) => _mediator = mediator;

    [HttpGet("barcode-lookup/{code}")]
    [ProducesResponseType(typeof(BarcodeLookupResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<BarcodeLookupResponseDto>> LookupBarcode(
        string code,
        [FromQuery] bool refresh = false,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new LookupExternalBarcodeQuery(code, refresh), ct));

    [HttpGet("hsn/search")]
    [ProducesResponseType(typeof(IReadOnlyList<HsnReferenceItem>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<HsnReferenceItem>>> SearchHsn(
        [FromQuery] string? q = null,
        [FromQuery] int limit = 25,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new SearchHsnQuery(q, limit), ct));
}
