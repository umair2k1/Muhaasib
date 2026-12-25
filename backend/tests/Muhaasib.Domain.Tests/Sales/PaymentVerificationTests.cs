using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;
using Xunit;

namespace Muhaasib.Domain.Tests.Sales;

public class PaymentVerificationTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid PaymentId = Guid.NewGuid();
    private static readonly Guid SaleId = Guid.NewGuid();
    private static readonly Guid ClearingId = Guid.NewGuid();
    private static readonly Guid SettlementId = Guid.NewGuid();
    private static readonly Guid TransferId = Guid.NewGuid();
    private static readonly Guid ApprovalId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("UPI", true)]
    [InlineData("Card", true)]
    [InlineData("DebitCard", true)]
    [InlineData("CreditCard", true)]
    [InlineData("Cash", false)]
    [InlineData("Credit", false)]
    [InlineData("SavingsRedemption", false)]
    public void IsElectronicPaymentMode_MatchesExpectedModes(string mode, bool expected)
    {
        Assert.Equal(expected, PaymentVerification.IsElectronicPaymentMode(mode));
    }

    [Theory]
    [InlineData("4111111111111111")]
    [InlineData("4111 1111 1111 1111")]
    [InlineData("4111-1111-1111-1111")]
    [InlineData("123456789012")]
    public void CreatePending_UnmaskedCardPan_Rejected(string rawPan)
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            PaymentVerification.CreatePending(
                TenantId, BranchId, PaymentId, SaleId, PaymentMode.DebitCard, 500m,
                ClearingId, UserId, Now, paymentReference: "RRN-12345", maskedPayerDetails: rawPan));

        Assert.Equal("unmasked_card_pan_rejected", ex.Code);
    }

    [Fact]
    public void CreatePending_Verify_TransitionsAndPreservesAuditFields()
    {
        var pv = PaymentVerification.CreatePending(
            TenantId, BranchId, PaymentId, SaleId, PaymentMode.UPI, 1250.50m,
            ClearingId, UserId, Now, paymentReference: "UTR412345678901", maskedPayerDetails: "amit***@okaxis",
            deviceId: "dev-1", operationId: "op-1");

        Assert.Equal(PaymentVerificationStatus.PendingVerification, pv.Status);
        Assert.Equal(1250.50m, pv.Amount);

        pv.Verify(UserId, SettlementId, TransferId, "PhonePe Business batch #42", Now.AddHours(1));

        Assert.Equal(PaymentVerificationStatus.Verified, pv.Status);
        Assert.Equal(1250.50m, pv.VerifiedAmount);
        Assert.Equal(SettlementId, pv.SettlementAccountId);
        Assert.Equal(TransferId, pv.SettlementTransferId);
        Assert.Equal("PhonePe Business batch #42", pv.VerificationEvidence);

        var ex = Assert.Throws<DomainValidationException>(() =>
            pv.Verify(UserId, SettlementId, TransferId, "duplicate", Now.AddHours(2)));
        Assert.Equal("payment_verification_not_pending", ex.Code);
    }

    [Fact]
    public void FlagException_Mismatch_RecordsReasonAndApprovalLink()
    {
        var pv = PaymentVerification.CreatePending(
            TenantId, BranchId, PaymentId, SaleId, PaymentMode.CreditCard, 2000m,
            ClearingId, UserId, Now, paymentReference: "APPR-999", maskedPayerDetails: "**** 4242");

        pv.FlagException(
            UserId,
            PaymentVerificationStatus.Mismatch,
            "Batch settled short by Rs. 200",
            "HDFC POS batch #19",
            1800m,
            ApprovalId,
            Now.AddHours(2));

        Assert.Equal(PaymentVerificationStatus.Mismatch, pv.Status);
        Assert.Equal(1800m, pv.VerifiedAmount);
        Assert.Equal("Batch settled short by Rs. 200", pv.MismatchReason);
        Assert.Equal(ApprovalId, pv.ExceptionApprovalRequestId);
    }

    [Fact]
    public void FlagException_ActualAmountExceedsRecorded_Throws()
    {
        var pv = PaymentVerification.CreatePending(
            TenantId, BranchId, PaymentId, SaleId, PaymentMode.UPI, 500m, ClearingId, UserId, Now);

        var ex = Assert.Throws<DomainValidationException>(() =>
            pv.FlagException(UserId, PaymentVerificationStatus.Mismatch, "over", "bank stmt", 600m, ApprovalId, Now));

        Assert.Equal("invalid_verified_amount", ex.Code);
    }

    [Fact]
    public void CreatePending_CashMode_Throws()
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            PaymentVerification.CreatePending(
                TenantId, BranchId, PaymentId, SaleId, PaymentMode.Cash, 500m, ClearingId, UserId, Now));

        Assert.Equal("invalid_payment_verification_mode", ex.Code);
    }

    [Theory]
    [InlineData("CARD 4111 1111 1111 1111")]
    [InlineData("VISA: 4111-1111-1111-1111")]
    public void ValidateAndNormalizeMaskedDetails_PrefixedUnmaskedPan_Throws(string details)
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            PaymentVerification.ValidateAndNormalizeMaskedDetails(details));

        Assert.Equal("unmasked_card_pan_rejected", ex.Code);
    }

    [Fact]
    public void Verify_AfterMismatchFlag_SucceedsWhenNoSettlementTransferExists()
    {
        var pv = PaymentVerification.CreatePending(
            TenantId, BranchId, PaymentId, SaleId, PaymentMode.Card, 2000m, ClearingId, UserId, Now);
        pv.FlagException(UserId, PaymentVerificationStatus.Mismatch, new string('x', 700), "Batch #1", 1800m, ApprovalId, Now.AddHours(1));

        var transferId = Guid.NewGuid();
        var settlementId = Guid.NewGuid();
        pv.Verify(UserId, settlementId, transferId, "Settled in full on next batch", Now.AddHours(2), new string('R', 125));

        Assert.Equal(PaymentVerificationStatus.Verified, pv.Status);
        Assert.Equal(transferId, pv.SettlementTransferId);
        Assert.Equal(2000m, pv.VerifiedAmount);
        Assert.Equal(125, pv.PaymentReference!.Length);
    }
}
