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
