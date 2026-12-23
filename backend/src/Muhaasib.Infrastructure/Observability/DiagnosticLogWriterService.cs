using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Muhaasib.Domain.Platform;
using Npgsql;
using NpgsqlTypes;

namespace Muhaasib.Infrastructure.Observability;

/// <summary>
/// Drains queued structured diagnostic logs into PostgreSQL in isolated per-tenant RLS transactions.
/// Failures are swallowed quietly so logging infrastructure issues never affect business execution (Invariant 17).
/// </summary>
public sealed class DiagnosticLogWriterService : BackgroundService
{
    private const int MaxBatchSize = 100;

    private const string InsertSql = """
        INSERT INTO public.diagnostic_log_entries (
            id, tenant_id, occurred_at, severity, correlation_id, operation_id,
            user_id, device_id, app_version, backend_version, module, action,
            endpoint, method, status_code, error_code, sync_state, retry_count,
            message, exception, stack_trace, properties
        ) VALUES (
            @id, @tenant_id, @occurred_at, @severity, @correlation_id, @operation_id,
            @user_id, @device_id, @app_version, @backend_version, @module, @action,
            @endpoint, @method, @status_code, @error_code, @sync_state, @retry_count,
            @message, @exception, @stack_trace, @properties
        )
        ON CONFLICT (id) DO NOTHING;
        """;

    private readonly DiagnosticLogQueue _queue;
    private readonly string? _connectionString;
    private readonly SemaphoreSlim _persistLock = new(1, 1);

    public DiagnosticLogWriterService(DiagnosticLogQueue queue, IConfiguration configuration)
    {
        _queue = queue;
        _connectionString = configuration.GetConnectionString("Default");
        _queue.RegisterFlushHandler(FlushPendingAsync);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var reader = _queue.Reader;

        try
        {
            while (await reader.WaitToReadAsync(stoppingToken))
            {
                await FlushPendingAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown drain.
            await FlushPendingAsync(CancellationToken.None);
        }
        catch
        {
            // Invariant 17: background diagnostic writer must never crash the host.
        }
    }

    private async Task FlushPendingAsync(CancellationToken ct)
    {
        await _persistLock.WaitAsync(ct);

        try
        {
            var reader = _queue.Reader;
            var batch = new List<DiagnosticLogEntry>(MaxBatchSize);

            while (reader.TryRead(out var entry))
            {
                batch.Add(entry);
                if (batch.Count >= MaxBatchSize)
                {
                    await PersistBatchSafelyAsync(batch, ct);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await PersistBatchSafelyAsync(batch, ct);
            }
        }
        finally
        {
            _persistLock.Release();
        }
    }

    private async Task PersistBatchSafelyAsync(List<DiagnosticLogEntry> batch, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
            return;

        try
        {
            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync(ct);

            foreach (var group in batch.GroupBy(e => e.TenantId))
            {
                try
                {
                    await using var tx = await conn.BeginTransactionAsync(ct);
                    await using (var setTenant = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant_id, true);", conn, tx))
                    {
                        setTenant.Parameters.AddWithValue("tenant_id", group.Key.ToString());
                        await setTenant.ExecuteScalarAsync(ct);
                    }

                    foreach (var entry in group)
                    {
                        await using var cmd = new NpgsqlCommand(InsertSql, conn, tx);
                        cmd.Parameters.AddWithValue("id", entry.Id);
                        cmd.Parameters.AddWithValue("tenant_id", entry.TenantId);
                        cmd.Parameters.AddWithValue("occurred_at", entry.OccurredAt.ToUniversalTime());
                        cmd.Parameters.AddWithValue("severity", entry.Severity);
                        AddNullable(cmd, "correlation_id", entry.CorrelationId);
                        AddNullable(cmd, "operation_id", entry.OperationId);
                        AddNullable(cmd, "user_id", entry.UserId);
                        AddNullable(cmd, "device_id", entry.DeviceId);
                        AddNullable(cmd, "app_version", entry.AppVersion);
                        AddNullable(cmd, "backend_version", entry.BackendVersion);
                        AddNullable(cmd, "module", entry.Module);
                        AddNullable(cmd, "action", entry.Action);
                        AddNullable(cmd, "endpoint", entry.Endpoint);
                        AddNullable(cmd, "method", entry.Method);
                        AddNullable(cmd, "status_code", entry.StatusCode);
                        AddNullable(cmd, "error_code", entry.ErrorCode);
                        AddNullable(cmd, "sync_state", entry.SyncState);
                        AddNullable(cmd, "retry_count", entry.RetryCount);
                        cmd.Parameters.AddWithValue("message", entry.Message);
                        AddNullable(cmd, "exception", entry.Exception);
                        AddNullable(cmd, "stack_trace", entry.StackTrace);

                        var propsParam = cmd.Parameters.Add("properties", NpgsqlDbType.Jsonb);
                        propsParam.Value = entry.PropertiesJson is null ? DBNull.Value : entry.PropertiesJson;

                        await cmd.ExecuteNonQueryAsync(ct);
                    }

                    await tx.CommitAsync(ct);
                }
                catch
                {
                    // Invariant 17: drop failed tenant log batch quietly without affecting other tenants or callers.
                }
            }
        }
        catch
        {
            // Invariant 17: connection or DB failures must degrade quietly.
        }
    }

    private static void AddNullable(NpgsqlCommand cmd, string name, object? value)
    {
        cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
    }
}
