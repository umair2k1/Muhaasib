using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Sales;

public static class InvoiceNumberRangeStatus
{
    public const string Active = "Active";
    public const string Exhausted = "Exhausted";
    public const string Revoked = "Revoked";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Active,
        Exhausted,
        Revoked
    };

    public static bool TryNormalize(string? status, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(status)) return false;

        var trimmed = status.Trim();
        foreach (var candidate in All)
        {
            if (string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase))
            {
                canonical = candidate;
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// Pre-allocated, shop/device-scoped block of consecutive tax-invoice numbers drawn from
/// <c>invoice_sequences</c> so offline bills carry permanent, collision-free Rule 46(b) numbers
/// that never change after being printed and handed to the customer (req §17.3, interim O-01 default).
/// </summary>
public class InvoiceNumberRange
{
    public const int DefaultBlockSize = 100;
    public const int MaxBlockSize = 1000;
    public const int MaxDeviceIdLength = 128;
    public const int MaxSeriesKeyLength = 32;
    public const int MaxBranchCodeLength = 16;
    public const int MaxFyLabelLength = 8;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public string DeviceId { get; private set; } = default!;
    public string SeriesKey { get; private set; } = default!;
    public string BranchCode { get; private set; } = default!;
    public string FinancialYearLabel { get; private set; } = default!;
    public int RangeStart { get; private set; }
    public int RangeEnd { get; private set; }
    public int NextSeq { get; private set; }
    public string Status { get; private set; } = InvoiceNumberRangeStatus.Active;
    public Guid AllocatedByUserId { get; private set; }
    public DateTimeOffset AllocatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public uint RowVersion { get; private set; }

    public int RemainingCount => Status == InvoiceNumberRangeStatus.Active
        ? Math.Max(0, RangeEnd - NextSeq + 1)
        : 0;

    private InvoiceNumberRange() { }

    public static InvoiceNumberRange Allocate(
        Guid tenantId,
        Guid branchId,
        string deviceId,
        string seriesKey,
        string branchCode,
        string financialYearLabel,
        int rangeStart,
        int rangeEnd,
        Guid allocatedByUserId,
        DateTimeOffset allocatedAt)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("invalid_branch_id", "Branch ID is required.");
        if (allocatedByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Allocating user ID is required.");

        var normalizedDeviceId = AttributionNormalizer.Normalize(deviceId)
            ?? throw new DomainValidationException("device_id_required", "A valid device ID is required to allocate an offline invoice range.");
        if (normalizedDeviceId.Length > MaxDeviceIdLength)
            throw new DomainValidationException("invalid_device_id", $"Device ID must not exceed {MaxDeviceIdLength} characters.");

        var normalizedSeries = NormalizeRequired(seriesKey, MaxSeriesKeyLength, "invalid_invoice_range", "Series key");
        var normalizedBranchCode = NormalizeRequired(branchCode, MaxBranchCodeLength, "invalid_invoice_range", "Branch code").ToUpperInvariant();
        var normalizedFy = NormalizeRequired(financialYearLabel, MaxFyLabelLength, "invalid_invoice_range", "Financial year label");

        if (rangeStart <= 0 || rangeEnd < rangeStart)
            throw new DomainValidationException("invalid_invoice_range", "Invoice number range bounds must be positive with end >= start.");

        // Validate upper-bound formatting fits CGST Rule 46(b) 16-character limit up front.
        _ = InvoiceNumberFormatter.FormatFyConsecutive(normalizedBranchCode, normalizedFy, rangeEnd);

        return new InvoiceNumberRange
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            DeviceId = normalizedDeviceId,
            SeriesKey = normalizedSeries,
            BranchCode = normalizedBranchCode,
            FinancialYearLabel = normalizedFy,
            RangeStart = rangeStart,
            RangeEnd = rangeEnd,
            NextSeq = rangeStart,
            Status = InvoiceNumberRangeStatus.Active,
            AllocatedByUserId = allocatedByUserId,
            AllocatedAt = allocatedAt,
            UpdatedAt = allocatedAt
        };
    }

    public static InvoiceNumberRange Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        string deviceId,
        string seriesKey,
        string branchCode,
        string financialYearLabel,
        int rangeStart,
        int rangeEnd,
        int nextSeq,
        string status,
        Guid allocatedByUserId,
        DateTimeOffset allocatedAt,
        DateTimeOffset updatedAt)
    {
        if (!InvoiceNumberRangeStatus.TryNormalize(status, out var canonicalStatus))
            throw new DomainValidationException("invalid_invoice_range", $"Unknown invoice range status '{status}'.");

        if (rangeStart <= 0 || rangeEnd < rangeStart || nextSeq < rangeStart || nextSeq > rangeEnd + 1)
            throw new DomainValidationException("invalid_invoice_range", "Invalid invoice number range bounds in persisted record.");

        return new InvoiceNumberRange
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            DeviceId = deviceId,
            SeriesKey = seriesKey,
            BranchCode = branchCode,
            FinancialYearLabel = financialYearLabel,
            RangeStart = rangeStart,
            RangeEnd = rangeEnd,
            NextSeq = nextSeq,
            Status = canonicalStatus,
            AllocatedByUserId = allocatedByUserId,
            AllocatedAt = allocatedAt,
            UpdatedAt = updatedAt
        };
    }

    public bool Contains(int sequence) => sequence >= RangeStart && sequence <= RangeEnd;

    public void RecordConsumedSequence(int sequence, DateTimeOffset updatedAt)
    {
        if (!Contains(sequence))
            throw new DomainValidationException("invalid_reserved_invoice_number", $"Sequence {sequence} is outside range [{RangeStart}, {RangeEnd}].");
        if (Status == InvoiceNumberRangeStatus.Revoked)
            throw new DomainValidationException("invoice_range_revoked", "Cannot consume a sequence from a revoked invoice range.");

        if (sequence + 1 > NextSeq)
        {
            NextSeq = sequence + 1;
        }

        if (NextSeq > RangeEnd)
        {
            Status = InvoiceNumberRangeStatus.Exhausted;
        }

        UpdatedAt = updatedAt;
    }

    public void Revoke(DateTimeOffset updatedAt)
    {
        if (Status == InvoiceNumberRangeStatus.Revoked)
            return;

        Status = InvoiceNumberRangeStatus.Revoked;
        UpdatedAt = updatedAt;
    }

    /// <summary>
    /// Parses a Rule 46(b) FY-consecutive invoice number (<c>BRANCH/FY/NNNNNN</c>) into its components.
    /// Returns false if the string does not match the exact canonical format.
    /// </summary>
    public static bool TryParseFyConsecutive(
        string? invoiceNumber,
        out string branchCode,
        out string fyLabel,
        out int sequence)
    {
        branchCode = string.Empty;
        fyLabel = string.Empty;
        sequence = 0;

        if (string.IsNullOrWhiteSpace(invoiceNumber))
            return false;

        var trimmed = invoiceNumber.Trim();
        if (trimmed.Length > 16)
            return false;

        var parts = trimmed.Split('/');
        if (parts.Length != 3)
            return false;

        if (string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]) || parts[2].Length != 6)
            return false;

        foreach (var ch in parts[2])
        {
            if (ch < '0' || ch > '9')
                return false;
        }

        if (!int.TryParse(parts[2], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
            return false;

        var canonical = $"{parts[0].ToUpperInvariant()}/{parts[1]}/{parsed:D6}";
        if (!string.Equals(trimmed, canonical, StringComparison.Ordinal))
            return false;

        branchCode = parts[0].ToUpperInvariant();
        fyLabel = parts[1];
        sequence = parsed;
        return true;
    }

    private static string NormalizeRequired(string? value, int maxLength, string code, string label)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
            throw new DomainValidationException(code, $"{label} is required.");
        if (trimmed.Length > maxLength)
            throw new DomainValidationException(code, $"{label} must not exceed {maxLength} characters.");
        return trimmed;
    }
}
