using Microsoft.EntityFrameworkCore;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Data.EntityFramework;

public class ReleaseWatchConfigurationRepository : EfCoreRepositoryBase<ReleaseWatchConfiguration, Guid>
{
    public ReleaseWatchConfigurationRepository(ReleaseRadarDbContext dbContext)
        : base(dbContext)
    {
    }

    public override Task<List<ReleaseWatchConfiguration>> GetAllAsync(CancellationToken stoppingToken)
    {
        return DbContext.ReleaseWatchConfigurations.ToListAsync(stoppingToken);
    }

    public override Task<ReleaseWatchConfiguration?> GetAsync(Guid id, CancellationToken stoppingToken)
    {
        return DbContext.ReleaseWatchConfigurations.FirstOrDefaultAsync(x => x.Id == id, stoppingToken);
    }
}