using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.OpeningBalances;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class OpeningBalanceMigrationSessionConfiguration : IEntityTypeConfiguration<OpeningBalanceMigrationSession>
{
    public void Configure(EntityTypeBuilder<OpeningBalanceMigrationSession> builder)
    {
        builder.ToTable("opening_balance_sessions", t =>
        {
            t.HasCheckConstraint(
                "ck_opening_balance_sessions_status",
                "status IN ('Draft', 'Completed')");
            t.HasCheckConstraint(
                "ck_opening_balance_sessions_signoff",
                "status <> 'Completed' OR (signed_off_by_user_id IS NOT NULL AND signed_off_at IS NOT NULL AND signed_off_by_device_id IS NOT NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.AsOfDate).HasColumnName("as_of_date").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(x => x.ControlTotalsJson).HasColumnName("control_totals_json").HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb").IsRequired();
        builder.Property(x => x.SignedOffByUserId).HasColumnName("signed_off_by_user_id");
        builder.Property(x => x.SignedOffByDeviceId).HasColumnName("signed_off_by_device_id").HasMaxLength(OpeningBalanceLimits.MaxDeviceIdLength);
        builder.Property(x => x.SignedOffAt).HasColumnName("signed_off_at");
        builder.Property(x => x.SignOffNotes).HasColumnName("sign_off_notes").HasMaxLength(OpeningBalanceLimits.MaxNotesLength);
        builder.Property(x => x.CreatedByUserId).HasColumnName("created_by_user_id").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.TenantId)
            .IsUnique()
            .HasDatabaseName("ux_opening_balance_sessions_tenant");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.SignedOffByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
