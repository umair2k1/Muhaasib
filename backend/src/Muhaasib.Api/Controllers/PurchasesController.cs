using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Documents;
using Muhaasib.Application.Documents.GetDocumentAttachments;
using Muhaasib.Application.Documents.UploadDocumentAttachment;
using Muhaasib.Application.Purchasing.GetPurchases;
using Muhaasib.Application.Purchasing.ReclassifyDocument;
using Muhaasib.Application.Purchasing.StockIn;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Purchasing;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/purchases")]
public class PurchasesController : ControllerBase
{
    private readonly IMediator _mediator;

    public PurchasesController(IMediator mediator) => _mediator = mediator;

    [HttpPost]
    [ProducesResponseType(typeof(StockInResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<StockInResult>> StockIn(
        [FromBody] StockInCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] GetPurchasesQuery query, CancellationToken ct) =>
        Ok(await _mediator.Send(query, ct));

    [HttpGet("unbilled")]
    [ProducesResponseType(typeof(PagedResult<PurchaseDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<PurchaseDto>>> ListUnbilled(
        [FromQuery] Guid? productId = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] DateOnly? fromDate = null,
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetPurchasesQuery(
            productId, branchId, fromDate, toDate, PurchaseDocumentClassification.Unbilled, page, pageSize), ct));

    [HttpPost("{id:guid}/reclassify-document")]
    [ProducesResponseType(typeof(PurchaseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<PurchaseDto>> ReclassifyDocument(
        Guid id,
        [FromBody] ReclassifyPurchaseDocumentBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new ReclassifyPurchaseDocumentCommand(
            id,
            body.SupplierInvoiceNo,
            body.Reason,
            body.ExpectedRowVersion)
        {
            IdempotencyKey = idempotencyKey
        }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("{id:guid}/attachments")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(DocumentAttachmentDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DocumentAttachmentDto>> UploadAttachment(
        Guid id,
        IFormFile? file,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        [FromServices] IOptions<ObjectStorageOptions> options,
        CancellationToken ct)
    {
        var (bytes, sha256, fileName, contentType) = await DocumentsController.ReadUploadAsync(
            file, options.Value.MaxAttachmentSizeBytes, ct);
        var result = await _mediator.Send(
            new UploadDocumentAttachmentCommand(DocumentOwnerType.Purchase, id, bytes, sha256, fileName, contentType)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpGet("{id:guid}/attachments")]
    [ProducesResponseType(typeof(IReadOnlyList<DocumentAttachmentDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<DocumentAttachmentDto>>> ListAttachments(
        Guid id,
        [FromQuery] bool includeRemoved = false,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetDocumentAttachmentsQuery(DocumentOwnerType.Purchase, id, includeRemoved), ct));
}

public record ReclassifyPurchaseDocumentBody(
    string SupplierInvoiceNo,
    string Reason,
    uint? ExpectedRowVersion = null);
