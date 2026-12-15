using Microsoft.Extensions.DependencyInjection;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Shared.Tests;

public class ReleaseFeedServiceTests
{
    private static readonly DateTimeOffset Detected = new(2026, 12, 15, 2, 49, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetRecentAsync_orders_by_detection_and_not_by_publication()
    {
        // The GitHub source backfilled releases published years ago: the detection stamp
        // has to decide what counts as newest, never the version string or PublishedAt.
        var watch = newWatch("actions-runner");
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        await repository.SaveEventAsync(watch.Id, release("v2.317.0", Detected.AddMinutes(0), "2024-05-30"), CancellationToken.None);
        await repository.SaveEventAsync(watch.Id, release("v2.319.1", Detected.AddMinutes(1), "2024-08-13"), CancellationToken.None);
        await repository.SaveEventAsync(watch.Id, release("v2.318.0", Detected.AddMinutes(2), "2024-06-11"), CancellationToken.None);

        var recent = await CreateFeed(repository).GetRecentAsync(null, null, null, CancellationToken.None);

        Assert.Equal(new[] { "v2.318.0", "v2.319.1", "v2.317.0" }, recent.Select(ev => ev.Version).ToArray());
    }

    [Fact]
    public async Task GetRecentAsync_joins_the_watch_name()
    {
        var watch = newWatch("nginx");
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        await repository.SaveEventAsync(watch.Id, release("1.29.0", Detected), CancellationToken.None);

        var recent = await CreateFeed(repository).GetRecentAsync(null, null, null, CancellationToken.None);

        Assert.Single(recent);
        Assert.Equal("nginx", recent[0].WatchName);
        Assert.Equal(watch.Id, recent[0].WatchId);
    }

    [Fact]
    public async Task GetRecentAsync_pages_with_take_and_skip()
    {
        var watch = newWatch("actions-runner");
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        for (var minute = 0; minute < 5; minute++)
        {
            await repository.SaveEventAsync(watch.Id, release($"v{minute}", Detected.AddMinutes(minute)), CancellationToken.None);
        }

        var feed = CreateFeed(repository);

        var newestTwo = await feed.GetRecentAsync(watch.Id, 2, 0, CancellationToken.None);
        var nextTwo = await feed.GetRecentAsync(watch.Id, 2, 2, CancellationToken.None);

        Assert.Equal(new[] { "v4", "v3" }, newestTwo.Select(ev => ev.Version).ToArray());
        Assert.Equal(new[] { "v2", "v1" }, nextTwo.Select(ev => ev.Version).ToArray());
    }

    [Fact]
    public async Task GetRecentAsync_caps_an_unbounded_request_at_the_default_page_size()
    {
        var watch = newWatch("actions-runner");
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        for (var minute = 0; minute < 60; minute++)
        {
            await repository.SaveEventAsync(watch.Id, release($"v{minute}", Detected.AddMinutes(minute)), CancellationToken.None);
        }

        var feed = CreateFeed(repository);

        // No take falls back to the default page size; an oversized one is capped instead.
        Assert.Equal(50, (await feed.GetRecentAsync(null, null, null, CancellationToken.None)).Count);
        Assert.Equal(50, (await feed.GetRecentAsync(null, 0, null, CancellationToken.None)).Count);
        Assert.Equal(60, (await feed.GetRecentAsync(null, 5000, null, CancellationToken.None)).Count);
    }

    [Fact]
    public async Task GetLatestAsync_returns_the_newest_detection_for_that_watch()
    {
        var watch = newWatch("actions-runner");
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        await repository.SaveEventAsync(watch.Id, release("v1.0.0", Detected, "2024-01-01"), CancellationToken.None);
        await repository.SaveEventAsync(watch.Id, release("v0.9.0", Detected.AddMinutes(1), "2023-11-11"), CancellationToken.None);

        var latest = await CreateFeed(repository).GetLatestAsync(watch.Id, CancellationToken.None);

        Assert.NotNull(latest);
        Assert.Equal("v0.9.0", latest!.Version);
    }

    [Fact]
    public async Task GetLatestPerWatchAsync_returns_one_row_per_watch()
    {
        var first = newWatch("actions-runner");
        var second = newWatch("nginx");
        var repository = new InMemoryReleaseWatchConfigurationRepository([first, second]);

        await repository.SaveEventAsync(first.Id, release("v1.0.0", Detected), CancellationToken.None);
        await repository.SaveEventAsync(first.Id, release("v1.1.0", Detected.AddMinutes(1)), CancellationToken.None);
        await repository.SaveEventAsync(second.Id, release("1.29.0", Detected.AddMinutes(2)), CancellationToken.None);

        var latest = await CreateFeed(repository).GetLatestPerWatchAsync(null, CancellationToken.None);

        Assert.Equal(new[] { "nginx", "actions-runner" }, latest.Select(ev => ev.WatchName).ToArray());
        Assert.Equal(new[] { "1.29.0", "v1.1.0" }, latest.Select(ev => ev.Version).ToArray());
    }

    [Fact]
    public async Task GetRecentAsync_returns_nothing_for_an_unknown_watch()
    {
        var watch = newWatch("actions-runner");
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        await repository.SaveEventAsync(watch.Id, release("v1.0.0", Detected), CancellationToken.None);

        var feed = CreateFeed(repository);

        Assert.Empty(await feed.GetRecentAsync(Guid.NewGuid(), null, null, CancellationToken.None));
        Assert.Null(await feed.GetLatestAsync(Guid.NewGuid(), CancellationToken.None));
    }

    private static ReleaseWatchConfiguration newWatch(string name)
    {
        return new ReleaseWatchConfiguration
        {
            Id = Guid.NewGuid(),
            Name = name,
            Type = "github"
        };
    }

    private static Release release(string version, DateTimeOffset detectedAt, string? publishedOn = null)
    {
        return new Release
        {
            Version = version,
            DetectedAt = detectedAt,
            PublishedAt = publishedOn is null
                ? detectedAt
                : new DateTimeOffset(DateTime.Parse(publishedOn))
        };
    }

    private static ReleaseFeedService CreateFeed(IReleaseWatchRepository repository)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IReleaseWatchRepository>(repository);

        return new ReleaseFeedService(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>());
    }
}
