using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class PaymentVerificationConfiguration : IEntityTypeConfiguration<PaymentVerification>
{
    public void Configure(EntityTypeBuilder<PaymentVerification> builder)
    {
        builder.ToTable("payment_verifications", t =>
        {
            t.HasCheckConstraint("ck_payment_verifications_amount", "amount > 0");
            t.HasCheckConstraint("ck_payment_verifications_status", "status IN ('PendingVerification', 'Verified', 'Mismatch', 'Reversed')");
            t.HasCheckConstraint("ck_payment_verifications_verified_amount", "verified_amount IS NULL OR (verified_amount >= 0 AND verified_amount <= amount)");
        });

        builder.HasKey(v => v.Id);

        builder.Property(v => v.Id).HasColumnName("id");
        builder.Property(v => v.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(v => v.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(v => v.CustomerPaymentId).HasColumnName("customer_payment_id").IsRequired();
        builder.Property(v => v.SaleId).HasColumnName("sale_id").IsRequired();
        builder.Property(v => v.PaymentMode).HasColumnName("payment_mode").HasMaxLength(32).IsRequired();
        builder.Property(v => v.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(v => v.ClearingAccountId).HasColumnName("clearing_account_id").IsRequired();
        builder.Property(v => v.SettlementAccountId).HasColumnName("settlement_account_id");
        builder.Property(v => v.PaymentReference).HasColumnName("payment_reference").HasMaxLength(PaymentVerification.MaxReferenceLength);
        builder.Property(v => v.MaskedPayerDetails).HasColumnName("masked_payer_details").HasMaxLength(PaymentVerification.MaxMaskedDetailsLength);
        builder.Property(v => v.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(v => v.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(v => v.OperationId).HasColumnName("operation_id").HasMaxLength(128);
        builder.Property(v => v.RecordedByUserId).HasColumnName("recorded_by_user_id").IsRequired();
        builder.Property(v => v.RecordedAt).HasColumnName("recorded_at").IsRequired();
        builder.Property(v => v.VerificationEvidence).HasColumnName("verification_evidence").HasMaxLength(PaymentVerification.MaxEvidenceLength);
        builder.Property(v => v.VerifiedAmount).HasColumnName("verified_amount").HasPrecision(18, 2);
        builder.Property(v => v.MismatchReason).HasColumnName("mismatch_reason").HasMaxLength(PaymentVerification.MaxReasonLength);
        builder.Property(v => v.VerifiedByUserId).HasColumnName("verified_by_user_id");
        builder.Property(v => v.VerifiedAt).HasColumnName("verified_at");
        builder.Property(v => v.SettlementTransferId).HasColumnName("settlement_transfer_id");
        builder.Property(v => v.ExceptionApprovalRequestId).HasColumnName("exception_approval_request_id");
        builder.Property(v => v.RowVersion).IsRowVersion();

        builder.HasIndex(v => new { v.TenantId, v.CustomerPaymentId })
            .IsUnique()
            .HasDatabaseName("ux_payment_verifications_payment");

        builder.HasIndex(v => new { v.TenantId, v.Status, v.RecordedAt })
            .HasDatabaseName("ix_payment_verifications_status");

        builder.HasIndex(v => new { v.TenantId, v.BranchId, v.Status })
            .HasDatabaseName("ix_payment_verifications_branch_status");

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(v => v.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<CustomerPayment>()
            .WithMany()
            .HasForeignKey(v => v.CustomerPaymentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Sale>()
            .WithMany()
            .HasForeignKey(v => v.SaleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<FinancialAccount>()
            .WithMany()
            .HasForeignKey(v => v.ClearingAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<FinancialAccount>()
            .WithMany()
            .HasForeignKey(v => v.SettlementAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<InternalTransfer>()
            .WithMany()
            .HasForeignKey(v => v.SettlementTransferId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
