using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Api.Middleware;
using Muhaasib.Api.OpenApi;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.OpeningBalances;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.OpeningBalances;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/opening-balances")]
public class OpeningBalancesController : ControllerBase
{
    private readonly IMediator _mediator;

    public OpeningBalancesController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet("status")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(OpeningBalanceStatusDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OpeningBalanceStatusDto>> GetStatus(CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetOpeningBalanceStatusQuery(), ct));

    [HttpPut("session")]
    [AllowNullBranchContext]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(OpeningBalanceSessionDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OpeningBalanceSessionDto>> ConfigureSession(
        [FromBody] ConfigureOpeningBalanceSessionRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new ConfigureOpeningBalanceSessionCommand(
            body.AsOfDate,
            body.ControlTotals)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpGet("templates/workbook")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    public IActionResult DownloadCombinedWorkbookTemplate()
    {
        var (content, contentType, fileName) = OpeningBalanceTemplates.BuildCombinedWorkbookTemplate();
        return File(content, contentType, fileName);
    }

    [HttpGet("templates/{category}")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    public IActionResult DownloadCategoryTemplate(
        string category,
        [FromQuery] string format = "csv")
    {
        var (content, contentType, fileName) = OpeningBalanceTemplates.BuildCategoryTemplate(category, format);
        return File(content, contentType, fileName);
    }

    [HttpPost("batches/manual")]
    [AllowNullBranchContext]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(OpeningBalanceBatchDetailDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<OpeningBalanceBatchDetailDto>> StageManualBatch(
        [FromBody] StageManualOpeningBalanceRequest body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new StageOpeningBalanceImportCommand(
            body.Category,
            OpeningBalanceSourceFormat.Manual,
            body.AsOfDate,
            FileName: null,
            FileBytes: null,
            ManualRows: body.Rows)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetBatchById), new { batchId = result.Summary.Id }, result);
    }

    [HttpPost("batches/import")]
    [AllowNullBranchContext]
    [Consumes("multipart/form-data")]
    [RequiredIdempotencyKeyHeader]
    [RequestSizeLimit(OpeningBalanceLimits.MaxFileSizeBytes + 1024 * 1024)]
    [ProducesResponseType(typeof(OpeningBalanceBatchDetailDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<OpeningBalanceBatchDetailDto>> StageFileImport(
        [FromForm] string category,
        IFormFile file,
        [FromForm] DateOnly? asOfDate,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            throw new DomainValidationException("opening_balance_file_empty", "An uploaded CSV or .xlsx file is required.");
        if (file.Length > OpeningBalanceLimits.MaxFileSizeBytes)
            throw new DomainValidationException("opening_balance_file_too_large", $"File size exceeds {OpeningBalanceLimits.MaxFileSizeBytes / (1024 * 1024)} MB limit.");

        var ext = Path.GetExtension(file.FileName ?? string.Empty).ToLowerInvariant();
        var sourceFormat = ext switch
        {
            ".csv" => OpeningBalanceSourceFormat.Csv,
            ".xlsx" => OpeningBalanceSourceFormat.Xlsx,
            _ => throw new DomainValidationException("invalid_opening_balance_format", "Only .csv and .xlsx files are supported.")
        };

        byte[] bytes;
        await using (var ms = new MemoryStream((int)Math.Min(file.Length, OpeningBalanceLimits.MaxFileSizeBytes)))
        {
            await file.CopyToAsync(ms, ct);
            bytes = ms.ToArray();
        }

        var result = await _mediator.Send(new StageOpeningBalanceImportCommand(
            category,
            sourceFormat,
            asOfDate,
            file.FileName,
            bytes,
            ManualRows: null)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return CreatedAtAction(nameof(GetBatchById), new { batchId = result.Summary.Id }, result);
    }

    [HttpGet("batches")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(IReadOnlyList<OpeningBalanceBatchSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<OpeningBalanceBatchSummaryDto>>> GetBatches(
        [FromQuery] string? category = null,
        [FromQuery] string? status = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetOpeningBalanceBatchesQuery(category, status), ct));

    [HttpGet("batches/{batchId:guid}")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(OpeningBalanceBatchDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OpeningBalanceBatchDetailDto>> GetBatchById(
        Guid batchId,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetOpeningBalanceBatchByIdQuery(batchId), ct));

    [HttpPost("batches/{batchId:guid}/commit")]
    [AllowNullBranchContext]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(OpeningBalanceBatchDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OpeningBalanceBatchDetailDto>> CommitBatch(
        Guid batchId,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new CommitOpeningBalanceBatchCommand(batchId)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("batches/{batchId:guid}/discard")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(OpeningBalanceBatchSummaryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OpeningBalanceBatchSummaryDto>> DiscardBatch(
        Guid batchId,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new DiscardOpeningBalanceBatchCommand(batchId), ct));

    [HttpGet("reconciliation")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(OpeningBalanceReconciliationReportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OpeningBalanceReconciliationReportDto>> GetReconciliation(CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetOpeningBalanceReconciliationQuery(), ct));

    [HttpGet("journal")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(IReadOnlyList<OpeningBalanceJournalEntryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<OpeningBalanceJournalEntryDto>>> GetJournal(
        [FromQuery] string? category = null,
        [FromQuery] Guid? batchId = null,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new GetOpeningBalanceJournalQuery(category, batchId), ct));

    [HttpPost("sign-off")]
    [AllowNullBranchContext]
    [RequiredIdempotencyKeyHeader]
    [ProducesResponseType(typeof(OpeningBalanceReconciliationReportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OpeningBalanceReconciliationReportDto>> SignOff(
        [FromBody] SignOffOpeningBalanceRequest? body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct = default)
    {
        var result = await _mediator.Send(new SignOffOpeningBalanceCommand(body?.Notes)
        {
            IdempotencyKey = idempotencyKey
        }, ct);

        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    public record ConfigureOpeningBalanceSessionRequest(
        DateOnly AsOfDate,
        IReadOnlyList<OpeningBalanceCategoryControlTotalInput> ControlTotals);

    public record StageManualOpeningBalanceRequest(
        string Category,
        DateOnly? AsOfDate,
        IReadOnlyList<Dictionary<string, string>> Rows);

    public record SignOffOpeningBalanceRequest(string? Notes = null);
}
