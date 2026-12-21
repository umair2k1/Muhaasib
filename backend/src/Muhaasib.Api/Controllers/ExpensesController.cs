using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Documents;
using Muhaasib.Application.Documents.GetDocumentAttachments;
using Muhaasib.Application.Documents.UploadDocumentAttachment;
using Muhaasib.Application.FinanceOps.Expenses.CreateExpense;
using Muhaasib.Application.FinanceOps.Expenses.GetExpenses;
using Muhaasib.Application.FinanceOps.Expenses.GetMonthlyTotal;
using Muhaasib.Domain.Documents;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/expenses")]
public class ExpensesController : ControllerBase
{
    private readonly IMediator _mediator;

    public ExpensesController(IMediator mediator) => _mediator = mediator;

    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] CreateExpenseCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var id = await _mediator.Send(command with { IdempotencyKey = idempotencyKey }, ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(new { id });
    }

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? category,
        [FromQuery] Guid? branchId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetExpensesQuery(from, to, category, branchId, page, pageSize), ct);
        return Ok(result);
    }

    [HttpGet("monthly-total")]
    public async Task<IActionResult> GetMonthlyTotal(
        [FromQuery] int? year,
        [FromQuery] int? month,
        [FromQuery] Guid? branchId,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new GetMonthlyTotalQuery(year, month, branchId), ct);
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
            new UploadDocumentAttachmentCommand(DocumentOwnerType.Expense, id, bytes, sha256, fileName, contentType)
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
        => Ok(await _mediator.Send(new GetDocumentAttachmentsQuery(DocumentOwnerType.Expense, id, includeRemoved), ct));
}
