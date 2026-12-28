using Hangfire;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform.Reconciliation;
using Muhaasib.Infrastructure.Jobs;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.BackupImport;
using Muhaasib.Application.Platform.Backups;
using Microsoft.AspNetCore.Authorization;
using Muhaasib.Application.Platform.LogoUpload;
namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/tenant")]
public class PlatformController : ControllerBase
{
    private readonly IMediator _mediator;

    public PlatformController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpPost("export")]
    public async Task<ActionResult<TenantBackupDto>> Export(CancellationToken ct)
    {
        var result = await _mediator.Send(new ExportTenantDataCommand(), ct);
        return Ok(result);
    }

    [HttpPost("import")]
    public async Task<IActionResult> Import(
        [FromBody] TenantBackupDto backup,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var correlationId = HttpContext.RequestServices.GetService<ICorrelationContextAccessor>()?.CorrelationId
                ?? HttpContext.TraceIdentifier;
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "POST /api/tenant/import requires an Idempotency-Key header.",
                Type = "https://muhaasib.io/errors/idempotency_key_required"
            };
            problem.Extensions["code"] = "idempotency_key_required";
            problem.Extensions["correlationId"] = correlationId;
            return new ObjectResult(problem)
            {
                StatusCode = StatusCodes.Status400BadRequest,
                ContentTypes = { "application/problem+json" }
            };
        }

        var command = new ImportTenantDataCommand(backup)
        {
            IdempotencyKey = idempotencyKey
        };

        var result = await _mediator.Send(command, ct);

        if (replayFlag.Replayed)
        {
            Response.Headers["Idempotency-Replayed"] = "true";
        }

        if (!result.Success)
        {
            return BadRequest(result);
        }

        return Ok(result);
    }

    [HttpPost("/api/platform/reconciliation/run-now")]
    public async Task<IActionResult> RunReconciliationNow(
        [FromServices] ICorrelationContextAccessor correlation,
        [FromServices] IBackgroundJobClient backgroundJobs,
        CancellationToken ct)
    {
        await _mediator.Send(new TriggerReconciliationCommand(), ct);
        var jobId = backgroundJobs.Enqueue<ReconciliationJob>(
            job => job.RunAsync(correlation.CorrelationId, CancellationToken.None));
        return Ok(new { jobId, correlationId = correlation.CorrelationId });
    }

    [HttpGet("/api/platform/backups/status")]
    [ProducesResponseType(typeof(BackupStatusSummaryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<BackupStatusSummaryDto>> GetBackupStatus(CancellationToken ct)
        => Ok(await _mediator.Send(new GetBackupStatusQuery(), ct));

    [HttpGet("/api/platform/backups")]
    [ProducesResponseType(typeof(IReadOnlyList<BackupRecordDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<BackupRecordDto>>> ListBackups(
        [FromQuery] string? cadence = null,
        [FromQuery] string? status = null,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new ListBackupsQuery(cadence, status, limit), ct));

    [HttpGet("/api/platform/backups/{id:guid}/download")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> DownloadBackup(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new DownloadBackupQuery(id), ct);
        Response.Headers["X-Backup-Plaintext-Sha256"] = result.PlaintextSha256;
        Response.Headers["X-Backup-Ciphertext-Sha256"] = result.CiphertextSha256;
        Response.Headers["X-Backup-Schema-Version"] = result.SchemaVersion;
        Response.Headers["X-Backup-Db-Migration"] = result.DbMigrationVersion;
        Response.Headers["X-Backup-Key-Version"] = result.EncryptionKeyVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Response.Headers["X-Backup-Has-Recovery-Key"] = result.HasRecoveryWrapping ? "true" : "false";
        return File(result.Content, result.ContentType, result.FileName);
    }

    [HttpPost("/api/platform/backups/run-now")]
    [ProducesResponseType(typeof(BackupRecordDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<BackupRecordDto>> RunBackupNow(
        [FromBody] RunBackupNowBody? body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new RunBackupNowCommand(body?.Cadence ?? Muhaasib.Domain.Platform.BackupCadence.Manual)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("/api/platform/backups/drill/run-now")]
    [ProducesResponseType(typeof(BackupDrillResultDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<BackupDrillResultDto>> RunRestoreDrillNow(
        [FromBody] RunRestoreDrillBody? body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new TriggerRestoreDrillCommand(body?.BackupRecordId)
            {
                IdempotencyKey = idempotencyKey
            },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpGet("/api/platform/backups/alerts")]
    [ProducesResponseType(typeof(IReadOnlyList<BackupAlertDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<BackupAlertDto>>> ListBackupAlerts(
        [FromQuery] bool unacknowledgedOnly = false,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
        => Ok(await _mediator.Send(new ListBackupAlertsQuery(unacknowledgedOnly, limit), ct));

    [HttpPost("/api/platform/backups/alerts/{id:guid}/acknowledge")]
    [ProducesResponseType(typeof(BackupAlertDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<BackupAlertDto>> AcknowledgeBackupAlert(
        Guid id,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromServices] IdempotencyReplayFlag replayFlag,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new AcknowledgeBackupAlertCommand(id) { IdempotencyKey = idempotencyKey },
            ct);
        this.ApplyIdempotentReplayHeader(replayFlag);
        return Ok(result);
    }

    [HttpPost("/api/tenants/me/logo")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(2 * 1024 * 1024 + 65536)]
    public async Task<IActionResult> UploadLogo(IFormFile? file, CancellationToken ct)
    {
        const long maxLogoBytes = 2 * 1024 * 1024;
        if (file == null || file.Length == 0)
        {
            return BadRequest(new { code = "file_required", message = "A logo file is required." });
        }
        if (file.Length > maxLogoBytes)
        {
            return UnprocessableEntity(new { code = "logo_too_large", message = "Logo must be 2MB or smaller." });
        }

        await using var stream = file.OpenReadStream();
        using var memoryStream = new MemoryStream((int)Math.Min(file.Length, maxLogoBytes));
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            total += read;
            if (total > maxLogoBytes)
            {
                return UnprocessableEntity(new { code = "logo_too_large", message = "Logo must be 2MB or smaller." });
            }
            memoryStream.Write(buffer, 0, read);
        }

        var fileBytes = memoryStream.ToArray();

        var result = await _mediator.Send(new UploadLogoCommand(fileBytes, file.ContentType), ct);
        return Ok(result);
    }

    [HttpGet("logo")]
    [HttpGet("logo.png")]
    [AllowAnonymous]
    [ResponseCache(Duration = 3600, VaryByHeader = "Host", VaryByQueryKeys = ["size", "tenantId"])]
    public async Task<IActionResult> GetLogo(
        [FromQuery] int size = 512,
        [FromQuery] Guid? tenantId = null,
        [FromServices] ITenantResolver resolver = null!,
        CancellationToken ct = default)
    {
        if (size != 192 && size != 512 && size != 1024)
        {
            return BadRequest(new { code = "invalid_size", message = "Size must be 192, 512, or 1024." });
        }

        TenantPublicProfile? tenant = null;
        if (tenantId.HasValue && tenantId.Value != Guid.Empty)
        {
            tenant = await resolver.ResolveByIdAsync(tenantId.Value, ct);
        }
        else
        {
            if (Request.Host.HasValue)
            {
                tenant = await resolver.ResolveFromHostAsync(Request.Host.Value, ct);
            }

            tenant ??= await resolver.ResolveActiveBusinessAsync(ct);
        }

        if (tenant is null || !tenant.IsActive)
        {
            return NotFound();
        }

        var result = await _mediator.Send(new GetTenantLogoQuery(size, tenant.TenantId), ct);
        Response.Headers.CacheControl = "public, max-age=3600";
        Response.Headers.ETag = result.ETag;
        return File(result.Bytes, result.ContentType);
    }
}

public sealed record RunBackupNowBody(string? Cadence = null);

public sealed record RunRestoreDrillBody(Guid? BackupRecordId = null);
