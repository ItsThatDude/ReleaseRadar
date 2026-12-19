using Microsoft.EntityFrameworkCore;
using Npgsql;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Data.EntityFramework;

public class ReleaseWatchConfigurationRepository : EfCoreRepositoryBase<ReleaseWatchConfiguration, Guid>, IReleaseWatchRepository
{
    public ReleaseWatchConfigurationRepository(ReleaseRadarDbContext dbContext)
        : base(dbContext)
    {
    }

    // A watch that arrives without a key gets one here: the key is what the caller addresses the
    // watch by afterwards, and the table cannot hold two watches that have none.
    public override Task<ReleaseWatchConfiguration> CreateAsync(ReleaseWatchConfiguration watch, CancellationToken stoppingToken)
    {
        if (watch.Id == Guid.Empty)
        {
            watch.Id = Guid.NewGuid();
        }

        return base.CreateAsync(watch, stoppingToken);
    }

    public override Task<List<ReleaseWatchConfiguration>> GetAllAsync(CancellationToken stoppingToken)
    {
        return DbContext.ReleaseWatchConfigurations.ToListAsync(stoppingToken);
    }

    public override Task<ReleaseWatchConfiguration?> GetAsync(Guid id, CancellationToken stoppingToken)
    {
        return DbContext.ReleaseWatchConfigurations.FirstOrDefaultAsync(x => x.Id == id, stoppingToken);
    }

    public async Task<bool> IsNewAsync(Guid id, string version, CancellationToken stoppingToken)
    {
        return !await DbContext.Releases
            .AnyAsync(ev => ev.SourceId == id && ev.Version == version, stoppingToken);
    }

    public async Task SaveEventAsync(Guid id, Release ev, CancellationToken stoppingToken)
    {
        ev.SourceId = id;

        if (ev.Id == Guid.Empty)
        {
            ev.Id = Guid.NewGuid();
        }

        if (ev.DetectedAt == default)
        {
            ev.DetectedAt = DateTimeOffset.UtcNow;
        }

        DbContext.Releases.Add(ev);

        try
        {
            await DbContext.SaveChangesAsync(stoppingToken);
        }
        catch (Exception ex) when (IsUniqueViolation(ex))
        {
            // Another scan recorded the same version first; the unique index on
            // (SourceId, Version) is what keeps the feed free of duplicates.
        }
    }

    public async Task<bool> UpdateEventAsync(Guid watchId, Release ev, CancellationToken stoppingToken)
    {
        var stored = await DbContext.Releases
            .FirstOrDefaultAsync(stored => stored.SourceId == watchId && stored.Version == ev.Version, stoppingToken);

        if (stored is null)
        {
            // The version is no longer recorded: the watch was deleted with the versions recorded for it,
            // which is what tells a queued version it has nobody left to date it for (see `VersionDatingQueue`).
            return false;
        }

        stored.PublishedAt = ev.PublishedAt;

        await DbContext.SaveChangesAsync(stoppingToken);

        return true;
    }

    public async Task<List<Release>> GetEventsAsync(Guid? watchId, int take, int skip, CancellationToken stoppingToken)
    {
        var query = DbContext.Releases.AsQueryable();

        if (watchId.HasValue)
        {
            query = query.Where(ev => ev.SourceId == watchId);
        }

        // DetectedAt is what "new" means here; PublishedAt breaks ties within one scan and keeps the paging order
        // stable. A version the dating pass has not answered for carries no date, which Postgres sorts ahead of
        // the dated rows of the same instant rather than losing it. A take of 0 asks for every row, which is what
        // the feed answering one row per watch reads before it does the grouping.
        query = query.OrderByDescending(ev => ev.DetectedAt)
            .ThenByDescending(ev => ev.PublishedAt)
            .Skip(Math.Max(skip, 0));

        if (take > 0)
        {
            query = query.Take(take);
        }

        return await query.ToListAsync(stoppingToken);
    }

    public async Task<int> CountEventsAsync(Guid? watchId, CancellationToken stoppingToken)
    {
        var query = DbContext.Releases.AsQueryable();

        if (watchId.HasValue)
        {
            query = query.Where(ev => ev.SourceId == watchId);
        }

        return await query.CountAsync(stoppingToken);
    }

    public async Task DeleteEventsAsync(Guid watchId, CancellationToken stoppingToken)
    {
        await DbContext.Releases
            .Where(ev => ev.SourceId == watchId)
            .ExecuteDeleteAsync(stoppingToken);
    }

    private static bool IsUniqueViolation(Exception exception)
    {
        var inner = exception.InnerException ?? exception;
        var postgres = inner is PostgresException pg ? pg : null;

        return postgres?.SqlState == PostgresErrorCodes.UniqueViolation;
    }
}
