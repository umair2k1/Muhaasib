using System.Text.RegularExpressions;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Sales;

public static class PaymentVerificationStatus
{
    public const string PendingVerification = "PendingVerification";
    public const string Verified = "Verified";
    public const string Mismatch = "Mismatch";
    public const string Reversed = "Reversed";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        PendingVerification,
        Verified,
        Mismatch,
        Reversed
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
/// Tracks reconciliation of offline-captured UPI/card payments (req §17.7).
/// Syncing a transaction (<c>SYNCED</c>) never implies payment settlement (<c>VERIFIED</c>);
/// funds remain in <c>PendingVerificationClearing</c> until verified against merchant evidence.
/// </summary>
public partial class PaymentVerification
{
    public const int MaxReferenceLength = 128;
    public const int MaxMaskedDetailsLength = 128;
    public const int MaxEvidenceLength = 1000;
    public const int MaxReasonLength = 1000;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid CustomerPaymentId { get; private set; }
    public Guid SaleId { get; private set; }
    public string PaymentMode { get; private set; } = default!;
    public decimal Amount { get; private set; }
    public Guid ClearingAccountId { get; private set; }
    public Guid? SettlementAccountId { get; private set; }
    public string? PaymentReference { get; private set; }
    public string? MaskedPayerDetails { get; private set; }
    public string Status { get; private set; } = PaymentVerificationStatus.PendingVerification;
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public Guid RecordedByUserId { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; }
    public string? VerificationEvidence { get; private set; }
    public decimal? VerifiedAmount { get; private set; }
    public string? MismatchReason { get; private set; }
    public Guid? VerifiedByUserId { get; private set; }
    public DateTimeOffset? VerifiedAt { get; private set; }
    public Guid? SettlementTransferId { get; private set; }
    public Guid? ExceptionApprovalRequestId { get; private set; }
    public uint RowVersion { get; private set; }

    private PaymentVerification() { }

    public static bool IsElectronicPaymentMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode)) return false;
        var trimmed = mode.Trim();
        return string.Equals(trimmed, Sales.PaymentMode.UPI, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, Sales.PaymentMode.Card, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, Sales.PaymentMode.DebitCard, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, Sales.PaymentMode.CreditCard, StringComparison.OrdinalIgnoreCase);
    }

    public static string? ValidateAndNormalizeReference(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        var trimmed = reference.Trim();
        if (trimmed.Length > MaxReferenceLength)
            throw new DomainValidationException("invalid_payment_reference", $"Payment reference must not exceed {MaxReferenceLength} characters.");
        return trimmed;
    }

    public static string? ValidateAndNormalizeMaskedDetails(string? details)
    {
        if (string.IsNullOrWhiteSpace(details)) return null;
        var trimmed = details.Trim();
        if (trimmed.Length > MaxMaskedDetailsLength)
            throw new DomainValidationException("invalid_masked_payer_details", $"Masked payer details must not exceed {MaxMaskedDetailsLength} characters.");

        // Guard req §20.4 / security rule: reject unmasked 12-19 digit card PANs anywhere in the text (allowing spaces/hyphens).
        if (UnmaskedPanDigitsRegex().IsMatch(trimmed))
            throw new DomainValidationException(
                "unmasked_card_pan_rejected",
                "Unmasked card numbers are not permitted. Store only masked payer details or last 4 digits.");

        return trimmed;
    }

    public static PaymentVerification CreatePending(
        Guid tenantId,
        Guid branchId,
        Guid customerPaymentId,
        Guid saleId,
        string paymentMode,
        decimal amount,
        Guid clearingAccountId,
        Guid recordedByUserId,
        DateTimeOffset recordedAt,
        string? paymentReference = null,
        string? maskedPayerDetails = null,
        string? deviceId = null,
        string? operationId = null)
    {
        if (tenantId == Guid.Empty) throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (branchId == Guid.Empty) throw new DomainValidationException("invalid_branch_id", "Branch ID is required.");
        if (customerPaymentId == Guid.Empty) throw new DomainValidationException("invalid_payment_id", "Customer payment ID is required.");
        if (saleId == Guid.Empty) throw new DomainValidationException("invalid_sale_id", "Sale ID is required.");
        if (clearingAccountId == Guid.Empty) throw new DomainValidationException("invalid_payment_account_id", "Clearing account ID is required.");
        if (recordedByUserId == Guid.Empty) throw new DomainValidationException("invalid_user_id", "Recording user ID is required.");
        if (amount <= 0m) throw new DomainValidationException("invalid_payment_amount", "Payment amount must be positive.");
        if (!IsElectronicPaymentMode(paymentMode))
            throw new DomainValidationException("invalid_payment_verification_mode", $"Payment mode '{paymentMode}' does not require electronic payment verification.");

        return new PaymentVerification
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            CustomerPaymentId = customerPaymentId,
            SaleId = saleId,
            PaymentMode = Sales.PaymentMode.Normalize(paymentMode),
            Amount = Money.Round2(amount),
            ClearingAccountId = clearingAccountId,
            PaymentReference = ValidateAndNormalizeReference(paymentReference),
            MaskedPayerDetails = ValidateAndNormalizeMaskedDetails(maskedPayerDetails),
            Status = PaymentVerificationStatus.PendingVerification,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            RecordedByUserId = recordedByUserId,
            RecordedAt = recordedAt
        };
    }

    public static PaymentVerification Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        Guid customerPaymentId,
        Guid saleId,
        string paymentMode,
        decimal amount,
        Guid clearingAccountId,
        Guid? settlementAccountId,
        string? paymentReference,
        string? maskedPayerDetails,
        string status,
        string? deviceId,
        string? operationId,
        Guid recordedByUserId,
        DateTimeOffset recordedAt,
        string? verificationEvidence,
        decimal? verifiedAmount,
        string? mismatchReason,
        Guid? verifiedByUserId,
        DateTimeOffset? verifiedAt,
        Guid? settlementTransferId,
        Guid? exceptionApprovalRequestId)
    {
        if (!PaymentVerificationStatus.TryNormalize(status, out var canonicalStatus))
            throw new DomainValidationException("invalid_payment_verification_status", $"Unknown payment verification status '{status}'.");

        return new PaymentVerification
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            CustomerPaymentId = customerPaymentId,
            SaleId = saleId,
            PaymentMode = Sales.PaymentMode.Normalize(paymentMode),
            Amount = amount,
            ClearingAccountId = clearingAccountId,
            SettlementAccountId = settlementAccountId,
            PaymentReference = paymentReference,
            MaskedPayerDetails = maskedPayerDetails,
            Status = canonicalStatus,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            RecordedByUserId = recordedByUserId,
            RecordedAt = recordedAt,
            VerificationEvidence = verificationEvidence,
            VerifiedAmount = verifiedAmount,
            MismatchReason = mismatchReason,
            VerifiedByUserId = verifiedByUserId,
            VerifiedAt = verifiedAt,
            SettlementTransferId = settlementTransferId,
            ExceptionApprovalRequestId = exceptionApprovalRequestId
        };
    }

    public void Verify(
        Guid verifierUserId,
        Guid settlementAccountId,
        Guid settlementTransferId,
        string evidence,
        DateTimeOffset verifiedAt,
        string? paymentReference = null)
    {
        if (Status != PaymentVerificationStatus.PendingVerification
            && Status != PaymentVerificationStatus.Mismatch)
        {
            throw new DomainValidationException(
                "payment_verification_not_pending",
                $"Payment verification in status '{Status}' cannot be verified.");
        }
        if (SettlementTransferId.HasValue)
            throw new DomainValidationException(
                "payment_verification_not_pending",
                "Payment verification already has a settlement transfer.");
        if (verifierUserId == Guid.Empty) throw new DomainValidationException("invalid_user_id", "Verifier user ID is required.");
        if (settlementAccountId == Guid.Empty) throw new DomainValidationException("invalid_payment_account_id", "Settlement account ID is required.");
        if (settlementTransferId == Guid.Empty) throw new DomainValidationException("invalid_internal_transfer", "Settlement transfer ID is required.");

        var normalizedEvidence = NormalizeRequired(evidence, MaxEvidenceLength, "verification_evidence_required", "Verification evidence");
        var normalizedRef = paymentReference is null ? PaymentReference : ValidateAndNormalizeReference(paymentReference);

        Status = PaymentVerificationStatus.Verified;
        SettlementAccountId = settlementAccountId;
        SettlementTransferId = settlementTransferId;
        VerifiedAmount = Amount;
        VerificationEvidence = normalizedEvidence;
        PaymentReference = normalizedRef;
        VerifiedByUserId = verifierUserId;
        VerifiedAt = verifiedAt;
        MismatchReason = null;
    }

    public void FlagException(
        Guid reviewerUserId,
        string exceptionStatus,
        string reason,
        string evidence,
        decimal? actualSettledAmount,
        Guid exceptionApprovalRequestId,
        DateTimeOffset reviewedAt)
    {
        var isReversedAfterVerify = Status == PaymentVerificationStatus.Verified
            && string.Equals(exceptionStatus, PaymentVerificationStatus.Reversed, StringComparison.OrdinalIgnoreCase);
        if (!isReversedAfterVerify
            && Status != PaymentVerificationStatus.PendingVerification
            && Status != PaymentVerificationStatus.Mismatch)
        {
            throw new DomainValidationException(
                "payment_verification_not_pending",
                $"Payment verification in status '{Status}' cannot be flagged as an exception.");
        }
        if (!isReversedAfterVerify && SettlementTransferId.HasValue)
            throw new DomainValidationException(
                "payment_verification_not_pending",
                "Payment verification already has a settlement transfer.");
        if (reviewerUserId == Guid.Empty) throw new DomainValidationException("invalid_user_id", "Reviewer user ID is required.");
        if (exceptionApprovalRequestId == Guid.Empty)
            throw new DomainValidationException("invalid_approval_record", "Exception approval request ID is required.");

        if (!string.Equals(exceptionStatus, PaymentVerificationStatus.Mismatch, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(exceptionStatus, PaymentVerificationStatus.Reversed, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainValidationException(
                "invalid_payment_verification_status",
                "Exception status must be 'Mismatch' or 'Reversed'.");
        }

        if (actualSettledAmount.HasValue && (actualSettledAmount.Value < 0m || actualSettledAmount.Value > Amount))
        {
            throw new DomainValidationException(
                "invalid_verified_amount",
                "Actual settled amount must be between 0 and the recorded payment amount.");
        }

        var normalizedReason = NormalizeRequired(reason, MaxReasonLength, "mismatch_reason_required", "Mismatch/reversal reason");
        var normalizedEvidence = NormalizeRequired(evidence, MaxEvidenceLength, "verification_evidence_required", "Verification evidence");

        Status = string.Equals(exceptionStatus, PaymentVerificationStatus.Reversed, StringComparison.OrdinalIgnoreCase)
            ? PaymentVerificationStatus.Reversed
            : PaymentVerificationStatus.Mismatch;
        MismatchReason = normalizedReason;
        VerificationEvidence = normalizedEvidence;
        VerifiedAmount = actualSettledAmount.HasValue ? Money.Round2(actualSettledAmount.Value) : null;
        ExceptionApprovalRequestId = exceptionApprovalRequestId;
        if (!isReversedAfterVerify)
        {
            VerifiedByUserId = reviewerUserId;
            VerifiedAt = reviewedAt;
        }
    }

    private void EnsurePending()
    {
        if (Status != PaymentVerificationStatus.PendingVerification)
            throw new DomainValidationException(
                "payment_verification_not_pending",
                $"Payment verification is already in status '{Status}'.");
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

    [GeneratedRegex(@"(?<!\d)\d(?:[\s\-]*\d){11,18}(?!\d)")]
    private static partial Regex UnmaskedPanDigitsRegex();
}
