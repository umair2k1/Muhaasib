using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class WasooliCollectionConfiguration : IEntityTypeConfiguration<WasooliCollection>
{
    public void Configure(EntityTypeBuilder<WasooliCollection> builder)
    {
        builder.ToTable("wasooli_collections", t =>
        {
            t.HasCheckConstraint(
                "ck_wasooli_collections_source",
                "source IN ('WorkerDeclared', 'OwnerDirectEntry')");
            t.HasCheckConstraint(
                "ck_wasooli_collections_amount",
                "amount > 0");
            t.HasCheckConstraint(
                "ck_wasooli_collections_payment_mode",
                "payment_mode IN ('Cash', 'UPI', 'DebitCard', 'CreditCard', 'Card')");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.CustomerAccountPaymentId).HasColumnName("customer_account_payment_id").IsRequired();
        builder.Property(x => x.AssignmentId).HasColumnName("assignment_id");
        builder.Property(x => x.CustomerId).HasColumnName("customer_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(x => x.WorkerUserId).HasColumnName("worker_user_id").IsRequired();
        builder.Property(x => x.EnteredByUserId).HasColumnName("entered_by_user_id").IsRequired();
        builder.Property(x => x.Source).HasColumnName("source").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.PaymentMode).HasColumnName("payment_mode").HasMaxLength(32).IsRequired();
        builder.Property(x => x.CollectionDate).HasColumnName("collection_date").IsRequired();
        builder.Property(x => x.Reference).HasColumnName("reference").HasMaxLength(WasooliCollection.MaxReferenceLength);
        builder.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(WasooliCollection.MaxNotesLength);
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(128);
        builder.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(128);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(x => x.CustomerAccountPaymentId)
            .IsUnique()
            .HasDatabaseName("ux_wasooli_collections_customer_account_payment_id");
        builder.HasIndex(x => new { x.TenantId, x.WorkerUserId, x.CollectionDate })
            .HasDatabaseName("ix_wasooli_collections_tenant_worker_date");
        builder.HasIndex(x => new { x.TenantId, x.CustomerId, x.CollectionDate })
            .HasDatabaseName("ix_wasooli_collections_tenant_customer_date");
        builder.HasIndex(x => new { x.TenantId, x.AssignmentId })
            .HasDatabaseName("ix_wasooli_collections_tenant_assignment");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerAccountPayment>().WithMany().HasForeignKey(x => x.CustomerAccountPaymentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WasooliAssignment>().WithMany().HasForeignKey(x => x.AssignmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.WorkerUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.EnteredByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
