using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Platform.Backups;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Infrastructure.Platform;

/// <summary>
/// Best-effort webhook notifier for backup and restore-drill failures (§19).
/// Scrubs all messages via <see cref="LogRedactor"/> and isolates HTTP faults so alerting never masks root failures.
/// </summary>
public sealed class WebhookBackupFailureNotifier : IBackupFailureNotifier
{
    private static readonly HttpClient SharedHttpClient = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly BackupOptions _options;
    private readonly ILogger<WebhookBackupFailureNotifier> _logger;

    public WebhookBackupFailureNotifier(
        IOptions<BackupOptions>? options,
        ILogger<WebhookBackupFailureNotifier> logger)
    {
        _options = options?.Value ?? new BackupOptions();
        _logger = logger;
    }

    public async Task NotifyFailureAsync(
        Guid tenantId,
        string alertType,
        string severity,
        string message,
        string? correlationId,
        DateTimeOffset occurredAt,
        CancellationToken ct = default)
    {
        var scrubbedMessage = LogRedactor.RedactText(message);
        _logger.LogError(
            "Backup alert [{Severity}] {AlertType} for tenant {TenantId} (correlation={CorrelationId}): {Message}",
            severity,
            alertType,
            tenantId,
            correlationId,
            scrubbedMessage);

        var webhookUrl = _options.FailureAlertWebhookUrl;
        if (string.IsNullOrWhiteSpace(webhookUrl))
            return;

        if (!Uri.TryCreate(webhookUrl.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            _logger.LogWarning("Backups:FailureAlertWebhookUrl is invalid and was ignored.");
            return;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_options.WebhookTimeoutSeconds, 2, 60)));

            var payload = JsonSerializer.Serialize(new
            {
                tenantId,
                alertType,
                severity,
                message = scrubbedMessage,
                correlationId,
                occurredAt
            });

            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await SharedHttpClient.PostAsync(uri, content, timeoutCts.Token);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Backup failure webhook returned HTTP {StatusCode} for tenant {TenantId}.",
                    (int)response.StatusCode,
                    tenantId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to deliver backup failure webhook for tenant {TenantId}.", tenantId);
        }
    }
}
