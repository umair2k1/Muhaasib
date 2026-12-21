using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Muhaasib.Api.Middleware;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Documents;
using Muhaasib.Application.Documents.DownloadDocumentAttachment;
using Muhaasib.Application.Documents.GetDocumentAttachments;
using Muhaasib.Application.Documents.RemoveDocumentAttachment;
using Muhaasib.Application.Documents.ReplaceDocumentAttachment;
using Muhaasib.Application.Documents.VerifyDocumentArchiveIntegrity;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/documents")]
public class DocumentsController : ControllerBase
{
    private readonly IMediator _mediator;

    public DocumentsController(IMediator mediator) => _mediator = mediator;

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(DocumentAttachmentDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DocumentAttachmentDto>> GetById(Guid id, CancellationToken ct)
        => Ok(await _mediator.Send(new GetDocumentAttachmentByIdQuery(id), ct));

    [HttpGet("{id:guid}/content")]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new DownloadDocumentAttachmentQuery(id), ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["X-Content-SHA256"] = result.Metadata.PlaintextSha256;
        return File(result.Content, result.Metadata.ContentType, result.Metadata.OriginalFileName);
    }

    public sealed record RemoveAttachmentBody(string Reason);

    [HttpPost("{id:guid}/remove")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(DocumentAttachmentDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DocumentAttachmentDto>> Remove(
        Guid id,
        [FromBody] RemoveAttachmentBody body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new RemoveDocumentAttachmentCommand(id, body.Reason) { IdempotencyKey = idempotencyKey },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("{id:guid}/replace")]
    [AllowNullBranchContext]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(DocumentAttachmentDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DocumentAttachmentDto>> Replace(
        Guid id,
        IFormFile? file,
        [FromForm] string reason,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        [FromServices] IOptions<ObjectStorageOptions> options,
        CancellationToken ct)
    {
        var (bytes, sha256, fileName, contentType) = await ReadUploadAsync(file, options.Value.MaxAttachmentSizeBytes, ct);
        var result = await _mediator.Send(
            new ReplaceDocumentAttachmentCommand(id, bytes, sha256, fileName, contentType, reason)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("verify-integrity")]
    [AllowNullBranchContext]
    [ProducesResponseType(typeof(DocumentArchiveVerificationResult), StatusCodes.Status200OK)]
    public async Task<ActionResult<DocumentArchiveVerificationResult>> VerifyIntegrity(
        [FromQuery] bool includeRemoved = false,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new VerifyDocumentArchiveIntegrityQuery(includeRemoved), ct));

    internal static async Task<(byte[] Bytes, string Sha256, string FileName, string ContentType)> ReadUploadAsync(
        IFormFile? file,
        long configuredMaxBytes,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            throw new DomainValidationException("attachment_empty", "Attachment file cannot be empty.");

        var maxBytes = configuredMaxBytes > 0 ? configuredMaxBytes : DocumentFileValidator.DefaultMaxSizeBytes;
        if (file.Length > maxBytes)
        {
            var maxMb = Math.Round(maxBytes / (1024d * 1024d), 2);
            throw new DomainValidationException("attachment_too_large", $"Attachment exceeds maximum allowed size of {maxMb} MB.");
        }

        await using var stream = file.OpenReadStream();
        using var ms = new MemoryStream((int)Math.Min(file.Length, maxBytes));
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                var maxMb = Math.Round(maxBytes / (1024d * 1024d), 2);
                throw new DomainValidationException("attachment_too_large", $"Attachment exceeds maximum allowed size of {maxMb} MB.");
            }
            ms.Write(buffer, 0, read);
        }

        var bytes = ms.ToArray();
        var sha256 = DocumentFileValidator.ComputeSha256Hex(bytes);
        return (bytes, sha256, file.FileName ?? string.Empty, file.ContentType ?? string.Empty);
    }
}
