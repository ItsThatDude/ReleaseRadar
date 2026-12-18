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
    public async Task GetRecentPageAsync_says_where_it_is_in_the_feed()
    {
        var watch = newWatch("actions-runner");
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        for (var minute = 0; minute < 5; minute++)
        {
            await repository.SaveEventAsync(watch.Id, release($"v{minute}", Detected.AddMinutes(minute)), CancellationToken.None);
        }

        var page = await CreateFeed(repository).GetRecentPageAsync(watch.Id, 2, 2, CancellationToken.None);

        Assert.Equal(new[] { "v2", "v1" }, page.Items.Select(ev => ev.Version).ToArray());
        Assert.Equal(2, page.Take);
        Assert.Equal(2, page.Skip);
        Assert.Equal(5, page.Total);
        Assert.True(page.HasMore);
        Assert.True(page.HasPrevious);
        Assert.Equal(4, page.NextSkip);
        Assert.Equal(0, page.PreviousSkip);
        Assert.Equal("Showing 3-4 of 5", page.Range);
    }

    [Fact]
    public async Task GetRecentPageAsync_answers_a_page_past_the_end_with_the_rows_that_are_left()
    {
        var watch = newWatch("actions-runner");
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        for (var minute = 0; minute < 3; minute++)
        {
            await repository.SaveEventAsync(watch.Id, release($"v{minute}", Detected.AddMinutes(minute)), CancellationToken.None);
        }

        // Someone linked the last page of a feed that has since shrunk - a watch edited, the versions
        // recorded for it discarded. The skip they ask for no longer exists, so the page answers with the
        // last row there is and says where it ended up rather than showing a blank page.
        var page = await CreateFeed(repository).GetRecentPageAsync(watch.Id, 2, 99, CancellationToken.None);

        Assert.Equal(new[] { "v0" }, page.Items.Select(ev => ev.Version).ToArray());
        Assert.Equal(2, page.Skip);
        Assert.False(page.HasMore);
        Assert.Equal("Showing 3-3 of 3", page.Range);
    }

    [Fact]
    public async Task A_feed_walked_page_after_page_covers_every_row_once()
    {
        var watch = newWatch("actions-runner");
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        for (var minute = 0; minute < 5; minute++)
        {
            await repository.SaveEventAsync(watch.Id, release($"v{minute}", Detected.AddMinutes(minute)), CancellationToken.None);
        }

        var feed = CreateFeed(repository);
        var seen = new List<string>();
        var skip = 0;
        var pages = 0;
        var hasMore = true;

        // A reader follows the numbers the page answers with rather than counting pages out, so the last
        // page of a feed whose rows do not fill one is short: it repeats no row and leaves none out.
        while (hasMore)
        {
            var page = await feed.GetRecentPageAsync(watch.Id, 2, skip, CancellationToken.None);

            seen.AddRange(page.Items.Select(ev => ev.Version));
            skip = page.NextSkip;
            hasMore = page.HasMore;
            pages++;
        }

        Assert.Equal(new[] { "v4", "v3", "v2", "v1", "v0" }, seen.ToArray());
        Assert.Equal(3, pages);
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
    public async Task GetLatestPerWatchPageAsync_totals_the_rows_it_answers_with()
    {
        var first = newWatch("actions-runner");
        var second = newWatch("nginx");
        var third = newWatch("kubernetes");
        var repository = new InMemoryReleaseWatchConfigurationRepository([first, second, third]);

        await repository.SaveEventAsync(first.Id, release("v1.0.0", Detected), CancellationToken.None);
        await repository.SaveEventAsync(first.Id, release("v1.1.0", Detected.AddMinutes(1)), CancellationToken.None);
        await repository.SaveEventAsync(second.Id, release("1.29.0", Detected.AddMinutes(2)), CancellationToken.None);
        await repository.SaveEventAsync(third.Id, release("1.28.0", Detected.AddMinutes(3)), CancellationToken.None);
        await repository.SaveEventAsync(third.Id, release("1.28.1", Detected.AddMinutes(4)), CancellationToken.None);

        var feed = CreateFeed(repository);

        // Five recorded versions, three rows: the take cannot be handed to the store here, or it would
        // skip recorded versions rather than the watches this answer has one row for.
        var opened = await feed.GetLatestPerWatchPageAsync(2, 0, CancellationToken.None);
        var next = await feed.GetLatestPerWatchPageAsync(2, 2, CancellationToken.None);

        Assert.Equal(new[] { "kubernetes", "nginx" }, opened.Items.Select(ev => ev.WatchName).ToArray());
        Assert.Equal(3, opened.Total);
        Assert.True(opened.HasMore);
        Assert.Equal("Showing 1-2 of 3", opened.Range);

        Assert.Equal(new[] { "actions-runner" }, next.Items.Select(ev => ev.WatchName).ToArray());
        Assert.False(next.HasMore);
        Assert.Equal("Showing 3-3 of 3", next.Range);
    }

    [Fact]
    public async Task GetRecentPageAsync_answers_an_empty_feed_with_nowhere_to_move()
    {
        var watch = newWatch("nginx");
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        var page = await CreateFeed(repository).GetRecentPageAsync(watch.Id, null, null, CancellationToken.None);

        Assert.Empty(page.Items);
        Assert.Equal(0, page.Total);
        Assert.False(page.HasMore);
        Assert.False(page.HasPrevious);
        Assert.Equal("Nothing recorded", page.Range);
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
