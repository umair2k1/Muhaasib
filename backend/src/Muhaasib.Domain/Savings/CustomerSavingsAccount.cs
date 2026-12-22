using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Savings;

/// <summary>
/// Customer savings scheme membership record (req §8). Strictly separate from udhaar/credit;
/// the authoritative balance is always derived from the append-only <see cref="CustomerSavingsLedgerEntry"/> table.
/// </summary>
public class CustomerSavingsAccount
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid CustomerId { get; private set; }
    public string Status { get; private set; } = SavingsAccountStatus.Active;
    public DateTimeOffset EnrolledAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public string? CreatedByDeviceId { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public uint RowVersion { get; private set; }

    public bool IsActive => Status == SavingsAccountStatus.Active;

    private CustomerSavingsAccount() { }

    public static CustomerSavingsAccount Create(
        Guid tenantId,
        Guid customerId,
        Guid createdByUserId,
        string? createdByDeviceId,
        DateTimeOffset now)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (customerId == Guid.Empty)
            throw new DomainValidationException("invalid_customer_id", "Customer ID is required.");
        if (createdByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Creator user ID is required.");

        return new CustomerSavingsAccount
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            CustomerId = customerId,
            Status = SavingsAccountStatus.Active,
            EnrolledAt = now,
            ClosedAt = null,
            CreatedByUserId = createdByUserId,
            CreatedByDeviceId = NormalizeOptional(createdByDeviceId, SavingsLimits.MaxDeviceIdLength, "invalid_device_id", "Device ID"),
            UpdatedAt = now
        };
    }

    public static CustomerSavingsAccount Rehydrate(
        Guid id,
        Guid tenantId,
        Guid customerId,
        string status,
        DateTimeOffset enrolledAt,
        DateTimeOffset? closedAt,
        Guid createdByUserId,
        string? createdByDeviceId,
        DateTimeOffset updatedAt)
    {
        if (!SavingsAccountStatus.TryNormalize(status, out var canonicalStatus))
            throw new DomainValidationException("invalid_savings_account_status", $"Invalid savings account status '{status}'.");
        if (canonicalStatus == SavingsAccountStatus.Closed && !closedAt.HasValue)
            throw new DomainValidationException("invalid_savings_account_record", "Closed savings account must have ClosedAt.");
        if (canonicalStatus == SavingsAccountStatus.Active && closedAt.HasValue)
            throw new DomainValidationException("invalid_savings_account_record", "Active savings account cannot have ClosedAt.");

        return new CustomerSavingsAccount
        {
            Id = id,
            TenantId = tenantId,
            CustomerId = customerId,
            Status = canonicalStatus,
            EnrolledAt = enrolledAt,
            ClosedAt = closedAt,
            CreatedByUserId = createdByUserId,
            CreatedByDeviceId = createdByDeviceId,
            UpdatedAt = updatedAt
        };
    }

    public void Close(DateTimeOffset now)
    {
        if (Status == SavingsAccountStatus.Closed)
            throw new DomainValidationException("savings_account_already_closed", "Savings account is already closed.");

        Status = SavingsAccountStatus.Closed;
        ClosedAt = now;
        UpdatedAt = now;
    }

    public void Reopen(DateTimeOffset now)
    {
        if (Status == SavingsAccountStatus.Active)
            return;

        Status = SavingsAccountStatus.Active;
        ClosedAt = null;
        UpdatedAt = now;
    }

    public void Touch(DateTimeOffset now) => UpdatedAt = now;

    internal static string? NormalizeOptional(string? value, int maxLength, string errorCode, string label)
    {
        if (value is null) return null;
        if (value.Contains('\0') || HasLoneSurrogate(value))
            throw new DomainValidationException(errorCode, $"{label} contains invalid characters.");

        var trimmed = value.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed.Length > maxLength)
            throw new DomainValidationException(errorCode, $"{label} must be {maxLength} characters or fewer.");
        return trimmed;
    }

    private static bool HasLoneSurrogate(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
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
