using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class CategoryAttributeConfiguration : IEntityTypeConfiguration<CategoryAttribute>
{
    public void Configure(EntityTypeBuilder<CategoryAttribute> builder)
    {
        builder.ToTable("category_attributes");

        builder.HasKey(a => a.Id);

        builder.Property(a => a.Id).HasColumnName("id");
        builder.Property(a => a.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(a => a.CategoryId).HasColumnName("category_id").IsRequired();
        builder.Property(a => a.Key).HasColumnName("key").HasMaxLength(64).IsRequired();
        builder.Property(a => a.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
        builder.Property(a => a.DataType).HasColumnName("data_type").HasMaxLength(20).IsRequired();
        builder.Property(a => a.IsRequired).HasColumnName("is_required").HasDefaultValue(false).IsRequired();
        builder.Property(a => a.Unit).HasColumnName("unit").HasMaxLength(30);
        builder.Property(a => a.AllowedValues).HasJsonbStringList("allowed_values");
        builder.Property(a => a.SortOrder).HasColumnName("sort_order").HasDefaultValue(0).IsRequired();
        builder.Property(a => a.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(a => new { a.CategoryId, a.Key })
            .IsUnique()
            .HasDatabaseName("ux_category_attributes_category_key");
    }
}
