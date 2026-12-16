using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Infrastructure.Observability;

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

        if (existing == null)
        {
            return new IdempotencyBegin(IdempotencyOutcome.InProgress, null);
        }

        var matchesAlternate = alternateRequestHashes is not null
            && alternateRequestHashes.Any(h => string.Equals(existing.RequestHash, h, StringComparison.Ordinal));

        if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal) && !matchesAlternate)
        {
            if (legacyRequestHash is null
                || !string.Equals(existing.RequestHash, legacyRequestHash, StringComparison.Ordinal))
            {
                return new IdempotencyBegin(IdempotencyOutcome.Mismatch, null);
            }

            if (existing.ResponseBodyJson == null)
            {
                return IsPreUpgradeLegacyScope(scope)
                    ? new IdempotencyBegin(IdempotencyOutcome.InProgress, null)
                    : new IdempotencyBegin(IdempotencyOutcome.Mismatch, null);
            }

            if (!await LegacyRecordMatchesBranchAsync(tenantId, scope, existing.ResponseBodyJson, currentBranchId, ct))
            {
                return new IdempotencyBegin(IdempotencyOutcome.Mismatch, null);
            }
        }

        if (existing.ResponseBodyJson == null)
        {
            return new IdempotencyBegin(IdempotencyOutcome.InProgress, null);
        }

        return new IdempotencyBegin(IdempotencyOutcome.Replay, existing.ResponseBodyJson);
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

        if (existing is null)
        {
            return new PaymentReconcileFenceResult(PaymentReconcileFenceOutcome.InProgress, null);
        }

        if (string.Equals(existing.RequestHash, AbortedMarkerHash, StringComparison.Ordinal))
        {
            return new PaymentReconcileFenceResult(PaymentReconcileFenceOutcome.AbortedNotRecorded, null, existing.OperationId);
        }

        if (existing.ResponseBodyJson is null)
        {
            return new PaymentReconcileFenceResult(PaymentReconcileFenceOutcome.InProgress, null, existing.OperationId);
        }

        return new PaymentReconcileFenceResult(PaymentReconcileFenceOutcome.AlreadyCommitted, existing.ResponseBodyJson, existing.OperationId);
    }
}
