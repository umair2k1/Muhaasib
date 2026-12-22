using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class WasooliAssignmentConfiguration : IEntityTypeConfiguration<WasooliAssignment>
{
    public void Configure(EntityTypeBuilder<WasooliAssignment> builder)
    {
        builder.ToTable("wasooli_assignments", t =>
        {
            t.HasCheckConstraint(
                "ck_wasooli_assignments_status",
                "status IN ('Active', 'Completed', 'Cancelled')");
            t.HasCheckConstraint(
                "ck_wasooli_assignments_target_amount",
                "target_amount IS NULL OR target_amount > 0");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.WorkerUserId).HasColumnName("worker_user_id").IsRequired();
        builder.Property(x => x.CustomerId).HasColumnName("customer_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id");
        builder.Property(x => x.TargetAmount).HasColumnName("target_amount").HasPrecision(18, 2);
        builder.Property(x => x.DueDate).HasColumnName("due_date");
        builder.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(WasooliAssignment.MaxNotesLength);
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(x => x.AssignedByUserId).HasColumnName("assigned_by_user_id").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.CompletedAt).HasColumnName("completed_at");
        builder.Property(x => x.CancelledAt).HasColumnName("cancelled_at");
        builder.Property(x => x.CancelledByUserId).HasColumnName("cancelled_by_user_id");
        builder.Property(x => x.CancelReason).HasColumnName("cancel_reason").HasMaxLength(WasooliAssignment.MaxCancelReasonLength);
        builder.Property(x => x.RowVersion).HasColumnName("xmin").IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.WorkerUserId, x.Status })
            .HasDatabaseName("ix_wasooli_assignments_tenant_worker_status");
        builder.HasIndex(x => new { x.TenantId, x.CustomerId, x.Status })
            .HasDatabaseName("ix_wasooli_assignments_tenant_customer_status");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.WorkerUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.AssignedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CancelledByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
