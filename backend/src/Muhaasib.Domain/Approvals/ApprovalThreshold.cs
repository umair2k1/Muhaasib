using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Approvals;

/// <summary>
/// Owner-configured global or per-worker threshold for approval-gated operations (requirements §4.4, §9.3, §11.2).
/// Amounts strictly above <see cref="ThresholdAmount"/> require an approved <see cref="ApprovalRequest"/> before posting.
/// </summary>
public class ApprovalThreshold
{
    public const decimal MaxThresholdAmount = 9_999_999_999_999_999.99m;

    public static readonly IReadOnlyList<string> SupportedOperationTypes = new[]
    {
        ApprovalOperationTypes.ExpenseThreshold,
        ApprovalOperationTypes.SupplierPaymentThreshold,
        ApprovalOperationTypes.ManualUdhaariThreshold
    };

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string OperationType { get; private set; } = default!;
    public Guid? WorkerUserId { get; private set; }
    public decimal ThresholdAmount { get; private set; }
    public Guid UpdatedByUserId { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public uint RowVersion { get; private set; }

    private ApprovalThreshold() { }

    public static string NormalizeOperationType(string? operationType)
    {
        if (string.IsNullOrWhiteSpace(operationType))
        {
            throw new DomainValidationException(
                "invalid_approval_threshold_operation",
                "Approval threshold operation type is required.");
        }

        var trimmed = operationType.Trim();
        var match = SupportedOperationTypes.FirstOrDefault(
            t => string.Equals(t, trimmed, StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            throw new DomainValidationException(
                "invalid_approval_threshold_operation",
                $"Unsupported approval threshold operation type '{trimmed}'. Supported values: {string.Join(", ", SupportedOperationTypes)}.");
        }

        return match;
    }

    public static bool IsSupportedOperationType(string? operationType)
    {
        if (string.IsNullOrWhiteSpace(operationType))
            return false;

        var trimmed = operationType.Trim();
        return SupportedOperationTypes.Any(t => string.Equals(t, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public static ApprovalThreshold Create(
        Guid tenantId,
        string operationType,
        Guid? workerUserId,
        decimal thresholdAmount,
        Guid updatedByUserId,
        DateTimeOffset updatedAt)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (workerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_worker_user_id", "Worker user ID cannot be empty.");
        if (updatedByUserId == Guid.Empty)
            throw new ArgumentException("UpdatedByUserId is required.", nameof(updatedByUserId));

        var canonicalOp = NormalizeOperationType(operationType);
        var normalizedAmount = ValidateAndNormalizeAmount(thresholdAmount);

        return new ApprovalThreshold
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            OperationType = canonicalOp,
            WorkerUserId = workerUserId,
            ThresholdAmount = normalizedAmount,
            UpdatedByUserId = updatedByUserId,
            UpdatedAt = updatedAt
        };
    }

    public static ApprovalThreshold Rehydrate(
        Guid id,
        Guid tenantId,
        string operationType,
        Guid? workerUserId,
        decimal thresholdAmount,
        Guid updatedByUserId,
        DateTimeOffset updatedAt)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (workerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_worker_user_id", "Worker user ID cannot be empty.");
        if (updatedByUserId == Guid.Empty)
            throw new ArgumentException("UpdatedByUserId is required.", nameof(updatedByUserId));

        return new ApprovalThreshold
        {
            Id = id,
            TenantId = tenantId,
            OperationType = NormalizeOperationType(operationType),
            WorkerUserId = workerUserId,
            ThresholdAmount = ValidateAndNormalizeAmount(thresholdAmount),
            UpdatedByUserId = updatedByUserId,
            UpdatedAt = updatedAt
        };
    }

    public void UpdateThreshold(decimal thresholdAmount, Guid updatedByUserId, DateTimeOffset updatedAt)
    {
        if (updatedByUserId == Guid.Empty)
            throw new ArgumentException("UpdatedByUserId is required.", nameof(updatedByUserId));

        ThresholdAmount = ValidateAndNormalizeAmount(thresholdAmount);
        UpdatedByUserId = updatedByUserId;
        UpdatedAt = updatedAt;
    }

    private static decimal ValidateAndNormalizeAmount(decimal amount)
    {
        var rounded = Money.Round2(amount);
        if (rounded < 0m)
        {
            throw new DomainValidationException(
                "invalid_approval_threshold",
                "Approval threshold amount cannot be negative.");
        }

        if (rounded > MaxThresholdAmount)
        {
            throw new DomainValidationException(
                "invalid_approval_threshold",
                "Approval threshold amount exceeds the supported numeric(18,2) range.");
        }

        return rounded;
    }
}
