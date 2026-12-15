using System.Security.Cryptography;
using System.Text.Json;
using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Behaviors;

public sealed class IdempotencyBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IIdempotencyStore _store;
    private readonly IdempotencyReplayFlag _flag;
    private readonly IOperationContext? _operationContext;
    private readonly IBranchContext? _branchContext;

    public IdempotencyBehavior(
        IIdempotencyStore store,
        IdempotencyReplayFlag flag,
        IOperationContext? operationContext = null,
        IBranchContext? branchContext = null)
    {
        _store = store;
        _flag = flag;
        _operationContext = operationContext;
        _branchContext = branchContext;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        if (request is not IIdempotentRequest idem) return await next();

        if (string.IsNullOrWhiteSpace(idem.IdempotencyKey))
        {
            if (idem.IdempotencyRequired)
                throw new DomainException("idempotency_key_required", "The Idempotency-Key header is required for this operation.");
            return await next();
        }

        if (!Guid.TryParse(idem.IdempotencyKey, out _))
            throw new DomainException("idempotency_key_invalid", "Idempotency-Key must be a UUID.");

        if (_operationContext is not null && string.IsNullOrWhiteSpace(_operationContext.OperationId))
        {
            _operationContext.OperationId = RequestAttribution.Normalize(idem.IdempotencyKey);
        }

        var operationId = RequestAttribution.Normalize(_operationContext?.OperationId)
            ?? RequestAttribution.Normalize(idem.IdempotencyKey);
        var currentBranchId = _branchContext?.CurrentBranchId;
        var legacyHashPayload = JsonSerializer.SerializeToUtf8Bytes(request, Json);
        var legacyHash = Convert.ToHexString(SHA256.HashData(legacyHashPayload));
        // Tenant-wide imports replace the whole business regardless of active branch context.
        var isTenantWide = string.Equals(idem.IdempotencyScope, "tenant.import", StringComparison.Ordinal);
        var scopedPayload = isTenantWide
            ? legacyHashPayload
            : JsonSerializer.SerializeToUtf8Bytes(new { Request = request, BranchId = currentBranchId }, Json);
        var scopedHash = Convert.ToHexString(SHA256.HashData(scopedPayload));
        var begin = await _store.BeginAsync(
            idem.IdempotencyKey,
            idem.IdempotencyScope,
            scopedHash,
            ct,
            legacyHash,
            currentBranchId,
            operationId);

        switch (begin.Outcome)
        {
            case IdempotencyOutcome.Mismatch:
                throw new DomainException("idempotency_key_reuse", "This Idempotency-Key was already used with a different request.");
            case IdempotencyOutcome.InProgress:
                throw new DomainException("idempotency_in_progress", "A request with this Idempotency-Key is still being processed.");
            case IdempotencyOutcome.Replay:
                _flag.Replayed = true;
                return JsonSerializer.Deserialize<TResponse>(begin.ResponseJson!, Json)!;
        }

        var response = await next();
        await _store.CompleteAsync(idem.IdempotencyKey, idem.IdempotencyScope, JsonSerializer.Serialize(response, Json), ct);
        return response;
    }
}

/// <summary>
/// Scoped flag read by controllers to add the 'Idempotent-Replayed: true' response header.
/// </summary>
public sealed class IdempotencyReplayFlag
{
    public bool Replayed { get; set; }
}
