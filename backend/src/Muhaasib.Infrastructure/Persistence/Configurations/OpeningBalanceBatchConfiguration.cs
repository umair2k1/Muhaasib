using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.OpeningBalances;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class OpeningBalanceBatchConfiguration : IEntityTypeConfiguration<OpeningBalanceBatch>
{
    public void Configure(EntityTypeBuilder<OpeningBalanceBatch> builder)
    {
        builder.ToTable("opening_balance_batches", t =>
        {
            t.HasCheckConstraint(
                "ck_opening_balance_batches_category",
                "category IN ('Customers', 'Suppliers', 'Savings', 'Inventory', 'ShopCash', 'WorkerCash', 'Bank', 'Upi', 'CardClearing', 'PendingVerificationClearing')");
            t.HasCheckConstraint(
                "ck_opening_balance_batches_format",
                "source_format IN ('Manual', 'Csv', 'Xlsx')");
            t.HasCheckConstraint(
                "ck_opening_balance_batches_status",
                "status IN ('Staged', 'Posted', 'Discarded')");
            t.HasCheckConstraint(
                "ck_opening_balance_batches_counts",
                "total_rows >= 0 AND valid_rows >= 0 AND invalid_rows >= 0 AND duplicate_rows >= 0 AND total_amount >= 0");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.SessionId).HasColumnName("session_id").IsRequired();
        builder.Property(x => x.BatchNumber).HasColumnName("batch_number").HasMaxLength(OpeningBalanceLimits.MaxBatchNumberLength).IsRequired();
        builder.Property(x => x.Category).HasColumnName("category").HasMaxLength(40).IsRequired();
        builder.Property(x => x.SourceFormat).HasColumnName("source_format").HasMaxLength(16).IsRequired();
        builder.Property(x => x.FileName).HasColumnName("file_name").HasMaxLength(OpeningBalanceLimits.MaxFileNameLength);
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(x => x.AsOfDate).HasColumnName("as_of_date").IsRequired();
        builder.Property(x => x.PayloadHash).HasColumnName("payload_hash").HasMaxLength(OpeningBalanceLimits.MaxPayloadHashLength).IsRequired();
        builder.Property(x => x.TotalRows).HasColumnName("total_rows").IsRequired();
        builder.Property(x => x.ValidRows).HasColumnName("valid_rows").IsRequired();
        builder.Property(x => x.InvalidRows).HasColumnName("invalid_rows").IsRequired();
        builder.Property(x => x.DuplicateRows).HasColumnName("duplicate_rows").IsRequired();
        builder.Property(x => x.TotalAmount).HasColumnName("total_amount").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.SubmittedByUserId).HasColumnName("submitted_by_user_id").IsRequired();
        builder.Property(x => x.SubmittedByDeviceId).HasColumnName("submitted_by_device_id").HasMaxLength(OpeningBalanceLimits.MaxDeviceIdLength);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(OpeningBalanceLimits.MaxOperationIdLength);
        builder.Property(x => x.PostedByUserId).HasColumnName("posted_by_user_id");
        builder.Property(x => x.PostedByDeviceId).HasColumnName("posted_by_device_id").HasMaxLength(OpeningBalanceLimits.MaxDeviceIdLength);
        builder.Property(x => x.PostedAt).HasColumnName("posted_at");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.BatchNumber })
            .IsUnique()
            .HasDatabaseName("ux_opening_balance_batches_tenant_number");
        builder.HasIndex(x => new { x.TenantId, x.SessionId, x.Category, x.PayloadHash })
            .HasFilter("status <> 'Discarded'")
            .IsUnique()
            .HasDatabaseName("ux_opening_balance_batches_active_payload");
        builder.HasIndex(x => new { x.TenantId, x.Category, x.Status })
            .HasDatabaseName("ix_opening_balance_batches_tenant_category_status");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OpeningBalanceMigrationSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.SubmittedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.PostedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
