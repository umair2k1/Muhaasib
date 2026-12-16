namespace Muhaasib.Application.Abstractions;

/// <summary>
/// Implemented by commands that must be idempotent. Controllers copy the Idempotency-Key header into IdempotencyKey.
/// </summary>
public interface IIdempotentRequest
{
    string? IdempotencyKey { get; }

    /// <summary>
    /// Stable, low-cardinality scope. Examples: "pos.checkout", "pos.estimate.convert:{estimateId}", "sales.payment:{saleId}".
    /// </summary>
    string IdempotencyScope { get; }

    /// <summary>
    /// true => a missing key is rejected with idempotency_key_required (400).
    /// </summary>
    bool IdempotencyRequired { get; }
}

/// <summary>
/// Marker for idempotent commands carrying sensitive secrets/passphrases so IdempotencyBehavior
/// persists a server-keyed HMAC commitment rather than an unkeyed SHA-256 verifier.
/// </summary>
public interface ISecretBearingIdempotentRequest : IIdempotentRequest
{
}

public enum IdempotencyOutcome
{
    Started,
    Replay,
    Mismatch,
    InProgress
}

public sealed record IdempotencyBegin(IdempotencyOutcome Outcome, string? ResponseJson);

public enum PaymentReconcileFenceOutcome
{
    AbortedNotRecorded,
    AlreadyCommitted,
    InProgress
}

public sealed record PaymentReconcileFenceResult(
    PaymentReconcileFenceOutcome Outcome,
    string? ResponseJson,
    string? OperationId = null);

public interface IIdempotencyStore
{
    Task<IdempotencyBegin> BeginAsync(
        string key,
        string scope,
        string requestHash,
        CancellationToken ct,
        string? legacyRequestHash = null,
        Guid? currentBranchId = null,
        string? operationId = null,
        IReadOnlyList<string>? alternateRequestHashes = null);
    Task CompleteAsync(string key, string scope, string responseJson, CancellationToken ct);
    Task AcquireSalePaymentLockAsync(Guid saleId, CancellationToken ct);
    Task<PaymentReconcileFenceResult> ReconcileOrAbortPaymentAsync(
        Guid saleId,
        string key,
        CancellationToken ct,
        string? operationId = null);
}
