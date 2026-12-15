using Microsoft.EntityFrameworkCore;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Data.EntityFramework;

public class ReleaseRadarDbContext : DbContext
{
    public DbSet<ReleaseWatchConfiguration> ReleaseWatchConfigurations { get; set; }
    public DbSet<InventoryWatchConfiguration> InventoryWatchConfigurations { get; set; }

    public DbSet<Release> Releases { get; set; }

    public DbSet<InventoryVersion> InventoryVersions { get; set; }

    public ReleaseRadarDbContext(DbContextOptions<ReleaseRadarDbContext> options)
        : base(options)
    {

    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // The database, not IsNewAsync, is what actually stops duplicate notifications:
        // a scan can race another scan (the worker loop and a manual "scan now" call).
        modelBuilder.Entity<Release>()
            .HasIndex(ev => new { ev.SourceId, ev.Version })
            .IsUnique();

        modelBuilder.Entity<InventoryVersion>()
            .HasIndex(v => new { v.SourceId, v.Name, v.Version })
            .IsUnique();
    }
}
