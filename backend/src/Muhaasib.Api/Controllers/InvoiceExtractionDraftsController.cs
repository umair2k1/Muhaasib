using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Purchasing.Extraction;
using Muhaasib.Application.Purchasing.Extraction.ConfirmPurchaseExtractionDraft;
using Muhaasib.Application.Purchasing.Extraction.CreatePurchaseExtractionDraft;
using Muhaasib.Application.Purchasing.Extraction.GetPurchaseExtractionDrafts;
using Muhaasib.Application.Purchasing.Extraction.RejectPurchaseExtractionDraft;
using Muhaasib.Application.Purchasing.Extraction.ReviewPurchaseExtractionDraft;

namespace Muhaasib.Api.Controllers;

/// <summary>
/// Optional §21 OCR/AI invoice extraction draft endpoints.
/// Kept intentionally separate from <see cref="PurchasesController"/> so the module can be
/// disabled or removed with zero impact on core purchasing, billing, inventory, or accounting.
/// </summary>
[ApiController]
[Route("api/purchases/extraction-drafts")]
public class InvoiceExtractionDraftsController : ControllerBase
{
    private readonly IMediator _mediator;

    public InvoiceExtractionDraftsController(IMediator mediator) => _mediator = mediator;

    [HttpGet("status")]
    [ProducesResponseType(typeof(InvoiceOcrStatusDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<InvoiceOcrStatusDto>> GetStatus(CancellationToken ct)
        => Ok(await _mediator.Send(new GetInvoiceOcrStatusQuery(), ct));

    [HttpPost]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(PurchaseExtractionDraftDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<PurchaseExtractionDraftDto>> CreateDraft(
        IFormFile? file,
        [FromForm] string payloadJson,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        [FromServices] IOptions<ObjectStorageOptions> options,
        CancellationToken ct)
    {
        var (bytes, sha256, fileName, contentType) = await DocumentsController.ReadUploadAsync(
            file, options.Value.MaxAttachmentSizeBytes, ct);
        var result = await _mediator.Send(
            new CreatePurchaseExtractionDraftCommand(bytes, sha256, fileName, contentType, payloadJson)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<PurchaseExtractionDraftSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<PurchaseExtractionDraftSummaryDto>>> ListDrafts(
        [FromQuery] GetPurchaseExtractionDraftsQuery query,
        CancellationToken ct)
        => Ok(await _mediator.Send(query, ct));

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(PurchaseExtractionDraftDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<PurchaseExtractionDraftDto>> GetDraftById(Guid id, CancellationToken ct)
        => Ok(await _mediator.Send(new GetPurchaseExtractionDraftByIdQuery(id), ct));

    [HttpPut("{id:guid}/review")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(PurchaseExtractionDraftDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<PurchaseExtractionDraftDto>> ReviewDraft(
        Guid id,
        [FromBody] ReviewPurchaseExtractionDraftBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new ReviewPurchaseExtractionDraftCommand(id, body.ExpectedRowVersion, body.Reviewed)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("{id:guid}/confirm")]
    [ProducesResponseType(typeof(ConfirmPurchaseExtractionDraftResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<ConfirmPurchaseExtractionDraftResult>> ConfirmAndPost(
        Guid id,
        [FromBody] ConfirmPurchaseExtractionDraftBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new ConfirmPurchaseExtractionDraftCommand(
                id,
                body.HumanConfirmed,
                body.ExpectedRowVersion,
                body.ConfirmedLineCount,
                body.ConfirmedTotalAmount,
                body.DuplicateOverrideReason)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("{id:guid}/reject")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(PurchaseExtractionDraftDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<PurchaseExtractionDraftDto>> RejectDraft(
        Guid id,
        [FromBody] RejectPurchaseExtractionDraftBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new RejectPurchaseExtractionDraftCommand(id, body.Reason, body.ExpectedRowVersion)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }
}

public sealed record ReviewPurchaseExtractionDraftBody(
    uint ExpectedRowVersion,
    ReviewedInvoicePayload Reviewed);

public sealed record ConfirmPurchaseExtractionDraftBody(
    bool HumanConfirmed,
    uint ExpectedRowVersion,
    int ConfirmedLineCount,
    decimal ConfirmedTotalAmount,
    string? DuplicateOverrideReason = null);

public sealed record RejectPurchaseExtractionDraftBody(
    string Reason,
    uint? ExpectedRowVersion = null);
