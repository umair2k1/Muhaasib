using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class PaymentReminderConfiguration : IEntityTypeConfiguration<PaymentReminder>
{
    public void Configure(EntityTypeBuilder<PaymentReminder> builder)
    {
        builder.ToTable("payment_reminders", t =>
        {
            t.HasCheckConstraint("ck_payment_reminders_channel", "channel IN ('WHATSAPP', 'SMS')");
            t.HasCheckConstraint("ck_payment_reminders_amount_due", "amount_due_snapshot >= 0");
            t.HasCheckConstraint("ck_payment_reminders_single_target", "NOT (sale_id IS NOT NULL AND customer_udhaari_id IS NOT NULL)");
        });

        builder.HasKey(r => r.Id);

        builder.Property(r => r.Id)
            .HasColumnName("id");

        builder.Property(r => r.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(r => r.CustomerId)
            .HasColumnName("customer_id")
            .IsRequired();

        builder.Property(r => r.BranchId)
            .HasColumnName("branch_id");

        builder.Property(r => r.SaleId)
            .HasColumnName("sale_id");

        builder.Property(r => r.CustomerUdhaariId)
            .HasColumnName("customer_udhaari_id");

        builder.Property(r => r.Channel)
            .HasColumnName("channel")
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(r => r.AmountDueSnapshot)
            .HasColumnName("amount_due_snapshot")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(r => r.DueDateSnapshot)
            .HasColumnName("due_date_snapshot");

        builder.Property(r => r.Notes)
            .HasColumnName("notes")
            .HasMaxLength(PaymentReminder.MaxNotesLength);

        builder.Property(r => r.SentByUserId)
            .HasColumnName("sent_by_user_id")
            .IsRequired();

        builder.Property(r => r.SentAt)
            .HasColumnName("sent_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(r => r.SentDate)
            .HasColumnName("sent_date")
            .IsRequired();

        builder.Property(r => r.DeviceId)
            .HasColumnName("device_id")
            .HasMaxLength(128);

        builder.Property(r => r.OperationId)
            .HasColumnName("operation_id")
            .HasMaxLength(128);

        builder.Property(r => r.IdempotencyKey)
            .HasColumnName("idempotency_key")
            .HasMaxLength(128);

        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(r => r.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(r => r.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Sale>()
            .WithMany()
            .HasForeignKey(r => r.SaleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<CustomerUdhaari>()
            .WithMany()
            .HasForeignKey(r => r.CustomerUdhaariId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(r => r.SentByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => new { r.TenantId, r.CustomerId, r.SentAt })
            .HasDatabaseName("ix_payrem_tenant_customer_sent_at");

        builder.HasIndex(r => new { r.TenantId, r.SaleId, r.SentAt })
            .HasFilter("sale_id IS NOT NULL")
            .HasDatabaseName("ix_payrem_tenant_sale_sent_at");

        builder.HasIndex(r => new { r.TenantId, r.CustomerUdhaariId, r.SentAt })
            .HasFilter("customer_udhaari_id IS NOT NULL")
            .HasDatabaseName("ix_payrem_tenant_udhaari_sent_at");

        builder.HasIndex(r => new { r.TenantId, r.CustomerId, r.SentByUserId, r.IdempotencyKey })
            .IsUnique()
            .HasFilter("idempotency_key IS NOT NULL")
            .HasDatabaseName("ix_payrem_customer_idem");
    }
}
