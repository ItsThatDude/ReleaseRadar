using Microsoft.EntityFrameworkCore;
using Npgsql;
using ReleaseRadar.Core.Sources.Inventory;

namespace ReleaseRadar.Data.EntityFramework;

public class InventoryWatchConfigurationRepository : EfCoreRepositoryBase<InventoryWatchConfiguration, Guid>, IInventoryWatchRepository
{
    public InventoryWatchConfigurationRepository(ReleaseRadarDbContext dbContext)
        : base(dbContext)
    {
    }

    // A watch that arrives without a key gets one here: the key is what the caller addresses the
    // watch by afterwards, and the table cannot hold two watches that have none.
    public override Task<InventoryWatchConfiguration> CreateAsync(InventoryWatchConfiguration watch, CancellationToken stoppingToken)
    {
        if (watch.Id == Guid.Empty)
        {
            watch.Id = Guid.NewGuid();
        }

        return base.CreateAsync(watch, stoppingToken);
    }

    public override Task<List<InventoryWatchConfiguration>> GetAllAsync(CancellationToken stoppingToken)
    {
        return DbContext.InventoryWatchConfigurations.ToListAsync(stoppingToken);
    }

    public override Task<InventoryWatchConfiguration?> GetAsync(Guid id, CancellationToken stoppingToken)
    {
        return DbContext.InventoryWatchConfigurations.FirstOrDefaultAsync(x => x.Id == id, stoppingToken);
    }

    public async Task<bool> IsNewVersionAsync(Guid id, InventoryVersion version, CancellationToken stoppingToken)
    {
        return !await DbContext.InventoryVersions
            .AnyAsync(v => v.SourceId == id && v.Name == version.Name && v.Version == version.Version, stoppingToken);
    }

    public async Task SaveVersionAsync(Guid id, InventoryVersion version, CancellationToken stoppingToken)
    {
        version.SourceId = id;

        if (version.Id == Guid.Empty)
        {
            version.Id = Guid.NewGuid();
        }

        if (version.DetectedAt == default)
        {
            version.DetectedAt = DateTimeOffset.UtcNow;
        }

        DbContext.InventoryVersions.Add(version);

        try
        {
            await DbContext.SaveChangesAsync(stoppingToken);
        }
        catch (Exception ex) when (IsUniqueViolation(ex))
        {
            // Already recorded by a concurrent scan.
        }
    }

    public async Task<List<InventoryVersion>> GetEventsAsync(Guid? watchId, int take, int skip, CancellationToken stoppingToken)
    {
        var query = DbContext.InventoryVersions.AsQueryable();

        if (watchId.HasValue)
        {
            query = query.Where(v => v.SourceId == watchId);
        }

        // DetectedAt is what "new" means here; the name keeps the paging order stable. A take of 0 asks
        // for every row, which is what the feed answering one row per watched image reads before it
        // does the grouping.
        query = query.OrderByDescending(v => v.DetectedAt)
            .ThenBy(v => v.Name)
            .Skip(Math.Max(skip, 0));

        if (take > 0)
        {
            query = query.Take(take);
        }

        return await query.ToListAsync(stoppingToken);
    }

    public async Task<int> CountEventsAsync(Guid? watchId, CancellationToken stoppingToken)
    {
        var query = DbContext.InventoryVersions.AsQueryable();

        if (watchId.HasValue)
        {
            query = query.Where(v => v.SourceId == watchId);
        }

        return await query.CountAsync(stoppingToken);
    }

    public async Task DeleteEventsAsync(Guid watchId, CancellationToken stoppingToken)
    {
        await DbContext.InventoryVersions
            .Where(v => v.SourceId == watchId)
            .ExecuteDeleteAsync(stoppingToken);
    }

    private static bool IsUniqueViolation(Exception exception)
    {
        var inner = exception.InnerException ?? exception;
        var postgres = inner is PostgresException pg ? pg : null;

        return postgres?.SqlState == PostgresErrorCodes.UniqueViolation;
    }
}
