using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Muhaasib.Application.Platform.Backups;
using Muhaasib.Domain.Platform;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.Infrastructure.Jobs;

/// <summary>
/// Periodic Hangfire restore-drill job (§19) that verifies each active tenant's latest encrypted
/// backup artifact (checksums, decryption, schema/migration compatibility, and snapshot invariants).
/// </summary>
public sealed class RestoreDrillJob
{
    private readonly MuhaasibDbContext _db;
    private readonly IBackupArtifactService _backupService;
    private readonly ILogger<RestoreDrillJob> _logger;

    public RestoreDrillJob(
        MuhaasibDbContext db,
        IBackupArtifactService backupService,
        ILogger<RestoreDrillJob> logger)
    {
        _db = db;
        _backupService = backupService;
        _logger = logger;
    }

    public async Task RunAsync(string? correlationId, CancellationToken ct)
    {
        var effectiveCorrelationId = string.IsNullOrWhiteSpace(correlationId)
            ? Guid.NewGuid().ToString("D")
            : correlationId;
        using (Serilog.Context.LogContext.PushProperty("CorrelationId", effectiveCorrelationId))
        {
            var tenantIds = await _db.Tenants.IgnoreQueryFilters()
                .AsNoTracking()
                .Where(t => t.IsActive)
                .Select(t => t.Id)
                .ToListAsync(ct);

            foreach (var tenantId in tenantIds)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var result = await _backupService.VerifyLatestBackupAsync(
                        tenantId,
                        backupRecordId: null,
                        correlationId: correlationId,
                        ct: ct);

                    ct.ThrowIfCancellationRequested();
                    if (result.Status == BackupVerificationStatus.Failed)
                    {
                        _logger.LogError(
                            "Weekly restore drill FAILED for tenant {TenantId} backup {BackupId}: {Summary}",
                            tenantId, result.BackupRecordId, result.Summary);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Weekly restore drill skipped/errored for tenant {TenantId}. Continuing with remaining tenants.", tenantId);
                }
            }
        }
    }
}
