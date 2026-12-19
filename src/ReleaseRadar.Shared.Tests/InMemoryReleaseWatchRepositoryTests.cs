using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Shared.Tests;

public class InMemoryReleaseWatchRepositoryTests
{
    private static readonly DateTimeOffset Detected = new(2026, 12, 15, 2, 49, 0, TimeSpan.Zero);

    [Fact]
    public async Task IsNewAsync_is_only_new_once_for_a_watch()
    {
        var watch = newWatch();
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        Assert.True(await repository.IsNewAsync(watch.Id, "v1.0.0", CancellationToken.None));

        await repository.SaveEventAsync(watch.Id, new Release { Version = "v1.0.0" }, CancellationToken.None);

        Assert.False(await repository.IsNewAsync(watch.Id, "v1.0.0", CancellationToken.None));
    }

    [Fact]
    public async Task IsNewAsync_lets_the_same_version_through_for_another_watch()
    {
        var first = newWatch();
        var second = newWatch();
        var repository = new InMemoryReleaseWatchConfigurationRepository([first, second]);

        await repository.SaveEventAsync(first.Id, new Release { Version = "v1.0.0" }, CancellationToken.None);

        Assert.False(await repository.IsNewAsync(first.Id, "v1.0.0", CancellationToken.None));
        Assert.True(await repository.IsNewAsync(second.Id, "v1.0.0", CancellationToken.None));
    }

    [Fact]
    public async Task SaveEventAsync_stamps_the_watch_and_the_detection_time()
    {
        var watch = newWatch();
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        var backfilled = new Release
        {
            Version = "v1.0.0",
            PublishedAt = new DateTimeOffset(2024, 5, 30, 14, 53, 26, TimeSpan.Zero),
            DetectedAt = Detected
        };

        await repository.SaveEventAsync(watch.Id, backfilled, CancellationToken.None);
        await repository.SaveEventAsync(watch.Id, new Release { Version = "v1.1.0" }, CancellationToken.None);

        var events = await repository.GetEventsAsync(watch.Id, null, 10, 0, CancellationToken.None);

        Assert.Equal(2, events.Count);

        // The watch id is what the API attributes an event to, and the detection time
        // defaults to "now" unless the caller brings one along.
        Assert.Equal(new[] { watch.Id, watch.Id }, events.Select(ev => ev.SourceId).ToArray());

        var backfilledEvent = events.Single(ev => ev.Version == "v1.0.0");
        var stampedEvent = events.Single(ev => ev.Version == "v1.1.0");

        Assert.Equal(Detected, backfilledEvent.DetectedAt);
        Assert.True(stampedEvent.DetectedAt != default);
        Assert.NotEqual(Guid.Empty, backfilledEvent.Id);
    }

    [Fact]
    public async Task DeleteEventsAsync_discards_the_versions_of_one_watch()
    {
        var first = newWatch();
        var second = newWatch();
        var repository = new InMemoryReleaseWatchConfigurationRepository([first, second]);

        await repository.SaveEventAsync(first.Id, new Release { Version = "v1.0.0" }, CancellationToken.None);
        await repository.SaveEventAsync(second.Id, new Release { Version = "1.29.0" }, CancellationToken.None);

        await repository.DeleteEventsAsync(first.Id, CancellationToken.None);

        Assert.Empty(await repository.GetEventsAsync(first.Id, null, 10, 0, CancellationToken.None));
        Assert.Single(await repository.GetEventsAsync(second.Id, null, 10, 0, CancellationToken.None));
        Assert.Single(await repository.GetEventsAsync(null, null, 10, 0, CancellationToken.None));
    }

    [Fact]
    public async Task CountEventsAsync_counts_the_feed_a_page_is_cut_out_of()
    {
        var first = newWatch();
        var second = newWatch();
        var repository = new InMemoryReleaseWatchConfigurationRepository([first, second]);

        await repository.SaveEventAsync(first.Id, new Release { Version = "v1.0.0" }, CancellationToken.None);
        await repository.SaveEventAsync(first.Id, new Release { Version = "v1.1.0" }, CancellationToken.None);
        await repository.SaveEventAsync(second.Id, new Release { Version = "1.29.0" }, CancellationToken.None);

        // One watch's feed and the whole of it, which is what a page is answered with next to its rows: a
        // page that knows the size of the feed is the one that knows whether to ask again.
        Assert.Equal(2, await repository.CountEventsAsync(first.Id, null, CancellationToken.None));
        Assert.Equal(3, await repository.CountEventsAsync(null, null, CancellationToken.None));

        // Deleting a watch discards the versions recorded for it, and its feed shrinks with them.
        await repository.DeleteEventsAsync(first.Id, CancellationToken.None);

        Assert.Equal(0, await repository.CountEventsAsync(first.Id, null, CancellationToken.None));
        Assert.Equal(1, await repository.CountEventsAsync(null, null, CancellationToken.None));
    }

    [Fact]
    public async Task CreateAsync_gives_a_watch_that_arrived_without_an_id_its_own()
    {
        var repository = new InMemoryReleaseWatchConfigurationRepository([]);

        // A form creates a watch, and the scan of an inventory watch creates one, and neither has a
        // key to bring. The store hands out the key everything else addresses the watch by, so two
        // watches created the same way are two watches and not one key claimed twice.
        var first = await repository.CreateAsync(new ReleaseWatchConfiguration { Name = "nginx", Type = "oci" }, CancellationToken.None);
        var second = await repository.CreateAsync(new ReleaseWatchConfiguration { Name = "redis", Type = "oci" }, CancellationToken.None);

        Assert.NotEqual(Guid.Empty, first.Id);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(new[] { "nginx", "redis" }, (await repository.GetAllAsync(CancellationToken.None)).Select(watch => watch.Name).ToArray());

        // A watch that arrives with an id keeps it, which is how a watch list seeded from the web API
        // stays addressable by the ids that API gave it.
        var handedIn = new ReleaseWatchConfiguration { Id = Guid.NewGuid(), Name = "actions-runner", Type = "github" };
        await repository.CreateAsync(handedIn, CancellationToken.None);

        Assert.Equal(handedIn.Id, (await repository.GetAsync(handedIn.Id, CancellationToken.None))?.Id);
    }

    [Fact]
    public async Task GetEventsAsync_orders_newest_published_first_and_detection_after_it()
    {
        var watch = newWatch();
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        // Published years apart, detected in the opposite order: the published date decides where a version
        // sits, and the moment the watch found it decides nothing about it - except where a version carries
        // no published date at all, which is a thing that happens rather than a thing that never happens.
        await repository.SaveEventAsync(watch.Id, new Release
        {
            Version = "v1.0.0",
            PublishedAt = Detected.AddDays(-40),
            DetectedAt = Detected,
        }, CancellationToken.None);
        await repository.SaveEventAsync(watch.Id, new Release
        {
            Version = "v2.0.0",
            PublishedAt = Detected.AddDays(-20),
            DetectedAt = Detected.AddMinutes(-1),
        }, CancellationToken.None);

        // Undated: placed at the moment this watch saw it, the earliest it can have been published, which
        // parks it between the two dated versions rather than at one end of the feed.
        await repository.SaveEventAsync(watch.Id, new Release
        {
            Version = "v3.0.0",
            PublishedAt = null,
            DetectedAt = Detected.AddDays(-30),
        }, CancellationToken.None);

        var ordered = await repository.GetEventsAsync(null, null, 0, 0, CancellationToken.None);

        Assert.Equal(new[] { "v2.0.0", "v3.0.0", "v1.0.0" }, ordered.Select(ev => ev.Version).ToArray());
    }

    [Fact]
    public async Task GetEventsAsync_breaks_a_published_tie_by_detection_so_paging_stays_stable()
    {
        var watch = newWatch();
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        // One scan reporting several versions at once answers them with the same published date; the second
        // key is what stops the store from handing the same row out at two different positions.
        var published = Detected.AddDays(-5);

        for (var minute = 0; minute < 4; minute++)
        {
            await repository.SaveEventAsync(watch.Id, new Release
            {
                Version = $"v{minute}",
                PublishedAt = published,
                DetectedAt = Detected.AddMinutes(minute),
            }, CancellationToken.None);
        }

        var firstPage = await repository.GetEventsAsync(watch.Id, null, 2, 0, CancellationToken.None);
        var secondPage = await repository.GetEventsAsync(watch.Id, null, 2, 2, CancellationToken.None);

        Assert.Equal(new[] { "v3", "v2" }, firstPage.Select(ev => ev.Version).ToArray());
        Assert.Equal(new[] { "v1", "v0" }, secondPage.Select(ev => ev.Version).ToArray());
    }

    [Fact]
    public async Task GetEventsAsync_filters_to_the_watches_of_one_source_type()
    {
        // A recorded version carries no type of its own - only the watch that recorded it has one - so a
        // type answers which watches carry it and keeps the versions recorded for those.
        var oci = new ReleaseWatchConfiguration { Id = Guid.NewGuid(), Name = "nginx", Type = "oci" };
        var github = new ReleaseWatchConfiguration { Id = Guid.NewGuid(), Name = "actions-runner", Type = "github" };
        var repository = new InMemoryReleaseWatchConfigurationRepository([oci, github]);

        await repository.SaveEventAsync(oci.Id, new Release { Version = "1.29.0" }, CancellationToken.None);
        await repository.SaveEventAsync(github.Id, new Release { Version = "v1.0.0" }, CancellationToken.None);
        await repository.SaveEventAsync(github.Id, new Release { Version = "v1.1.0" }, CancellationToken.None);

        var onlyOci = await repository.GetEventsAsync(null, "oci", 0, 0, CancellationToken.None);

        Assert.Equal(new[] { "1.29.0" }, onlyOci.Select(ev => ev.Version).ToArray());
        Assert.Equal(2, await repository.CountEventsAsync(null, "github", CancellationToken.None));

        // A type no watch carries leaves nothing behind, which is an empty feed rather than a whole one.
        Assert.Empty(await repository.GetEventsAsync(null, "http", 0, 0, CancellationToken.None));
        Assert.Equal(0, await repository.CountEventsAsync(null, "http", CancellationToken.None));

        // Nothing named is nothing left out, and a watch is still addressable inside a type it belongs to.
        Assert.Equal(3, await repository.CountEventsAsync(null, null, CancellationToken.None));
        Assert.Equal(2, await repository.CountEventsAsync(github.Id, "github", CancellationToken.None));
    }

    private static ReleaseWatchConfiguration newWatch()
    {
        return new ReleaseWatchConfiguration
        {
            Id = Guid.NewGuid(),
            Name = "actions-runner",
            Type = "github"
        };
    }
}
