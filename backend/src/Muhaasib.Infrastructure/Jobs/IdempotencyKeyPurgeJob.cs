using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Muhaasib.Application.Abstractions;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.Infrastructure.Jobs;

public class IdempotencyKeyPurgeJob
{
    public const int DefaultRetentionDays = 90;

    private readonly MuhaasibDbContext _db;
    private readonly ITenantJobRunner _jobRunner;
    private readonly IBusinessClock _clock;
    private readonly ILogger<IdempotencyKeyPurgeJob> _logger;
    private readonly int _retentionDays;

    public IdempotencyKeyPurgeJob(
        MuhaasibDbContext db,
        ITenantJobRunner jobRunner,
        IBusinessClock clock,
        ILogger<IdempotencyKeyPurgeJob> logger,
        IConfiguration? configuration = null)
    {
        _db = db;
        _jobRunner = jobRunner;
        _clock = clock;
        _logger = logger;
        var configured = configuration?.GetValue<int?>("Idempotency:RetentionDays");
        _retentionDays = configured is > 0 ? configured.Value : DefaultRetentionDays;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var tenants = await _db.Tenants.IgnoreQueryFilters().AsNoTracking().Where(t => t.IsActive).Select(t => t.Id).ToListAsync(ct);
        var cutoff = _clock.UtcNow.AddDays(-_retentionDays);

        foreach (var tenantId in tenants)
        {
            try
            {
                await _jobRunner.RunAsync(tenantId, async (sp, token) =>
                {
                    var scopedDb = sp.GetRequiredService<MuhaasibDbContext>();
                    await scopedDb.Database.ExecuteSqlInterpolatedAsync(
                        $"DELETE FROM idempotency_keys WHERE tenant_id = {tenantId} AND created_at < {cutoff} AND request_hash <> '__ABORTED__'", token);
                }, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to purge old idempotency keys for tenant {TenantId}", tenantId);
            }
        }
    }
}
