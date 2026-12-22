using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class EmployeeAdvanceConfiguration : IEntityTypeConfiguration<EmployeeAdvance>
{
    public void Configure(EntityTypeBuilder<EmployeeAdvance> builder)
    {
        builder.ToTable("employee_advances", t =>
        {
            t.HasCheckConstraint(
                "ck_employee_advances_type",
                "advance_type IN ('SalaryAdvance', 'EmployeeLoan')");
            t.HasCheckConstraint(
                "ck_employee_advances_status",
                "status IN ('Approved', 'Disbursed', 'Settled', 'Cancelled')");
            t.HasCheckConstraint(
                "ck_employee_advances_principal_amount",
                "principal_amount > 0");
            t.HasCheckConstraint(
                "ck_employee_advances_disbursement_payment_mode",
                "disbursement_payment_mode IS NULL OR disbursement_payment_mode IN ('Cash', 'UPI', 'BankTransfer', 'Cheque')");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.EmployeeUserId).HasColumnName("employee_user_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id");
        builder.Property(x => x.AdvanceType).HasColumnName("advance_type").HasMaxLength(32).IsRequired();
        builder.Property(x => x.PrincipalAmount).HasColumnName("principal_amount").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.AdvanceDate).HasColumnName("advance_date").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(EmployeeAdvanceLimits.MaxNotesLength);
        builder.Property(x => x.CreatedByUserId).HasColumnName("created_by_user_id").IsRequired();
        builder.Property(x => x.CreatedByDeviceId).HasColumnName("created_by_device_id").HasMaxLength(EmployeeAdvanceLimits.MaxDeviceIdLength);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.ApprovedByUserId).HasColumnName("approved_by_user_id").IsRequired();
        builder.Property(x => x.ApprovedByDeviceId).HasColumnName("approved_by_device_id").HasMaxLength(EmployeeAdvanceLimits.MaxDeviceIdLength);
        builder.Property(x => x.ApprovedAt).HasColumnName("approved_at").IsRequired();
        builder.Property(x => x.DisbursedByUserId).HasColumnName("disbursed_by_user_id");
        builder.Property(x => x.DisbursedByDeviceId).HasColumnName("disbursed_by_device_id").HasMaxLength(EmployeeAdvanceLimits.MaxDeviceIdLength);
        builder.Property(x => x.DisbursedAt).HasColumnName("disbursed_at");
        builder.Property(x => x.DisbursementDate).HasColumnName("disbursement_date");
        builder.Property(x => x.DisbursementPaymentMode).HasColumnName("disbursement_payment_mode").HasMaxLength(32);
        builder.Property(x => x.DisbursementPaymentAccountId).HasColumnName("disbursement_payment_account_id");
        builder.Property(x => x.DisbursementReference).HasColumnName("disbursement_reference").HasMaxLength(EmployeeAdvanceLimits.MaxReferenceLength);
        builder.Property(x => x.SettledAt).HasColumnName("settled_at");
        builder.Property(x => x.CancelledByUserId).HasColumnName("cancelled_by_user_id");
        builder.Property(x => x.CancelledByDeviceId).HasColumnName("cancelled_by_device_id").HasMaxLength(EmployeeAdvanceLimits.MaxDeviceIdLength);
        builder.Property(x => x.CancelledAt).HasColumnName("cancelled_at");
        builder.Property(x => x.CancelReason).HasColumnName("cancel_reason").HasMaxLength(EmployeeAdvanceLimits.MaxReasonLength);
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.RowVersion).HasColumnName("xmin").IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.EmployeeUserId, x.Status })
            .HasDatabaseName("ix_employee_advances_tenant_employee_status");
        builder.HasIndex(x => new { x.TenantId, x.BranchId, x.AdvanceDate })
            .HasDatabaseName("ix_employee_advances_tenant_branch_date");
        builder.HasIndex(x => new { x.TenantId, x.Status, x.AdvanceDate })
            .HasDatabaseName("ix_employee_advances_tenant_status_date");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.EmployeeUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.ApprovedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.DisbursedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CancelledByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
