using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Infrastructure.Observability;
using Npgsql;

namespace Muhaasib.Infrastructure.Persistence;

public class IdempotencyStore : IIdempotencyStore
{
    private const string AbortedMarkerHash = "__ABORTED__";
    private const string AbortedMarkerResponseJson = """{"aborted":true}""";
    private readonly MuhaasibDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IOperationContext? _operationContext;

    public IdempotencyStore(MuhaasibDbContext db, IAccessScope scope, IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _operationContext = operationContext;
    }

    public async Task<IdempotencyBegin> BeginAsync(
        string key,
        string scope,
        string requestHash,
        CancellationToken ct,
        string? legacyRequestHash = null,
        Guid? currentBranchId = null,
        string? operationId = null,
        IReadOnlyList<string>? alternateRequestHashes = null)
    {
        var tenantId = _scope.TenantId;
        var userId = _scope.UserId;
        var normalizedOperationId = RequestAttribution.Normalize(operationId ?? key);

        if (scope.StartsWith("sales.payment:", StringComparison.Ordinal) &&
            Guid.TryParse(scope["sales.payment:".Length..], out var paySaleId))
        {
            await AcquireSalePaymentLockAsync(paySaleId, ct);
        }

        var rows = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO idempotency_keys (tenant_id, user_id, key, endpoint, request_hash, operation_id)
            VALUES ({tenantId}, {userId}, {key}, {scope}, {requestHash}, {normalizedOperationId})
            ON CONFLICT (tenant_id, user_id, endpoint, key) DO NOTHING;
        ", ct);

        if (rows > 0)
        {
            return new IdempotencyBegin(IdempotencyOutcome.Started, null);
        }

        var existing = await _db.IdempotencyRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.UserId == userId && r.Endpoint == scope && r.Key == key, ct);

        string? existingRequestHash = existing?.RequestHash;
        string? existingResponseJson = existing?.ResponseBodyJson;

        if (existing is null)
        {
            // Under RepeatableRead, a concurrent winner that committed after our snapshot started is invisible here.
            // Re-check via a fresh short ReadCommitted connection so we replay cleanly instead of returning 409 InProgress.
            var committed = await TryReadCommittedRecordAsync(tenantId, userId, scope, key, ct);
            if (committed is null)
            {
                return new IdempotencyBegin(IdempotencyOutcome.InProgress, null);
            }
            existingRequestHash = committed.RequestHash;
            existingResponseJson = committed.ResponseBodyJson;
        }

        var matchesAlternate = alternateRequestHashes is not null
            && alternateRequestHashes.Any(h => string.Equals(existingRequestHash, h, StringComparison.Ordinal));

        if (!string.Equals(existingRequestHash, requestHash, StringComparison.Ordinal) && !matchesAlternate)
        {
            if (legacyRequestHash is null
                || !string.Equals(existingRequestHash, legacyRequestHash, StringComparison.Ordinal))
            {
                return new IdempotencyBegin(IdempotencyOutcome.Mismatch, null);
            }

            if (existingResponseJson == null)
            {
                return IsPreUpgradeLegacyScope(scope)
                    ? new IdempotencyBegin(IdempotencyOutcome.InProgress, null)
                    : new IdempotencyBegin(IdempotencyOutcome.Mismatch, null);
            }

            if (!await LegacyRecordMatchesBranchAsync(tenantId, scope, existingResponseJson, currentBranchId, ct))
            {
                return new IdempotencyBegin(IdempotencyOutcome.Mismatch, null);
            }
        }

        if (existingResponseJson == null)
        {
            return new IdempotencyBegin(IdempotencyOutcome.InProgress, null);
        }

        return new IdempotencyBegin(IdempotencyOutcome.Replay, existingResponseJson);
    }

    private static bool IsPreUpgradeLegacyScope(string scope) =>
        scope == "tenant.import"
        || scope == "pos.checkout"
        || scope.StartsWith("pos.estimate.convert:", StringComparison.Ordinal)
        || scope.StartsWith("sales.payment:", StringComparison.Ordinal);

    private async Task<bool> LegacyRecordMatchesBranchAsync(
        Guid tenantId,
        string scope,
        string responseBodyJson,
        Guid? currentBranchId,
        CancellationToken ct)
    {
        if (scope == "tenant.import")
        {
            return true;
        }

        Guid? saleId = null;
        if (scope.StartsWith("sales.payment:", StringComparison.Ordinal))
        {
            if (Guid.TryParse(scope["sales.payment:".Length..], out var parsed))
                saleId = parsed;
        }
        else if (scope == "pos.checkout")
        {
            saleId = TryReadGuidProperty(responseBodyJson, "saleId");
        }
        else if (scope.StartsWith("pos.estimate.convert:", StringComparison.Ordinal))
        {
            saleId = TryReadGuidProperty(responseBodyJson, "newSaleId")
                ?? TryReadGuidProperty(responseBodyJson, "saleId");
        }
        else
        {
            return false;
        }

        if (saleId is null || saleId == Guid.Empty)
            return false;

        var originalBranchId = await _db.Sales.IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.Id == saleId.Value)
            .Select(s => (Guid?)s.BranchId)
            .FirstOrDefaultAsync(ct);

        return originalBranchId is Guid b
            && (currentBranchId is null || b == currentBranchId.Value);
    }

    private static Guid? TryReadGuidProperty(string responseBodyJson, string propertyName)
    {
        try
        {
            using var doc = JsonDocument.Parse(responseBodyJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return null;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.String
                    && Guid.TryParse(prop.Value.GetString(), out var id))
                {
                    return id;
                }
            }
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public async Task CompleteAsync(string key, string scope, string responseJson, CancellationToken ct)
    {
        var tenantId = _scope.TenantId;
        var userId = _scope.UserId;
        string? effectRef = null;
        if (_operationContext is OperationContext opCtx && opCtx.RecordedMovements.Count > 0)
        {
            var ids = opCtx.RecordedMovements
                .Where(m => m.Id > 0)
                .Select(m => m.Id)
                .Distinct()
                .OrderBy(id => id)
                .ToArray();
            opCtx.RecordedMovements.Clear();
            if (ids.Length > 0)
            {
                effectRef = "mv:" + string.Join(",", ids);
            }
        }

        await _db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE idempotency_keys
            SET response_status = 200, response_body = {responseJson}::jsonb, effect_ref = {effectRef}
            WHERE tenant_id = {tenantId} AND user_id = {userId} AND endpoint = {scope} AND key = {key};
        ", ct);
    }

    public async Task AcquireSalePaymentLockAsync(Guid saleId, CancellationToken ct)
    {
        var lockKey = ComputeSalePaymentLockKey(_scope.TenantId, saleId);
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);
    }

    private static long ComputeSalePaymentLockKey(Guid tenantId, Guid saleId)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"sales.payment:{tenantId:D}:{saleId:D}"));
        return BitConverter.ToInt64(bytes, 0);
    }

    public async Task<PaymentReconcileFenceResult> ReconcileOrAbortPaymentAsync(
        Guid saleId,
        string key,
        CancellationToken ct,
        string? operationId = null)
    {
        var tenantId = _scope.TenantId;
        var userId = _scope.UserId;
        var scope = $"sales.payment:{saleId}";
        var normalizedOperationId = RequestAttribution.Normalize(operationId ?? key);

        var rows = await _db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO idempotency_keys (tenant_id, user_id, key, endpoint, request_hash, response_status, response_body, operation_id)
            VALUES ({tenantId}, {userId}, {key}, {scope}, {AbortedMarkerHash}, 409, {AbortedMarkerResponseJson}::jsonb, {normalizedOperationId})
            ON CONFLICT (tenant_id, user_id, endpoint, key) DO NOTHING;
        ", ct);

        if (rows > 0)
        {
            return new PaymentReconcileFenceResult(PaymentReconcileFenceOutcome.AbortedNotRecorded, null);
        }

        var existing = await _db.IdempotencyRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.UserId == userId && r.Endpoint == scope && r.Key == key, ct);

        string? existingRequestHash = existing?.RequestHash;
        string? existingResponseJson = existing?.ResponseBodyJson;
        string? existingOperationId = existing?.OperationId;

        if (existing is null)
        {
            var committed = await TryReadCommittedRecordAsync(tenantId, userId, scope, key, ct);
            if (committed is null)
            {
                return new PaymentReconcileFenceResult(PaymentReconcileFenceOutcome.InProgress, null);
            }
            existingRequestHash = committed.RequestHash;
            existingResponseJson = committed.ResponseBodyJson;
            existingOperationId = committed.OperationId;
        }

        if (string.Equals(existingRequestHash, AbortedMarkerHash, StringComparison.Ordinal))
        {
            return new PaymentReconcileFenceResult(PaymentReconcileFenceOutcome.AbortedNotRecorded, null, existingOperationId);
        }

        if (existingResponseJson is null)
        {
            return new PaymentReconcileFenceResult(PaymentReconcileFenceOutcome.InProgress, null, existingOperationId);
        }

        return new PaymentReconcileFenceResult(PaymentReconcileFenceOutcome.AlreadyCommitted, existingResponseJson, existingOperationId);
    }

    private sealed record ReadCommittedIdempotencyRow(
        string RequestHash,
        string? ResponseBodyJson,
        string? OperationId);

    private async Task<ReadCommittedIdempotencyRow?> TryReadCommittedRecordAsync(
        Guid tenantId,
        Guid userId,
        string scope,
        string key,
        CancellationToken ct)
    {
        var connectionString = _db.Database.GetConnectionString();
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        await using (var setTenant = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenantId, true)", conn, tx))
        {
            setTenant.Parameters.AddWithValue("tenantId", tenantId.ToString());
            await setTenant.ExecuteNonQueryAsync(ct);
        }

        await using (var setReadOnly = new NpgsqlCommand("SET LOCAL transaction_read_only = on", conn, tx))
        {
            await setReadOnly.ExecuteNonQueryAsync(ct);
        }

        await using var cmd = new NpgsqlCommand(@"
            SELECT request_hash, response_body::text, operation_id
            FROM public.idempotency_keys
            WHERE tenant_id = @tenantId AND user_id = @userId AND endpoint = @scope AND key = @key", conn, tx);
        cmd.Parameters.AddWithValue("tenantId", tenantId);
        cmd.Parameters.AddWithValue("userId", userId);
        cmd.Parameters.AddWithValue("scope", scope);
        cmd.Parameters.AddWithValue("key", key);

        ReadCommittedIdempotencyRow? row = null;
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            if (await reader.ReadAsync(ct))
            {
                row = new ReadCommittedIdempotencyRow(
                    reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2));
            }
        }

        await tx.CommitAsync(ct);
        return row;
    }
}
