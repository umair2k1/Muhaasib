using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Muhaasib.Application.Platform.Backups;
using Muhaasib.Domain.Platform;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.Infrastructure.Jobs;

/// <summary>
/// Hangfire recurring job producing daily and weekly encrypted full-business backups for every active tenant (§19).
/// </summary>
public sealed class ScheduledBackupJob
{
    private readonly MuhaasibDbContext _db;
    private readonly IBackupArtifactService _backupService;
    private readonly ILogger<ScheduledBackupJob> _logger;

    public ScheduledBackupJob(
        MuhaasibDbContext db,
        IBackupArtifactService backupService,
        ILogger<ScheduledBackupJob> logger)
    {
        _db = db;
        _backupService = backupService;
        _logger = logger;
    }

    public Task RunDailyAsync(string? correlationId, CancellationToken ct)
        => RunForAllTenantsAsync(BackupCadence.Daily, correlationId, ct);

    public Task RunWeeklyAsync(string? correlationId, CancellationToken ct)
        => RunForAllTenantsAsync(BackupCadence.Weekly, correlationId, ct);

    private async Task RunForAllTenantsAsync(string cadence, string? correlationId, CancellationToken ct)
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
                    await _backupService.CreateEncryptedBackupAsync(
                        tenantId,
                        cadence,
                        triggeredByUserId: null,
                        triggeredByDeviceId: null,
                        correlationId: correlationId,
                        ct: ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // Failure record + BackupAlert + webhook notification were already emitted by BackupArtifactService.
                    _logger.LogError(ex, "{Cadence} encrypted backup failed for tenant {TenantId}. Continuing with remaining tenants.", cadence, tenantId);
                }
            }
        }
    }
}
