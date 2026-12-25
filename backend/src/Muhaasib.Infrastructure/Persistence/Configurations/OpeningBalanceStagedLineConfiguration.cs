using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.OpeningBalances;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class OpeningBalanceStagedLineConfiguration : IEntityTypeConfiguration<OpeningBalanceStagedLine>
{
    public void Configure(EntityTypeBuilder<OpeningBalanceStagedLine> builder)
    {
        builder.ToTable("opening_balance_staged_lines", t =>
        {
            t.HasCheckConstraint(
                "ck_opening_balance_staged_lines_values",
                "line_number > 0 AND amount >= 0 AND (quantity IS NULL OR quantity >= 0) AND (unit_cost IS NULL OR unit_cost >= 0)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.BatchId).HasColumnName("batch_id").IsRequired();
        builder.Property(x => x.LineNumber).HasColumnName("line_number").IsRequired();
        builder.Property(x => x.ExternalRef).HasColumnName("external_ref").HasMaxLength(OpeningBalanceLimits.MaxRefLength);
        builder.Property(x => x.EntityKey).HasColumnName("entity_key").HasMaxLength(OpeningBalanceLimits.MaxEntityKeyLength);
        builder.Property(x => x.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.Quantity).HasColumnName("quantity").HasPrecision(18, 3);
        builder.Property(x => x.UnitCost).HasColumnName("unit_cost").HasPrecision(18, 2);
        builder.Property(x => x.NormalizedDataJson).HasColumnName("normalized_data_json").HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb").IsRequired();
        builder.Property(x => x.IsValid).HasColumnName("is_valid").IsRequired();
        builder.Property(x => x.IsDuplicate).HasColumnName("is_duplicate").IsRequired();
        builder.Property(x => x.ValidationErrorsJson).HasColumnName("validation_errors_json").HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb").IsRequired();
        builder.Property(x => x.PostedRefType).HasColumnName("posted_ref_type").HasMaxLength(64);
        builder.Property(x => x.PostedRefId).HasColumnName("posted_ref_id").HasMaxLength(OpeningBalanceLimits.MaxRefLength);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.BatchId, x.LineNumber })
            .IsUnique()
            .HasDatabaseName("ux_opening_balance_staged_lines_batch_line");
        builder.HasIndex(x => new { x.TenantId, x.EntityKey })
            .HasFilter("entity_key IS NOT NULL")
            .HasDatabaseName("ix_opening_balance_staged_lines_entity_key");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OpeningBalanceBatch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
    }
}
