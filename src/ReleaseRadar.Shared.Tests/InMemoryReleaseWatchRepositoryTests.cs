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

        var events = await repository.GetEventsAsync(watch.Id, 10, 0, CancellationToken.None);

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

        Assert.Empty(await repository.GetEventsAsync(first.Id, 10, 0, CancellationToken.None));
        Assert.Single(await repository.GetEventsAsync(second.Id, 10, 0, CancellationToken.None));
        Assert.Single(await repository.GetEventsAsync(null, 10, 0, CancellationToken.None));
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
        Assert.Equal(2, await repository.CountEventsAsync(first.Id, CancellationToken.None));
        Assert.Equal(3, await repository.CountEventsAsync(null, CancellationToken.None));

        // Deleting a watch discards the versions recorded for it, and its feed shrinks with them.
        await repository.DeleteEventsAsync(first.Id, CancellationToken.None);

        Assert.Equal(0, await repository.CountEventsAsync(first.Id, CancellationToken.None));
        Assert.Equal(1, await repository.CountEventsAsync(null, CancellationToken.None));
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
