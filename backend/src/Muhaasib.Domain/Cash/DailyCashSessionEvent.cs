using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Cash;

/// <summary>
/// Strictly append-only audit event recording every state transition on a <see cref="DailyCashSession"/>.
/// </summary>
public class DailyCashSessionEvent
{
    public long Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid SessionId { get; private set; }
    public Guid BranchId { get; private set; }
    public DateOnly BusinessDate { get; private set; }
    public string EventType { get; private set; } = default!;
    public decimal? OpeningCash { get; private set; }
    public decimal? ExpectedClosingCash { get; private set; }
    public decimal? CountedClosingCash { get; private set; }
    public decimal? DiscrepancyAmount { get; private set; }
    public string? Reason { get; private set; }
    public Guid ActorUserId { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private DailyCashSessionEvent() { }

    public static DailyCashSessionEvent Create(
        DailyCashSession session,
        string eventType,
        Guid actorUserId,
        DateTimeOffset createdAt,
        string? reason = null,
        string? deviceId = null,
        string? operationId = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!DailyCashSessionEventType.TryNormalize(eventType, out var canonicalType))
            throw new DomainValidationException("invalid_cash_session_event_type", $"Unknown event type '{eventType}'.");
        if (actorUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Actor user ID is required.");

        return new DailyCashSessionEvent
        {
            TenantId = session.TenantId,
            SessionId = session.Id,
            BranchId = session.BranchId,
            BusinessDate = session.BusinessDate,
            EventType = canonicalType,
            OpeningCash = session.OpeningCash,
            ExpectedClosingCash = session.ExpectedClosingCash,
            CountedClosingCash = session.CountedClosingCash,
            DiscrepancyAmount = session.DiscrepancyAmount,
            Reason = FinancialAccount.NormalizeOptional(reason, CashLimits.MaxReasonLength, "invalid_cash_notes", "Event reason"),
            ActorUserId = actorUserId,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            CreatedAt = createdAt
        };
    }

    public static DailyCashSessionEvent Rehydrate(
        long id,
        Guid tenantId,
        Guid sessionId,
        Guid branchId,
        DateOnly businessDate,
        string eventType,
        decimal? openingCash,
        decimal? expectedClosingCash,
        decimal? countedClosingCash,
        decimal? discrepancyAmount,
        string? reason,
        Guid actorUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        if (!DailyCashSessionEventType.TryNormalize(eventType, out var canonicalType))
            throw new DomainValidationException("invalid_cash_session_event_type", $"Unknown event type '{eventType}'.");

        return new DailyCashSessionEvent
        {
            Id = id,
            TenantId = tenantId,
            SessionId = sessionId,
            BranchId = branchId,
            BusinessDate = businessDate,
            EventType = canonicalType,
            OpeningCash = openingCash,
            ExpectedClosingCash = expectedClosingCash,
            CountedClosingCash = countedClosingCash,
            DiscrepancyAmount = discrepancyAmount,
            Reason = FinancialAccount.NormalizeOptional(reason, CashLimits.MaxReasonLength, "invalid_cash_notes", "Event reason"),
            ActorUserId = actorUserId,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            CreatedAt = createdAt
        };
    }
}
