using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class FinancialAccountConfiguration : IEntityTypeConfiguration<FinancialAccount>
{
    public void Configure(EntityTypeBuilder<FinancialAccount> builder)
    {
        builder.ToTable("financial_accounts", t =>
        {
            t.HasCheckConstraint(
                "ck_financial_accounts_type",
                "account_type IN ('ShopCash', 'WorkerCash', 'Bank', 'Upi', 'CardClearing', 'PendingVerificationClearing', 'SupplierPayables', 'CustomerSavingsLiability')");
            t.HasCheckConstraint(
                "ck_financial_accounts_shop_cash_branch",
                "(account_type <> 'ShopCash') OR (branch_id IS NOT NULL)");
            t.HasCheckConstraint(
                "ck_financial_accounts_worker_cash_user",
                "(account_type = 'WorkerCash' AND owner_user_id IS NOT NULL) OR (account_type <> 'WorkerCash' AND owner_user_id IS NULL)");
            t.HasCheckConstraint(
                "ck_financial_accounts_last4",
                "account_number_last4 IS NULL OR account_number_last4 ~ '^[0-9]{4}$'");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.Code).HasColumnName("code").HasMaxLength(CashLimits.MaxCodeLength).IsRequired();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(CashLimits.MaxNameLength).IsRequired();
        builder.Property(x => x.AccountType).HasColumnName("account_type").HasMaxLength(32).IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id");
        builder.Property(x => x.OwnerUserId).HasColumnName("owner_user_id");
        builder.Property(x => x.BankName).HasColumnName("bank_name").HasMaxLength(CashLimits.MaxBankNameLength);
        builder.Property(x => x.AccountNumberLast4).HasColumnName("account_number_last4").HasMaxLength(CashLimits.MaxLast4Length);
        builder.Property(x => x.UpiVpa).HasColumnName("upi_vpa").HasMaxLength(CashLimits.MaxUpiVpaLength);
        builder.Property(x => x.IsSystem).HasColumnName("is_system").HasDefaultValue(false).IsRequired();
        builder.Property(x => x.IsActive).HasColumnName("is_active").HasDefaultValue(true).IsRequired();
        builder.Property(x => x.CreatedByUserId).HasColumnName("created_by_user_id").IsRequired();
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(CashLimits.MaxDeviceIdLength);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.RowVersion).HasColumnName("xmin").HasColumnType("xid").IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.Code })
            .IsUnique()
            .HasDatabaseName("ux_financial_accounts_tenant_code");
        builder.HasIndex(x => new { x.TenantId, x.BranchId })
            .IsUnique()
            .HasFilter("account_type = 'ShopCash' AND branch_id IS NOT NULL")
            .HasDatabaseName("ux_financial_accounts_shop_cash_branch");
        builder.HasIndex(x => new { x.TenantId, x.OwnerUserId })
            .IsUnique()
            .HasFilter("account_type = 'WorkerCash' AND owner_user_id IS NOT NULL")
            .HasDatabaseName("ux_financial_accounts_worker_cash_user");
        builder.HasIndex(x => new { x.TenantId, x.AccountType, x.IsActive })
            .HasDatabaseName("ix_financial_accounts_tenant_type_active");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
