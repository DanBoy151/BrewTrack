using Microsoft.EntityFrameworkCore;

namespace BrewTrack.Api.Persistence;

/// <summary>
/// The application database. Names are snake_case and tables are singular (Data Model, section 1).
/// Each later module adds its tables here (or in a partial) with its own migration.
/// </summary>
public sealed class BrewTrackDb(DbContextOptions<BrewTrackDb> options) : DbContext(options)
{
    public DbSet<SettingRow> Settings => Set<SettingRow>();

    public DbSet<AuditLogRow> AuditLog => Set<AuditLogRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SettingRow>(e =>
        {
            e.ToTable("setting");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasColumnName("key");
            e.Property(x => x.Value).HasColumnName("value").HasColumnType("jsonb");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            // Maps to the Postgres xmin system column: optimistic concurrency without an extra column.
            e.Property(x => x.Version).IsRowVersion();
        });

        modelBuilder.Entity<AuditLogRow>(e =>
        {
            e.ToTable("audit_log");
            e.HasKey(x => x.Id);
            // By default (not always) so an import can restore the original ids.
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.Property(x => x.Command).IsRequired();
            e.Property(x => x.EntityType).IsRequired();
            e.Property(x => x.Action).IsRequired();
            e.Property(x => x.Before).HasColumnType("jsonb");
            e.Property(x => x.After).HasColumnType("jsonb");
            e.ToTable(t => t.HasCheckConstraint("ck_audit_log_action",
                "action in ('create','update','delete','retire','restore')"));
            e.HasIndex(x => new { x.EntityType, x.EntityId, x.At });
            e.HasIndex(x => x.CommandId);
            e.HasIndex(x => x.At);
        });
    }
}
