using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class InvoiceNumberRangeConfiguration : IEntityTypeConfiguration<InvoiceNumberRange>
{
    public void Configure(EntityTypeBuilder<InvoiceNumberRange> builder)
    {
        builder.ToTable("invoice_number_ranges", t =>
        {
            t.HasCheckConstraint("ck_invoice_ranges_bounds", "range_start >= 1 AND range_end >= range_start AND next_seq >= range_start AND next_seq <= range_end + 1");
            t.HasCheckConstraint("ck_invoice_ranges_status", "status IN ('Active', 'Exhausted', 'Revoked')");
        });

        builder.HasKey(r => r.Id);

        builder.Property(r => r.Id).HasColumnName("id");
        builder.Property(r => r.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(r => r.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(r => r.DeviceId).HasColumnName("device_id").HasMaxLength(InvoiceNumberRange.MaxDeviceIdLength).IsRequired();
        builder.Property(r => r.SeriesKey).HasColumnName("series_key").HasMaxLength(InvoiceNumberRange.MaxSeriesKeyLength).IsRequired();
        builder.Property(r => r.BranchCode).HasColumnName("branch_code").HasMaxLength(InvoiceNumberRange.MaxBranchCodeLength).IsRequired();
        builder.Property(r => r.FinancialYearLabel).HasColumnName("financial_year_label").HasMaxLength(InvoiceNumberRange.MaxFyLabelLength).IsRequired();
        builder.Property(r => r.RangeStart).HasColumnName("range_start").IsRequired();
        builder.Property(r => r.RangeEnd).HasColumnName("range_end").IsRequired();
        builder.Property(r => r.NextSeq).HasColumnName("next_seq").IsRequired();
        builder.Property(r => r.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(r => r.AllocatedByUserId).HasColumnName("allocated_by_user_id").IsRequired();
        builder.Property(r => r.AllocatedAt).HasColumnName("allocated_at").IsRequired();
        builder.Property(r => r.UpdatedAt).HasColumnName("updated_at").IsRequired();
        builder.Property(r => r.RowVersion).IsRowVersion();

        builder.Ignore(r => r.RemainingCount);

        builder.HasIndex(r => new { r.TenantId, r.BranchId, r.SeriesKey, r.RangeStart })
            .IsUnique()
            .HasDatabaseName("ux_invoice_ranges_series_start");

        builder.HasIndex(r => new { r.TenantId, r.BranchId, r.DeviceId, r.SeriesKey, r.Status })
            .HasDatabaseName("ix_invoice_ranges_device_status");

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(r => r.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
