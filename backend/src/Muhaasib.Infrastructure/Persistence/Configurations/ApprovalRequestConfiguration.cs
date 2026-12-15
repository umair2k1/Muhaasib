using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class ApprovalRequestConfiguration : IEntityTypeConfiguration<ApprovalRequest>
{
    public void Configure(EntityTypeBuilder<ApprovalRequest> builder)
    {
        builder.ToTable("approval_requests", t =>
        {
            t.HasCheckConstraint(
                "ck_approval_requests_decision",
                "decision IN ('Pending','Approved','Rejected','Cancelled')");
            t.HasCheckConstraint(
                "ck_approval_requests_decision_evidence",
                "(decision = 'Pending' AND approver_user_id IS NULL AND decided_at IS NULL) OR (decision IN ('Approved','Rejected') AND approver_user_id IS NOT NULL AND decided_at IS NOT NULL) OR (decision = 'Cancelled' AND approver_user_id IS NULL AND decided_at IS NOT NULL)");
            t.HasCheckConstraint(
                "ck_approval_requests_not_self",
                "approver_user_id IS NULL OR approver_user_id <> requester_user_id");
            t.HasCheckConstraint(
                "ck_approval_requests_operation_type",
                "char_length(btrim(operation_type)) > 0");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");

        builder.Property(x => x.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(x => x.BranchId)
            .HasColumnName("branch_id");

        builder.Property(x => x.OperationType)
            .HasColumnName("operation_type")
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(x => x.EntityType)
            .HasColumnName("entity_type")
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(x => x.EntityId)
            .HasColumnName("entity_id")
            .HasMaxLength(100);

        builder.Property(x => x.RequesterUserId)
            .HasColumnName("requester_user_id")
            .IsRequired();

        builder.Property(x => x.RequesterDeviceId)
            .HasColumnName("requester_device_id")
            .HasMaxLength(128);

        builder.Property(x => x.RequestedAt)
            .HasColumnName("requested_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(x => x.RequestedValue)
            .HasColumnName("requested_value")
            .HasPrecision(18, 2);

        builder.Property(x => x.BaselineValue)
            .HasColumnName("baseline_value")
            .HasPrecision(18, 2);

        builder.Property(x => x.RequestReason)
            .HasColumnName("request_reason")
            .HasMaxLength(500);

        builder.Property(x => x.MetadataJson)
            .HasColumnName("metadata")
            .HasColumnType("jsonb");

        builder.Property(x => x.Decision)
            .HasColumnName("decision")
            .HasMaxLength(32)
            .HasDefaultValue(ApprovalDecision.Pending)
            .IsRequired();

        builder.Property(x => x.ApproverUserId)
            .HasColumnName("approver_user_id");

        builder.Property(x => x.ApproverDeviceId)
            .HasColumnName("approver_device_id")
            .HasMaxLength(128);

        builder.Property(x => x.DecidedAt)
            .HasColumnName("decided_at");

        builder.Property(x => x.DecisionComment)
            .HasColumnName("decision_comment")
            .HasMaxLength(500);

        builder.Property(x => x.RowVersion)
            .IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.Decision, x.RequestedAt })
            .HasDatabaseName("ix_approval_requests_tenant_decision_requested");

        builder.HasIndex(x => new { x.TenantId, x.RequesterUserId, x.RequestedAt })
            .HasDatabaseName("ix_approval_requests_tenant_requester_requested");

        builder.HasIndex(x => new { x.TenantId, x.OperationType, x.EntityId })
            .HasDatabaseName("ix_approval_requests_tenant_op_entity");

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(x => x.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => x.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.RequesterUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.ApproverUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
