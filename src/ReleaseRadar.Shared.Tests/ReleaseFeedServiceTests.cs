using Microsoft.Extensions.DependencyInjection;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Shared.Tests;

public class ReleaseFeedServiceTests
{
    private static readonly DateTimeOffset Detected = new(2026, 12, 15, 2, 49, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Undetected = new(2024, 3, 3, 1, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetRecentAsync_orders_by_publication_then_by_detection()
    {
        // The GitHub source backfilled releases published years ago: the published date decides where a version
        // sits on this feed, so a release published last month is above one published last year whoever watched
        // them - and no version string is ever sorted.
        var watch = newWatch("actions-runner");
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        await repository.SaveEventAsync(watch.Id, release("v2.317.0", Detected.AddMinutes(0), "2024-05-30"), CancellationToken.None);
        await repository.SaveEventAsync(watch.Id, release("v2.319.1", Detected.AddMinutes(1), "2024-08-13"), CancellationToken.None);
        await repository.SaveEventAsync(watch.Id, release("v2.318.0", Detected.AddMinutes(2), "2024-06-11"), CancellationToken.None);

        var recent = await CreateFeed(repository).GetRecentAsync(FeedFilter.Empty, null, null, CancellationToken.None);

        Assert.Equal(new[] { "v2.319.1", "v2.318.0", "v2.317.0" }, recent.Select(ev => ev.Version).ToArray());
    }

    [Fact]
    public async Task GetRecentAsync_places_an_undated_version_at_the_moment_it_was_detected()
    {
        // A watch whose dates are still owed to the queue, or a registry that writes no date anywhere a source
        // can read one, leaves a version with no published date - and the moment this watch found it is the
        // earliest moment it can have been published, so that is where it sits rather than at one end of the
        // feed. The row still answers an em-dash for its Published column: placing a version is not dating it.
        var watch = newWatch("nginx");
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        await repository.SaveEventAsync(watch.Id, release("1.29.0", Detected, "2024-06-11"), CancellationToken.None);
        await repository.SaveEventAsync(watch.Id, release("1.28.0", Detected, "2024-01-01"), CancellationToken.None);
        await repository.SaveEventAsync(
            watch.Id,
            new Release { Version = "1.28.5", DetectedAt = Undetected, PublishedAt = null },
            CancellationToken.None);

        var recent = await CreateFeed(repository).GetRecentAsync(FeedFilter.Empty, null, null, CancellationToken.None);

        Assert.Equal(new[] { "1.29.0", "1.28.5", "1.28.0" }, recent.Select(ev => ev.Version).ToArray());
        Assert.Null(recent[1].PublishedAt);
        Assert.Equal(Undetected, recent[1].DetectedAt);
    }

    [Fact]
    public async Task GetRecentAsync_joins_the_watch_name_and_its_source_type()
    {
        // A recorded version carries neither: only the id of the watch that recorded it, and those two are what
        // the feed is filtered by, so both are joined in on the way out.
        var watch = newWatch("nginx", "oci");
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        await repository.SaveEventAsync(watch.Id, release("1.29.0", Detected), CancellationToken.None);

        var recent = await CreateFeed(repository).GetRecentAsync(FeedFilter.Empty, null, null, CancellationToken.None);

        Assert.Single(recent);
        Assert.Equal("nginx", recent[0].WatchName);
        Assert.Equal("oci", recent[0].SourceType);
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

        var newestTwo = await feed.GetRecentAsync(new FeedFilter(watch.Id), 2, 0, CancellationToken.None);
        var nextTwo = await feed.GetRecentAsync(new FeedFilter(watch.Id), 2, 2, CancellationToken.None);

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

        var page = await CreateFeed(repository).GetRecentPageAsync(new FeedFilter(watch.Id), 2, 2, CancellationToken.None);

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
        // recorded for it discarded, or a filter that keeps fewer versions than the feed before it did. The
        // skip they ask for no longer exists, so the page answers with the last row there is and says where
        // it ended up rather than showing a blank page.
        var page = await CreateFeed(repository).GetRecentPageAsync(new FeedFilter(watch.Id), 2, 99, CancellationToken.None);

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
            var page = await feed.GetRecentPageAsync(new FeedFilter(watch.Id), 2, skip, CancellationToken.None);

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
        Assert.Equal(50, (await feed.GetRecentAsync(FeedFilter.Empty, null, null, CancellationToken.None)).Count);
        Assert.Equal(50, (await feed.GetRecentAsync(FeedFilter.Empty, 0, null, CancellationToken.None)).Count);
        Assert.Equal(60, (await feed.GetRecentAsync(FeedFilter.Empty, 5000, null, CancellationToken.None)).Count);
    }

    [Fact]
    public async Task GetRecentAsync_keeps_only_the_versions_recorded_for_the_watches_of_one_source_type()
    {
        // A version carries no type of its own, so the filter is answered by the watches carrying it - and
        // answered by the store, since a page's take and skip are positions inside the feed that is left.
        var oci = newWatch("nginx", "oci");
        var github = newWatch("actions-runner", "github");
        var repository = new InMemoryReleaseWatchConfigurationRepository([oci, github]);

        await repository.SaveEventAsync(oci.Id, release("1.29.0", Detected.AddMinutes(0), "2024-01-01"), CancellationToken.None);
        await repository.SaveEventAsync(github.Id, release("v1.0.0", Detected.AddMinutes(1), "2024-02-02"), CancellationToken.None);
        await repository.SaveEventAsync(github.Id, release("v1.1.0", Detected.AddMinutes(2), "2024-03-03"), CancellationToken.None);

        var feed = CreateFeed(repository);

        Assert.Equal(new[] { "1.29.0" }, (await feed.GetRecentAsync(new FeedFilter(SourceType: "oci"), null, null, CancellationToken.None))
            .Select(ev => ev.Version)
            .ToArray());

        // The whole of it, and the same versions again: leaving a half of the filter out names no watch.
        Assert.Equal(3, (await feed.GetRecentAsync(FeedFilter.Empty, null, null, CancellationToken.None)).Count);
        Assert.Empty(await feed.GetRecentAsync(new FeedFilter(SourceType: "http"), null, null, CancellationToken.None));
    }

    [Fact]
    public async Task GetRecentPageAsync_totals_the_filtered_feed_rather_than_the_whole_one()
    {
        // The size a page is cut from is the size the filter leaves behind it, which is what tells a reader
        // walking a filtered feed whether there is another page after this one.
        var oci = newWatch("nginx", "oci");
        var github = newWatch("actions-runner", "github");
        var repository = new InMemoryReleaseWatchConfigurationRepository([oci, github]);

        for (var minute = 0; minute < 4; minute++)
        {
            await repository.SaveEventAsync(github.Id, release($"v1.{minute}", Detected.AddMinutes(minute)), CancellationToken.None);
        }

        await repository.SaveEventAsync(oci.Id, release("1.29.0", Detected, "2024-06-11"), CancellationToken.None);
        await repository.SaveEventAsync(oci.Id, release("1.28.0", Detected, "2024-02-11"), CancellationToken.None);

        var feed = CreateFeed(repository);
        var page = await feed.GetRecentPageAsync(new FeedFilter(SourceType: "oci"), 2, 0, CancellationToken.None);

        Assert.Equal(new[] { "1.29.0", "1.28.0" }, page.Items.Select(ev => ev.Version).ToArray());
        Assert.Equal(2, page.Total);
        Assert.False(page.HasMore);
        Assert.Equal("Showing 1-2 of 2", page.Range);
    }

    [Fact]
    public async Task GetLatestAsync_returns_the_newest_version_for_that_watch()
    {
        var watch = newWatch("actions-runner");
        var repository = new InMemoryReleaseWatchConfigurationRepository([watch]);

        // Detected in the order that would answer the older release if detection decided: the published date
        // is what "the newest version this watch has" means now.
        await repository.SaveEventAsync(watch.Id, release("v1.0.0", Detected, "2024-01-01"), CancellationToken.None);
        await repository.SaveEventAsync(watch.Id, release("v0.9.0", Detected.AddMinutes(1), "2023-11-11"), CancellationToken.None);

        var latest = await CreateFeed(repository).GetLatestAsync(watch.Id, CancellationToken.None);

        Assert.NotNull(latest);
        Assert.Equal("v1.0.0", latest!.Version);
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

        var latest = await CreateFeed(repository).GetLatestPerWatchAsync(FeedFilter.Empty, null, CancellationToken.None);

        Assert.Equal(new[] { "nginx", "actions-runner" }, latest.Select(ev => ev.WatchName).ToArray());
        Assert.Equal(new[] { "1.29.0", "v1.1.0" }, latest.Select(ev => ev.Version).ToArray());
    }

    [Fact]
    public async Task GetLatestPerWatchAsync_answers_only_the_watches_a_filter_keeps()
    {
        var github = newWatch("actions-runner", "github");
        var oci = newWatch("nginx", "oci");
        var repository = new InMemoryReleaseWatchConfigurationRepository([github, oci]);

        await repository.SaveEventAsync(github.Id, release("v1.0.0", Detected), CancellationToken.None);
        await repository.SaveEventAsync(oci.Id, release("1.29.0", Detected.AddMinutes(1)), CancellationToken.None);

        var latest = await CreateFeed(repository).GetLatestPerWatchAsync(new FeedFilter(SourceType: "oci"), null, CancellationToken.None);

        Assert.Equal(new[] { "nginx" }, latest.Select(ev => ev.WatchName).ToArray());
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
        var opened = await feed.GetLatestPerWatchPageAsync(FeedFilter.Empty, 2, 0, CancellationToken.None);
        var next = await feed.GetLatestPerWatchPageAsync(FeedFilter.Empty, 2, 2, CancellationToken.None);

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

        var page = await CreateFeed(repository).GetRecentPageAsync(new FeedFilter(watch.Id), null, null, CancellationToken.None);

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

        Assert.Empty(await feed.GetRecentAsync(new FeedFilter(Guid.NewGuid()), null, null, CancellationToken.None));
        Assert.Null(await feed.GetLatestAsync(Guid.NewGuid(), CancellationToken.None));
    }

    private static ReleaseWatchConfiguration newWatch(string name, string type = "github")
    {
        return new ReleaseWatchConfiguration
        {
            Id = Guid.NewGuid(),
            Name = name,
            Type = type
        };
    }

    // No published date given is a version nothing has answered one for, which is the common case rather than
    // an edge one - and it is placed by its detection moment, not left out of the order.
    private static Release release(string version, DateTimeOffset detectedAt, string? publishedOn = null)
    {
        return new Release
        {
            Version = version,
            DetectedAt = detectedAt,
            PublishedAt = publishedOn is null
                ? null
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
