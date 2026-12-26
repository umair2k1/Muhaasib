using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class CustomerUdhaariConfiguration : IEntityTypeConfiguration<CustomerUdhaari>
{
    public void Configure(EntityTypeBuilder<CustomerUdhaari> builder)
    {
        builder.ToTable("customer_udhaari", t =>
        {
            t.HasCheckConstraint("ck_customer_udhaari_amount", "amount > 0");
            t.HasCheckConstraint(
                "ck_customer_udhaari_type",
                "udhaari_type IN ('UnitemizedCredit', 'CashGiven')");
            t.HasCheckConstraint(
                "ck_customer_udhaari_payment_account_consistency",
                "(udhaari_type = 'CashGiven' AND payment_account_id IS NOT NULL AND payment_mode IS NOT NULL) OR (udhaari_type = 'UnitemizedCredit' AND payment_account_id IS NULL AND payment_mode IS NULL)");
            t.HasCheckConstraint(
                "ck_customer_udhaari_due_date",
                "due_date IS NULL OR due_date >= entry_date");
        });

        builder.HasKey(u => u.Id);

        builder.Property(u => u.Id).HasColumnName("id");
        builder.Property(u => u.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(u => u.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(u => u.CustomerId).HasColumnName("customer_id").IsRequired();
        builder.Property(u => u.UdhaariNumber).HasColumnName("udhaari_number").HasMaxLength(CustomerUdhaari.MaxUdhaariNumberLength).IsRequired();
        builder.Property(u => u.UdhaariType).HasColumnName("udhaari_type").HasMaxLength(32).IsRequired();
        builder.Property(u => u.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(u => u.EntryDate).HasColumnName("entry_date").IsRequired();
        builder.Property(u => u.DueDate).HasColumnName("due_date");
        builder.Property(u => u.Notes).HasColumnName("notes").HasMaxLength(CustomerUdhaari.MaxNotesLength).IsRequired();
        builder.Property(u => u.Reference).HasColumnName("reference").HasMaxLength(CustomerUdhaari.MaxReferenceLength);
        builder.Property(u => u.PaymentMode).HasColumnName("payment_mode").HasMaxLength(CustomerUdhaari.MaxPaymentModeLength);
        builder.Property(u => u.PaymentAccountId).HasColumnName("payment_account_id");
        builder.Property(u => u.ApprovalRequestId).HasColumnName("approval_request_id");
        builder.Property(u => u.CreditLimitApprovalOverride).HasColumnName("credit_limit_approval_override").HasDefaultValue(false).IsRequired();
        builder.Property(u => u.CreatedBy).HasColumnName("created_by").IsRequired();
        builder.Property(u => u.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(u => u.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(u => u.OperationId).HasColumnName("operation_id").HasMaxLength(128);
        builder.Property(u => u.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(128);

        builder.HasIndex(u => new { u.TenantId, u.UdhaariNumber })
            .HasDatabaseName("ux_customer_udhaari_number")
            .IsUnique();

        builder.HasIndex(u => new { u.TenantId, u.ApprovalRequestId })
            .HasDatabaseName("ux_customer_udhaari_approval_req")
            .HasFilter("approval_request_id IS NOT NULL")
            .IsUnique();

        builder.HasIndex(u => new { u.TenantId, u.OperationId })
            .HasDatabaseName("ux_customer_udhaari_operation_id")
            .HasFilter("operation_id IS NOT NULL")
            .IsUnique();

        builder.HasIndex(u => new { u.TenantId, u.CustomerId, u.EntryDate })
            .HasDatabaseName("ix_customer_udhaari_customer");

        builder.HasIndex(u => new { u.TenantId, u.BranchId, u.EntryDate })
            .HasDatabaseName("ix_customer_udhaari_branch_date");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(u => u.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(u => u.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(u => u.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(u => u.PaymentAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApprovalRequest>().WithMany().HasForeignKey(u => u.ApprovalRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(u => u.CreatedBy).OnDelete(DeleteBehavior.Restrict);
    }
}
