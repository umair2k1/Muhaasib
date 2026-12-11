using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Infrastructure.Platform;

public class ObjectStorageBucketInitializer : IHostedService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<ObjectStorageBucketInitializer> _logger;

    public ObjectStorageBucketInitializer(
        IServiceProvider serviceProvider,
        ILogger<ObjectStorageBucketInitializer> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            using var scope = _serviceProvider.CreateScope();
            var storage = scope.ServiceProvider.GetRequiredService<IObjectStorageService>();
            await storage.EnsureBucketsAsync(cts.Token);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not ensure object storage buckets on startup. MinIO may not be available.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
