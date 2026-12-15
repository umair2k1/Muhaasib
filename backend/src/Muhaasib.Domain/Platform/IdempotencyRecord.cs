using System.Text.Json;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Platform;

public class IdempotencyRecord
{
    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public string Key { get; private set; } = default!;
    public string Endpoint { get; private set; } = default!;
    public string RequestHash { get; private set; } = default!;
    public int? ResponseStatus { get; private set; }
    public string? ResponseBodyJson { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? OperationId { get; private set; }
    public string? EffectRef { get; private set; }

    private IdempotencyRecord() { }

    public static IdempotencyRecord Rehydrate(
        Guid tenantId,
        Guid userId,
        string key,
        string endpoint,
        string requestHash,
        int? responseStatus,
        string responseBodyJson,
        DateTimeOffset createdAt,
        string? operationId = null,
        string? effectRef = null)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("idempotency_tenant_required", "Idempotency tenant ID is required.");
        if (userId == Guid.Empty)
            throw new DomainValidationException("idempotency_user_required", "Idempotency user ID is required.");

        var normalizedKey = CleanRequired(key, "idempotency_key_required", "Idempotency key is required.");
        var normalizedEndpoint = CleanRequired(endpoint, "idempotency_endpoint_required", "Idempotency endpoint is required.");
        var normalizedHash = CleanRequired(requestHash, "idempotency_hash_required", "Idempotency request hash is required.");

        if (string.IsNullOrWhiteSpace(responseBodyJson))
            throw new DomainValidationException("idempotency_response_required", "Idempotency response body is required.");

        var cleanedJson = responseBodyJson.Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
        try
        {
            using var _ = JsonDocument.Parse(cleanedJson);
        }
        catch (JsonException)
        {
            throw new DomainValidationException("idempotency_response_invalid_json", "Idempotency response body must be valid JSON.");
        }

        return new IdempotencyRecord
        {
            TenantId = tenantId,
            UserId = userId,
            Key = normalizedKey,
            Endpoint = normalizedEndpoint,
            RequestHash = normalizedHash,
            ResponseStatus = responseStatus,
            ResponseBodyJson = cleanedJson,
            CreatedAt = createdAt.ToUniversalTime(),
            OperationId = AttributionNormalizer.Normalize(operationId),
            EffectRef = string.IsNullOrWhiteSpace(effectRef) ? null : effectRef.Replace("\0", string.Empty, StringComparison.Ordinal).Trim()
        };
    }

    private static string CleanRequired(string value, string code, string message)
    {
        var cleaned = value?.Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
        if (string.IsNullOrWhiteSpace(cleaned))
            throw new DomainValidationException(code, message);
        return cleaned;
    }
}
