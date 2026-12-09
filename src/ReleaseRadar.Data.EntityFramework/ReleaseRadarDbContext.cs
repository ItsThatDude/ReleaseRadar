using Microsoft.EntityFrameworkCore;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Data.EntityFramework;

public class ReleaseRadarDbContext : DbContext
{
    public DbSet<ReleaseWatchConfiguration> ReleaseWatchConfigurations { get; set; }
    public DbSet<ReleaseEvent> Releases { get; set; }
    
    public ReleaseRadarDbContext(DbContextOptions<ReleaseRadarDbContext> options)
        : base(options)
    {
        
    }
}