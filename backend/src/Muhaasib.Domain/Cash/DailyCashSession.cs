using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Cash;

/// <summary>
/// Tracks per-shop daily opening cash and day-end closing workflow (requirements §12.3).
/// Exact counted-vs-expected matches close immediately; discrepancies require an explanation
/// and owner approval. Only an owner may reopen a closed day with an audited reason.
/// </summary>
public class DailyCashSession
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public DateOnly BusinessDate { get; private set; }
    public string Status { get; private set; } = DailyCashSessionStatus.Open;
    public decimal OpeningCash { get; private set; }
    public string? OpeningNotes { get; private set; }
    public Guid OpenedByUserId { get; private set; }
    public string? OpenedByDeviceId { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }
    public decimal? ExpectedClosingCash { get; private set; }
    public decimal? CountedClosingCash { get; private set; }
    public decimal? DiscrepancyAmount { get; private set; }
    public string? DiscrepancyReason { get; private set; }
    public Guid? SubmittedByUserId { get; private set; }
    public string? SubmittedByDeviceId { get; private set; }
    public DateTimeOffset? SubmittedAt { get; private set; }
    public Guid? ApprovedByUserId { get; private set; }
    public string? ApprovedByDeviceId { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }
    public string? ApprovalNotes { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public int ReopenCount { get; private set; }
    public Guid? LastReopenedByUserId { get; private set; }
    public string? LastReopenedByDeviceId { get; private set; }
    public DateTimeOffset? LastReopenedAt { get; private set; }
    public string? LastReopenReason { get; private set; }
    public uint RowVersion { get; private set; }

    private DailyCashSession() { }

    public static DailyCashSession Open(
        Guid tenantId,
        Guid branchId,
        DateOnly businessDate,
        decimal openingCash,
        Guid openedByUserId,
        DateTimeOffset openedAt,
        string? openingNotes = null,
        string? deviceId = null)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Shop branch ID is required.");
        if (businessDate == default)
            throw new DomainValidationException("invalid_business_date", "Business date is required.");
        if (openedByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "User ID is required.");

        var normalizedOpening = ValidateNonNegative2dp(openingCash, "invalid_opening_cash", "Opening cash");

        return new DailyCashSession
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            BusinessDate = businessDate,
            Status = DailyCashSessionStatus.Open,
            OpeningCash = normalizedOpening,
            OpeningNotes = FinancialAccount.NormalizeOptional(openingNotes, CashLimits.MaxNotesLength, "invalid_cash_notes", "Opening notes"),
            OpenedByUserId = openedByUserId,
            OpenedByDeviceId = AttributionNormalizer.Normalize(deviceId),
            OpenedAt = openedAt,
            ReopenCount = 0
        };
    }

    public static DailyCashSession Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        DateOnly businessDate,
        string status,
        decimal openingCash,
        string? openingNotes,
        Guid openedByUserId,
        string? openedByDeviceId,
        DateTimeOffset openedAt,
        decimal? expectedClosingCash,
        decimal? countedClosingCash,
        decimal? discrepancyAmount,
        string? discrepancyReason,
        Guid? submittedByUserId,
        string? submittedByDeviceId,
        DateTimeOffset? submittedAt,
        Guid? approvedByUserId,
        string? approvedByDeviceId,
        DateTimeOffset? approvedAt,
        string? approvalNotes,
        DateTimeOffset? closedAt,
        int reopenCount,
        Guid? lastReopenedByUserId,
        string? lastReopenedByDeviceId,
        DateTimeOffset? lastReopenedAt,
        string? lastReopenReason)
    {
        if (!DailyCashSessionStatus.TryNormalize(status, out var canonicalStatus))
            throw new DomainValidationException("invalid_cash_session_status", $"Unknown daily cash session status '{status}'.");
        if (reopenCount < 0)
            throw new DomainValidationException("invalid_cash_session_record", "Reopen count cannot be negative.");

        var normalizedDiscrepancyReason = FinancialAccount.NormalizeOptional(
            discrepancyReason, CashLimits.MaxReasonLength, "invalid_discrepancy_reason", "Discrepancy reason");

        if (canonicalStatus == DailyCashSessionStatus.Closed)
        {
            if (!expectedClosingCash.HasValue || !countedClosingCash.HasValue || !discrepancyAmount.HasValue || !closedAt.HasValue)
            {
                throw new DomainValidationException(
                    "invalid_cash_session_record",
                    "Closed daily cash sessions must include expected, counted, discrepancy amounts, and closed timestamp.");
            }

            var expected = ValidateExact2dp(expectedClosingCash.Value, "invalid_expected_cash", "Expected closing cash");
            var counted = ValidateNonNegative2dp(countedClosingCash.Value, "invalid_counted_cash", "Counted closing cash");
            var discrepancy = ValidateExact2dp(discrepancyAmount.Value, "invalid_cash_session_record", "Discrepancy amount");
            if (discrepancy != Money.Round2(counted - expected))
            {
                throw new DomainValidationException(
                    "invalid_cash_session_record",
                    "Closing discrepancy must equal counted closing cash minus expected closing cash.");
            }

            if (discrepancy != 0m)
            {
                if (string.IsNullOrWhiteSpace(normalizedDiscrepancyReason))
                {
                    throw new DomainValidationException(
                        "invalid_cash_session_record",
                        "Closed sessions with a discrepancy must include a discrepancy reason.");
                }
                if (!approvedByUserId.HasValue || approvedByUserId.Value == Guid.Empty || !approvedAt.HasValue)
                {
                    throw new DomainValidationException(
                        "invalid_cash_session_record",
                        "Closed sessions with a discrepancy must include owner approval metadata.");
                }
            }
        }
        else if (canonicalStatus == DailyCashSessionStatus.PendingApproval)
        {
            if (!expectedClosingCash.HasValue || !countedClosingCash.HasValue || !discrepancyAmount.HasValue || closedAt.HasValue)
            {
                throw new DomainValidationException(
                    "invalid_cash_session_record",
                    "PendingApproval sessions must include expected, counted, and discrepancy amounts without a closed timestamp.");
            }

            var expected = ValidateExact2dp(expectedClosingCash.Value, "invalid_expected_cash", "Expected closing cash");
            var counted = ValidateNonNegative2dp(countedClosingCash.Value, "invalid_counted_cash", "Counted closing cash");
            var discrepancy = ValidateExact2dp(discrepancyAmount.Value, "invalid_cash_session_record", "Discrepancy amount");
            if (discrepancy == 0m || discrepancy != Money.Round2(counted - expected))
            {
                throw new DomainValidationException(
                    "invalid_cash_session_record",
                    "PendingApproval sessions must have a non-zero discrepancy equal to counted minus expected.");
            }

            if (string.IsNullOrWhiteSpace(normalizedDiscrepancyReason))
            {
                throw new DomainValidationException(
                    "invalid_cash_session_record",
                    "PendingApproval sessions must include a discrepancy reason.");
            }
        }

        return new DailyCashSession
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            BusinessDate = businessDate,
            Status = canonicalStatus,
            OpeningCash = ValidateNonNegative2dp(openingCash, "invalid_opening_cash", "Opening cash"),
            OpeningNotes = FinancialAccount.NormalizeOptional(openingNotes, CashLimits.MaxNotesLength, "invalid_cash_notes", "Opening notes"),
            OpenedByUserId = openedByUserId,
            OpenedByDeviceId = AttributionNormalizer.Normalize(openedByDeviceId),
            OpenedAt = openedAt,
            ExpectedClosingCash = expectedClosingCash,
            CountedClosingCash = countedClosingCash,
            DiscrepancyAmount = discrepancyAmount,
            DiscrepancyReason = normalizedDiscrepancyReason,
            SubmittedByUserId = submittedByUserId,
            SubmittedByDeviceId = AttributionNormalizer.Normalize(submittedByDeviceId),
            SubmittedAt = submittedAt,
            ApprovedByUserId = approvedByUserId,
            ApprovedByDeviceId = AttributionNormalizer.Normalize(approvedByDeviceId),
            ApprovedAt = approvedAt,
            ApprovalNotes = FinancialAccount.NormalizeOptional(approvalNotes, CashLimits.MaxNotesLength, "invalid_cash_notes", "Approval notes"),
            ClosedAt = closedAt,
            ReopenCount = reopenCount,
            LastReopenedByUserId = lastReopenedByUserId,
            LastReopenedByDeviceId = AttributionNormalizer.Normalize(lastReopenedByDeviceId),
            LastReopenedAt = lastReopenedAt,
            LastReopenReason = FinancialAccount.NormalizeOptional(lastReopenReason, CashLimits.MaxReasonLength, "invalid_reopen_reason", "Reopen reason")
        };
    }

    /// <summary>
    /// Submits counted closing cash against the server-computed expected closing cash.
    /// When counted == expected, the day closes immediately. Any discrepancy requires a reason
    /// and enters <see cref="DailyCashSessionStatus.PendingApproval"/> for owner sign-off.
    /// </summary>
    public void SubmitClosing(
        decimal expectedClosingCash,
        decimal countedClosingCash,
        string? discrepancyReason,
        Guid submittedByUserId,
        DateTimeOffset submittedAt,
        string? deviceId = null)
    {
        if (Status != DailyCashSessionStatus.Open)
        {
            throw new DomainValidationException(
                "cash_session_not_open",
                $"Cannot submit closing while day session is '{Status}'.");
        }

        if (submittedByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Submitter user ID is required.");

        var normalizedExpected = ValidateExact2dp(expectedClosingCash, "invalid_expected_cash", "Expected closing cash");
        var normalizedCounted = ValidateNonNegative2dp(countedClosingCash, "invalid_counted_cash", "Counted closing cash");
        var discrepancy = Money.Round2(normalizedCounted - normalizedExpected);
        var normalizedReason = FinancialAccount.NormalizeOptional(
            discrepancyReason, CashLimits.MaxReasonLength, "invalid_discrepancy_reason", "Discrepancy reason");

        if (discrepancy != 0m && string.IsNullOrWhiteSpace(normalizedReason))
        {
            throw new DomainValidationException(
                "cash_discrepancy_reason_required",
                "An explanation is required when counted cash does not match expected closing cash.");
        }

        ExpectedClosingCash = normalizedExpected;
        CountedClosingCash = normalizedCounted;
        DiscrepancyAmount = discrepancy;
        DiscrepancyReason = normalizedReason;
        SubmittedByUserId = submittedByUserId;
        SubmittedByDeviceId = AttributionNormalizer.Normalize(deviceId);
        SubmittedAt = submittedAt;

        if (discrepancy == 0m)
        {
            Status = DailyCashSessionStatus.Closed;
            ClosedAt = submittedAt;
            ApprovedByUserId = null;
            ApprovedByDeviceId = null;
            ApprovedAt = null;
            ApprovalNotes = null;
        }
        else
        {
            Status = DailyCashSessionStatus.PendingApproval;
            ClosedAt = null;
            ApprovedByUserId = null;
            ApprovedByDeviceId = null;
            ApprovedAt = null;
            ApprovalNotes = null;
        }
    }

    public void ApproveClosing(
        decimal currentExpectedClosingCash,
        Guid ownerUserId,
        DateTimeOffset approvedAt,
        string? notes = null,
        string? deviceId = null)
    {
        if (Status != DailyCashSessionStatus.PendingApproval)
        {
            throw new DomainValidationException(
                "cash_session_not_pending_approval",
                $"Cannot approve closing while day session is '{Status}'.");
        }

        if (ownerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_owner_user_id", "Owner user ID is required.");

        var normalizedCurrent = ValidateExact2dp(currentExpectedClosingCash, "invalid_expected_cash", "Expected closing cash");
        if (ExpectedClosingCash.HasValue && normalizedCurrent != ExpectedClosingCash.Value)
        {
            throw new DomainValidationException(
                "cash_closing_expected_changed",
                $"Expected closing cash changed from {ExpectedClosingCash.Value:F2} to {normalizedCurrent:F2} after submission. Reject and recount before approving.");
        }

        Status = DailyCashSessionStatus.Closed;
        ApprovedByUserId = ownerUserId;
        ApprovedByDeviceId = AttributionNormalizer.Normalize(deviceId);
        ApprovedAt = approvedAt;
        ApprovalNotes = FinancialAccount.NormalizeOptional(notes, CashLimits.MaxNotesLength, "invalid_cash_notes", "Approval notes");
        ClosedAt = approvedAt;
    }

    public void RejectClosing(
        Guid ownerUserId,
        DateTimeOffset rejectedAt,
        string? reason,
        string? deviceId = null)
    {
        if (Status != DailyCashSessionStatus.PendingApproval)
        {
            throw new DomainValidationException(
                "cash_session_not_pending_approval",
                $"Cannot reject closing while day session is '{Status}'.");
        }

        if (ownerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_owner_user_id", "Owner user ID is required.");

        var normalizedReason = FinancialAccount.NormalizeOptional(reason, CashLimits.MaxReasonLength, "invalid_cash_notes", "Rejection reason");
        if (string.IsNullOrWhiteSpace(normalizedReason))
            throw new DomainValidationException("cash_discrepancy_reason_required", "A reason is required to reject a submitted day closing.");

        Status = DailyCashSessionStatus.Open;
        ApprovedByUserId = ownerUserId;
        ApprovedByDeviceId = AttributionNormalizer.Normalize(deviceId);
        ApprovedAt = rejectedAt;
        ApprovalNotes = normalizedReason;
        ClosedAt = null;
    }

    public void Reopen(
        Guid ownerUserId,
        DateTimeOffset reopenedAt,
        string? reason,
        string? deviceId = null)
    {
        if (Status != DailyCashSessionStatus.Closed)
        {
            throw new DomainValidationException(
                "cash_session_not_closed",
                $"Only a Closed day session can be reopened (current status: '{Status}').");
        }

        if (ownerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_owner_user_id", "Owner user ID is required.");

        var normalizedReason = FinancialAccount.NormalizeOptional(reason, CashLimits.MaxReasonLength, "invalid_reopen_reason", "Reopen reason");
        if (string.IsNullOrWhiteSpace(normalizedReason))
            throw new DomainValidationException("reopen_reason_required", "A reason is required to reopen a closed day.");

        Status = DailyCashSessionStatus.Open;
        ReopenCount += 1;
        LastReopenedByUserId = ownerUserId;
        LastReopenedByDeviceId = AttributionNormalizer.Normalize(deviceId);
        LastReopenedAt = reopenedAt;
        LastReopenReason = normalizedReason;
        ClosedAt = null;
    }

    private static decimal ValidateNonNegative2dp(decimal amount, string code, string label)
    {
        if (decimal.Round(amount, 2) != amount || amount < 0m || amount > CashLimits.MaxAmount)
            throw new DomainValidationException(code, $"{label} must be non-negative with at most 2 decimal places.");
        return Money.Round2(amount);
    }

    private static decimal ValidateExact2dp(decimal amount, string code, string label)
    {
        if (decimal.Round(amount, 2) != amount || Math.Abs(amount) > CashLimits.MaxAmount)
            throw new DomainValidationException(code, $"{label} must have at most 2 decimal places and stay within numeric(18,2).");
        return Money.Round2(amount);
    }
}
