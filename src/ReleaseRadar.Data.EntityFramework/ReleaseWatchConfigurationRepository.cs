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

    public async Task<List<Release>> GetEventsAsync(
        Guid? watchId,
        string? sourceType,
        int take,
        int skip,
        CancellationToken stoppingToken)
    {
        var query = DbContext.Releases.AsQueryable();

        if (watchId.HasValue)
        {
            query = query.Where(ev => ev.SourceId == watchId);
        }

        query = WhereWatchType(query, sourceType);

        // Newest published first, so a version published this morning sits above one published last month
        // whoever watched them. A version carries no published date until a source answers one, and the moment
        // the watch found it is the earliest moment it can have been published, which is what places it: hence
        // the key is the coalesce rather than `PublishedAt` alone, since a date that is missing cannot be
        // sorted to one end of the feed and leave every undated version parked there - the Published column
        // still answers an em-dash for such a version, and the row still carries no date, so nothing is invented
        // here for a version that has not been dated; only its position on the timeline is guessed at, and
        // moves to its published place the moment a dating pass writes one. `DetectedAt` then breaks the tie
        // between two versions published at the same instant, and keeps the paging order stable.
        query = query.OrderByDescending(ev => ev.PublishedAt ?? ev.DetectedAt)
            .ThenByDescending(ev => ev.DetectedAt)
            .Skip(Math.Max(skip, 0));

        // A take of 0 asks for every row, which is what the feed answering one row per watch reads before
        // it does the grouping.
        if (take > 0)
        {
            query = query.Take(take);
        }

        return await query.ToListAsync(stoppingToken);
    }

    public async Task<int> CountEventsAsync(Guid? watchId, string? sourceType, CancellationToken stoppingToken)
    {
        var query = DbContext.Releases.AsQueryable();

        if (watchId.HasValue)
        {
            query = query.Where(ev => ev.SourceId == watchId);
        }

        return await WhereWatchType(query, sourceType).CountAsync(stoppingToken);
    }

    // A version carries no source type of its own: it belongs to the watch that recorded it, so filtering a
    // feed by `github` or `oci` is answering which watches are of that type and keeping the versions recorded
    // for those. A blank type asks the other question: which versions have no watch left to answer one for - a
    // watch that has gone takes its type with it, as does one that was never configured with one - which is the
    // only way a version can show no type at all, and the set no named type reaches. Applied to the query rather
    // than to the rows it returns, since the take and the skip of a page are positions inside the filtered feed:
    // filter afterwards and a page loses rows it was promised.
    private IQueryable<Release> WhereWatchType(IQueryable<Release> query, string? sourceType)
    {
        if (sourceType is null)
        {
            return query;
        }

        if (sourceType.Length == 0)
        {
            var typed = DbContext.ReleaseWatchConfigurations
                .Where(watch => watch.Type.Length > 0)
                .Select(watch => watch.Id);

            return query.Where(ev => !typed.Contains(ev.SourceId));
        }

        var sourceIds = DbContext.ReleaseWatchConfigurations
            .Where(watch => watch.Type == sourceType)
            .Select(watch => watch.Id);

        return query.Where(ev => sourceIds.Contains(ev.SourceId));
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
