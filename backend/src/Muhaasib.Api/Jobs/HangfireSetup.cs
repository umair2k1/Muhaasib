using Hangfire;
using Hangfire.PostgreSql;
using Muhaasib.Infrastructure.Jobs;

namespace Muhaasib.Api.Jobs;

public static class HangfireSetup
{
    private static readonly object _schemaLock = new();

    public static IServiceCollection AddHangfireConfiguration(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default");
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            services.AddHangfire((_, config) =>
            {
                lock (_schemaLock)
                {
                    config
                        .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                        .UseSimpleAssemblyNameTypeSerializer()
                        .UseRecommendedSerializerSettings()
                        .UsePostgreSqlStorage(options => options.UseNpgsqlConnection(connectionString));
                }
            });
            services.AddHangfireServer();
        }

        services.AddScoped<ReconciliationJob>();
        services.AddScoped<IdempotencyKeyPurgeJob>();
        services.AddScoped<ScheduledBackupJob>();
        services.AddScoped<RestoreDrillJob>();
        return services;
    }

    public static IApplicationBuilder UseHangfireConfiguration(this IApplicationBuilder app)
    {
        try
        {
            RecurringJob.AddOrUpdate<ReconciliationJob>(
                "nightly-reconciliation",
                job => job.RunAsync(Guid.NewGuid().ToString("D"), CancellationToken.None),
                Cron.Daily);

            RecurringJob.AddOrUpdate<IdempotencyKeyPurgeJob>(
                "idempotency-key-purge",
                job => job.RunAsync(CancellationToken.None),
                Cron.Daily);

            RecurringJob.AddOrUpdate<ScheduledBackupJob>(
                "daily-encrypted-backup",
                job => job.RunDailyAsync(Guid.NewGuid().ToString("D"), CancellationToken.None),
                Cron.Daily(2, 0));

            RecurringJob.AddOrUpdate<ScheduledBackupJob>(
                "weekly-encrypted-backup",
                job => job.RunWeeklyAsync(Guid.NewGuid().ToString("D"), CancellationToken.None),
                Cron.Weekly(DayOfWeek.Sunday, 3, 0));

            RecurringJob.AddOrUpdate<RestoreDrillJob>(
                "weekly-restore-drill",
                job => job.RunAsync(Guid.NewGuid().ToString("D"), CancellationToken.None),
                Cron.Weekly(DayOfWeek.Sunday, 4, 0));
        }
        catch
        {
            // Safe fallback if Hangfire storage is not initialized
        }

        return app;
    }
}
