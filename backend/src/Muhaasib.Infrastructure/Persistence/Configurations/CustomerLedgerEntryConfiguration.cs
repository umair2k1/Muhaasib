using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class CustomerLedgerEntryConfiguration : IEntityTypeConfiguration<CustomerLedgerEntry>
{
    public void Configure(EntityTypeBuilder<CustomerLedgerEntry> builder)
    {
        builder.ToTable("customer_ledger_entries");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Id)
            .HasColumnName("id")
            .UseIdentityAlwaysColumn();

        builder.Property(e => e.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(e => e.CustomerId)
            .HasColumnName("customer_id")
            .IsRequired();

        builder.Property(e => e.SaleId)
            .HasColumnName("sale_id");

        builder.Property(e => e.CustomerUdhaariId)
            .HasColumnName("customer_udhaari_id");

        builder.Property(e => e.EntryType)
            .HasColumnName("entry_type")
            .IsRequired();

        builder.Property(e => e.Debit)
            .HasColumnName("debit")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(e => e.Credit)
            .HasColumnName("credit")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(e => e.BranchId)
            .HasColumnName("branch_id");

        builder.Property(e => e.EntryDate)
            .HasColumnName("entry_date")
            .IsRequired();

        builder.Property(e => e.RefId)
            .HasColumnName("ref_id");

        builder.Property(e => e.CreatedAt)
            .HasColumnName("created_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.HasIndex(e => new { e.TenantId, e.CustomerId })
            .HasDatabaseName("ix_custledger_customer");

        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(e => e.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => new { e.TenantId, e.CustomerUdhaariId })
            .HasFilter("customer_udhaari_id IS NOT NULL")
            .HasDatabaseName("ix_custledger_udhaari");

        builder.HasOne<Sale>()
            .WithMany()
            .HasForeignKey(e => e.SaleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<CustomerUdhaari>()
            .WithMany()
            .HasForeignKey(e => e.CustomerUdhaariId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(e => e.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
