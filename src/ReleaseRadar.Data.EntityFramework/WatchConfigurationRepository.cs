using Microsoft.EntityFrameworkCore;
using ReleaseRadar.Core.Sources;

namespace ReleaseRadar.Data.EntityFramework;

public class WatchConfigurationRepository : EfCoreRepositoryBase<WatchConfiguration, Guid>
{
    public WatchConfigurationRepository(ReleaseRadarDbContext dbContext)
        : base(dbContext)
    {
    }

    public override Task<List<WatchConfiguration>> GetAllAsync(CancellationToken stoppingToken)
    {
        return DbContext.WatchConfigurations.ToListAsync(stoppingToken);
    }

    public override Task<WatchConfiguration?> GetAsync(Guid id, CancellationToken stoppingToken)
    {
        return DbContext.WatchConfigurations.FirstOrDefaultAsync(x => x.Id == id, stoppingToken);
    }
}