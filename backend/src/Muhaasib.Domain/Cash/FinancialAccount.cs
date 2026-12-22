using System.Text.RegularExpressions;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Cash;

/// <summary>
/// Represents a distinct business financial account or control ledger (requirements §12.1).
/// Never stores full bank account numbers; only masked last-4 digits are persisted.
/// </summary>
public class FinancialAccount
{
    private static readonly Regex CodePattern = new("^[A-Z0-9][A-Z0-9_-]{1,31}$", RegexOptions.Compiled);

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public string AccountType { get; private set; } = default!;
    public Guid? BranchId { get; private set; }
    public Guid? OwnerUserId { get; private set; }
    public string? BankName { get; private set; }
    public string? AccountNumberLast4 { get; private set; }
    public string? UpiVpa { get; private set; }
    public bool IsSystem { get; private set; }
    public bool IsActive { get; private set; } = true;
    public Guid CreatedByUserId { get; private set; }
    public string? DeviceId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public uint RowVersion { get; private set; }

    private FinancialAccount() { }

    public static FinancialAccount Create(
        Guid tenantId,
        string code,
        string name,
        string accountType,
        Guid createdByUserId,
        DateTimeOffset now,
        Guid? branchId = null,
        Guid? ownerUserId = null,
        string? bankName = null,
        string? accountNumberLast4 = null,
        string? upiVpa = null,
        bool isSystem = false,
        string? deviceId = null)
    {
        return Build(
            Guid.NewGuid(),
            tenantId,
            code,
            name,
            accountType,
            branchId,
            ownerUserId,
            bankName,
            accountNumberLast4,
            upiVpa,
            isSystem,
            isActive: true,
            createdByUserId,
            deviceId,
            now,
            now);
    }

    public static FinancialAccount Rehydrate(
        Guid id,
        Guid tenantId,
        string code,
        string name,
        string accountType,
        Guid? branchId,
        Guid? ownerUserId,
        string? bankName,
        string? accountNumberLast4,
        string? upiVpa,
        bool isSystem,
        bool isActive,
        Guid createdByUserId,
        string? deviceId,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt)
    {
        return Build(
            id,
            tenantId,
            code,
            name,
            accountType,
            branchId,
            ownerUserId,
            bankName,
            accountNumberLast4,
            upiVpa,
            isSystem,
            isActive,
            createdByUserId,
            deviceId,
            createdAt,
            updatedAt);
    }

    public void UpdateProfile(
        string name,
        string? bankName,
        string? accountNumberLast4,
        string? upiVpa,
        DateTimeOffset now)
    {
        Name = NormalizeRequiredName(name);
        BankName = NormalizeOptional(bankName, CashLimits.MaxBankNameLength, "invalid_financial_account", "Bank name");
        AccountNumberLast4 = NormalizeLast4(accountNumberLast4);
        UpiVpa = NormalizeOptional(upiVpa, CashLimits.MaxUpiVpaLength, "invalid_financial_account", "UPI VPA");
        UpdatedAt = now;
    }

    public void Deactivate(DateTimeOffset now)
    {
        if (IsSystem)
        {
            throw new DomainValidationException(
                "system_account_immutable",
                "System financial accounts cannot be deactivated.");
        }

        IsActive = false;
        UpdatedAt = now;
    }

    public void Activate(DateTimeOffset now)
    {
        IsActive = true;
        UpdatedAt = now;
    }

    private static FinancialAccount Build(
        Guid id,
        Guid tenantId,
        string code,
        string name,
        string accountType,
        Guid? branchId,
        Guid? ownerUserId,
        string? bankName,
        string? accountNumberLast4,
        string? upiVpa,
        bool isSystem,
        bool isActive,
        Guid createdByUserId,
        string? deviceId,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt)
    {
        if (id == Guid.Empty)
            throw new DomainValidationException("invalid_financial_account_id", "Financial account ID cannot be empty.");
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (createdByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Created-by user ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID cannot be empty.");
        if (ownerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_worker_user_id", "Owner user ID cannot be empty.");

        var normalizedType = FinancialAccountType.ValidateOrThrow(accountType);
        var normalizedCode = NormalizeCode(code);
        var normalizedName = NormalizeRequiredName(name);

        if (normalizedType == FinancialAccountType.ShopCash && !branchId.HasValue)
        {
            throw new DomainValidationException(
                "invalid_financial_account",
                "ShopCash accounts must be linked to a shop branch.");
        }

        if (normalizedType == FinancialAccountType.WorkerCash && !ownerUserId.HasValue)
        {
            throw new DomainValidationException(
                "invalid_financial_account",
                "WorkerCash accounts must be linked to a worker user.");
        }

        if (normalizedType != FinancialAccountType.WorkerCash && ownerUserId.HasValue)
        {
            throw new DomainValidationException(
                "invalid_financial_account",
                "Only WorkerCash accounts may specify an owner user ID.");
        }

        return new FinancialAccount
        {
            Id = id,
            TenantId = tenantId,
            Code = normalizedCode,
            Name = normalizedName,
            AccountType = normalizedType,
            BranchId = branchId,
            OwnerUserId = ownerUserId,
            BankName = NormalizeOptional(bankName, CashLimits.MaxBankNameLength, "invalid_financial_account", "Bank name"),
            AccountNumberLast4 = NormalizeLast4(accountNumberLast4),
            UpiVpa = NormalizeOptional(upiVpa, CashLimits.MaxUpiVpaLength, "invalid_financial_account", "UPI VPA"),
            IsSystem = isSystem,
            IsActive = isActive,
            CreatedByUserId = createdByUserId,
            DeviceId = NormalizeOptional(deviceId, CashLimits.MaxDeviceIdLength, "invalid_device_id", "Device ID"),
            CreatedAt = createdAt,
            UpdatedAt = updatedAt
        };
    }

    public static string NormalizeCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Contains('\0'))
            throw new DomainValidationException("invalid_financial_account_code", "Account code is required.");

        var normalized = code.Trim().ToUpperInvariant();
        if (!CodePattern.IsMatch(normalized))
        {
            throw new DomainValidationException(
                "invalid_financial_account_code",
                "Account code must be 2–32 uppercase characters (A-Z, 0-9, '-', '_').");
        }

        return normalized;
    }

    public static string NormalizeRequiredName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains('\0'))
            throw new DomainValidationException("invalid_financial_account", "Account name is required.");

        var trimmed = name.Trim();
        if (trimmed.Length > CashLimits.MaxNameLength)
        {
            throw new DomainValidationException(
                "invalid_financial_account",
                $"Account name must be {CashLimits.MaxNameLength} characters or fewer.");
        }

        return trimmed;
    }

    public static string? NormalizeLast4(string? last4)
    {
        var normalized = NormalizeOptional(last4, CashLimits.MaxLast4Length, "invalid_financial_account", "Account number last 4");
        if (normalized is null) return null;

        if (!normalized.All(char.IsDigit) || normalized.Length != 4)
        {
            throw new DomainValidationException(
                "invalid_financial_account",
                "Only the last 4 digits of the account number may be stored.");
        }

        return normalized;
    }

    public static string? NormalizeOptional(string? value, int maxLength, string errorCode, string label)
    {
        if (value is null) return null;
        if (value.Contains('\0'))
            throw new DomainValidationException(errorCode, $"{label} cannot contain NUL characters.");

        var trimmed = value.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed.Length > maxLength)
            throw new DomainValidationException(errorCode, $"{label} must be {maxLength} characters or fewer.");

        return trimmed;
    }
}
