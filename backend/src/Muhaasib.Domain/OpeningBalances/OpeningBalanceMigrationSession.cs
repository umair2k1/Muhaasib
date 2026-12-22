using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.OpeningBalances;

/// <summary>
/// Per-tenant opening-balance migration session (req §13).
/// Tracks the cutover date, manually entered control totals per category, and owner sign-off
/// closing onboarding so subsequent activity uses normal sales/purchase workflows.
/// </summary>
public class OpeningBalanceMigrationSession
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public DateOnly AsOfDate { get; private set; }
    public string Status { get; private set; } = OpeningBalanceSessionStatus.Draft;
    public string ControlTotalsJson { get; private set; } = "{}";
    public Guid? SignedOffByUserId { get; private set; }
    public string? SignedOffByDeviceId { get; private set; }
    public DateTimeOffset? SignedOffAt { get; private set; }
    public string? SignOffNotes { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public uint RowVersion { get; private set; }

    public bool IsCompleted => Status == OpeningBalanceSessionStatus.Completed;

    private OpeningBalanceMigrationSession() { }

    public static OpeningBalanceMigrationSession Create(
        Guid tenantId,
        DateOnly asOfDate,
        Guid createdByUserId,
        DateTimeOffset now,
        string controlTotalsJson = "{}")
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (createdByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Creator user ID is required.");
        if (asOfDate == default)
            throw new DomainValidationException("invalid_opening_balance_date", "Opening-balance cutover date is required.");

        return new OpeningBalanceMigrationSession
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            AsOfDate = asOfDate,
            Status = OpeningBalanceSessionStatus.Draft,
            ControlTotalsJson = string.IsNullOrWhiteSpace(controlTotalsJson) ? "{}" : controlTotalsJson,
            CreatedByUserId = createdByUserId,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public static OpeningBalanceMigrationSession Rehydrate(
        Guid id,
        Guid tenantId,
        DateOnly asOfDate,
        string status,
        string controlTotalsJson,
        Guid? signedOffByUserId,
        string? signedOffByDeviceId,
        DateTimeOffset? signedOffAt,
        string? signOffNotes,
        Guid createdByUserId,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt)
    {
        if (id == Guid.Empty)
            throw new DomainValidationException("invalid_opening_balance_session", "Session ID is required.");
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (createdByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Creator user ID is required.");
        if (!OpeningBalanceSessionStatus.TryNormalize(status, out var canonicalStatus))
            throw new DomainValidationException("invalid_opening_balance_session", $"Invalid session status '{status}'.");
        if (canonicalStatus == OpeningBalanceSessionStatus.Completed
            && (!signedOffByUserId.HasValue || !signedOffAt.HasValue || string.IsNullOrWhiteSpace(signedOffByDeviceId)))
        {
            throw new DomainValidationException("invalid_opening_balance_session", "Completed session must contain sign-off metadata.");
        }

        return new OpeningBalanceMigrationSession
        {
            Id = id,
            TenantId = tenantId,
            AsOfDate = asOfDate,
            Status = canonicalStatus,
            ControlTotalsJson = string.IsNullOrWhiteSpace(controlTotalsJson) ? "{}" : controlTotalsJson,
            SignedOffByUserId = signedOffByUserId,
            SignedOffByDeviceId = signedOffByDeviceId,
            SignedOffAt = signedOffAt,
            SignOffNotes = signOffNotes,
            CreatedByUserId = createdByUserId,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt
        };
    }

    public void EnsureOpen()
    {
        if (IsCompleted)
        {
            throw new DomainValidationException(
                "opening_balance_already_closed",
                "Opening-balance onboarding has already been signed off and closed. Use normal transactions for new activity.");
        }
    }

    public void Configure(DateOnly asOfDate, string controlTotalsJson, DateTimeOffset now)
    {
        EnsureOpen();
        if (asOfDate == default)
            throw new DomainValidationException("invalid_opening_balance_date", "Opening-balance cutover date is required.");

        AsOfDate = asOfDate;
        ControlTotalsJson = string.IsNullOrWhiteSpace(controlTotalsJson) ? "{}" : controlTotalsJson;
        UpdatedAt = now;
    }

    public void SignOff(Guid ownerUserId, string ownerDeviceId, string? notes, DateTimeOffset now)
    {
        EnsureOpen();
        if (ownerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_owner_user_id", "Owner user ID is required.");
        if (string.IsNullOrWhiteSpace(ownerDeviceId))
            throw new DomainValidationException("device_id_required", "A non-empty device ID is required to sign off onboarding.");

        Status = OpeningBalanceSessionStatus.Completed;
        SignedOffByUserId = ownerUserId;
        SignedOffByDeviceId = AttributionNormalizer.Normalize(ownerDeviceId);
        SignedOffAt = now;
        SignOffNotes = OpeningBalanceText.NormalizeOptional(notes, OpeningBalanceLimits.MaxNotesLength, "invalid_opening_balance_notes", "Sign-off notes");
        UpdatedAt = now;
    }
}

public static class OpeningBalanceText
{
    public static string? NormalizeOptional(string? value, int maxLength, string errorCode, string label)
    {
        if (value is null) return null;
        if (ContainsInvalidCharacters(value))
            throw new DomainValidationException(errorCode, $"{label} contains invalid characters.");

        var trimmed = value.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed.Length > maxLength)
            throw new DomainValidationException(errorCode, $"{label} must be {maxLength} characters or fewer.");

        return trimmed;
    }

    public static bool ContainsInvalidCharacters(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (ch == '\0') return true;
            if (char.IsHighSurrogate(ch))
            {
                if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1])) return true;
                i++;
            }
            else if (char.IsLowSurrogate(ch))
            {
                return true;
            }
        }

        return false;
    }
}
