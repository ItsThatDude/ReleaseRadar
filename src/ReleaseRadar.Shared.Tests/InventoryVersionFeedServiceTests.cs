using Microsoft.Extensions.DependencyInjection;
using ReleaseRadar.Core.Sources.Inventory;

namespace ReleaseRadar.Shared.Tests;

public class InventoryVersionFeedServiceTests
{
    private static readonly DateTimeOffset Detected = new(2026, 12, 15, 2, 49, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetRecentAsync_orders_by_detection_and_joins_the_watch_name()
    {
        var watch = newWatch("home-cluster");
        var repository = new InMemoryInventoryWatchConfigurationRepository([watch]);

        await repository.SaveVersionAsync(watch.Id, version("nginx", "1.29.0", Detected), CancellationToken.None);
        await repository.SaveVersionAsync(watch.Id, version("redis", "7.2.4", Detected.AddMinutes(1)), CancellationToken.None);

        var recent = await CreateFeed(repository).GetRecentAsync(null, null, null, CancellationToken.None);

        Assert.Equal(new[] { "redis", "nginx" }, recent.Select(v => v.Name).ToArray());
        Assert.All(recent, v => Assert.Equal("home-cluster", v.WatchName));
    }

    [Fact]
    public async Task GetCurrentAsync_reports_one_row_per_watched_image()
    {
        var watch = newWatch("home-cluster");
        var repository = new InMemoryInventoryWatchConfigurationRepository([watch]);

        await repository.SaveVersionAsync(watch.Id, version("nginx", "1.29.0", Detected), CancellationToken.None);
        await repository.SaveVersionAsync(watch.Id, version("redis", "7.2.4", Detected.AddMinutes(1)), CancellationToken.None);
        await repository.SaveVersionAsync(watch.Id, version("nginx", "1.31.0", Detected.AddMinutes(2)), CancellationToken.None);

        var current = await CreateFeed(repository).GetCurrentAsync(null, null, CancellationToken.None);

        // An upgrade is a new row; "current" is the most recent observation per image.
        Assert.Equal(new[] { "nginx", "redis" }, current.Select(v => v.Name).ToArray());
        Assert.Equal(new[] { "1.31.0", "7.2.4" }, current.Select(v => v.Version).ToArray());
    }

    [Fact]
    public async Task GetCurrentPageAsync_totals_the_images_running_now()
    {
        var watch = newWatch("home-cluster");
        var repository = new InMemoryInventoryWatchConfigurationRepository([watch]);

        await repository.SaveVersionAsync(watch.Id, version("nginx", "1.29.0", Detected), CancellationToken.None);
        await repository.SaveVersionAsync(watch.Id, version("redis", "7.2.4", Detected.AddMinutes(1)), CancellationToken.None);
        await repository.SaveVersionAsync(watch.Id, version("nginx", "1.31.0", Detected.AddMinutes(2)), CancellationToken.None);

        var feed = CreateFeed(repository);

        // Three recorded observations of two images: this feed has a row per image, so a page of it is
        // told how many images there are, and an image upgraded twice is counted once.
        var opened = await feed.GetCurrentPageAsync(null, 1, 0, CancellationToken.None);
        var next = await feed.GetCurrentPageAsync(null, 1, 1, CancellationToken.None);

        Assert.Equal(new[] { "nginx" }, opened.Items.Select(v => v.Name).ToArray());
        Assert.Equal(new[] { "1.31.0" }, opened.Items.Select(v => v.Version).ToArray());
        Assert.Equal(2, opened.Total);
        Assert.True(opened.HasMore);
        Assert.Equal("Showing 1-1 of 2", opened.Range);

        Assert.Equal(new[] { "redis" }, next.Items.Select(v => v.Name).ToArray());
        Assert.False(next.HasMore);
        Assert.Equal("Showing 2-2 of 2", next.Range);
    }

    [Fact]
    public async Task GetRecentPageAsync_totals_every_observation_it_pages()
    {
        var watch = newWatch("home-cluster");
        var repository = new InMemoryInventoryWatchConfigurationRepository([watch]);

        await repository.SaveVersionAsync(watch.Id, version("nginx", "1.29.0", Detected), CancellationToken.None);
        await repository.SaveVersionAsync(watch.Id, version("redis", "7.2.4", Detected.AddMinutes(1)), CancellationToken.None);
        await repository.SaveVersionAsync(watch.Id, version("nginx", "1.31.0", Detected.AddMinutes(2)), CancellationToken.None);

        var page = await CreateFeed(repository).GetRecentPageAsync(null, 2, 0, CancellationToken.None);

        // This feed lists what was observed, upgrades included, so the total counts every one of them.
        Assert.Equal(new[] { "nginx", "redis" }, page.Items.Select(v => v.Name).ToArray());
        Assert.Equal(new[] { "1.31.0", "7.2.4" }, page.Items.Select(v => v.Version).ToArray());
        Assert.Equal(3, page.Total);
        Assert.True(page.HasMore);
        Assert.Equal(2, page.NextSkip);
    }

    [Fact]
    public async Task GetCurrentAsync_keeps_the_same_image_of_two_clusters_apart()
    {
        var first = newWatch("home-cluster");
        var second = newWatch("work-cluster");
        var repository = new InMemoryInventoryWatchConfigurationRepository([first, second]);

        await repository.SaveVersionAsync(first.Id, version("nginx", "1.29.0", Detected), CancellationToken.None);
        await repository.SaveVersionAsync(second.Id, version("nginx", "1.31.0", Detected.AddMinutes(1)), CancellationToken.None);

        var current = await CreateFeed(repository).GetCurrentAsync(null, null, CancellationToken.None);

        Assert.Equal(2, current.Count);
        Assert.Contains(current, v => v.WatchName == "home-cluster" && v.Version == "1.29.0");
        Assert.Contains(current, v => v.WatchName == "work-cluster" && v.Version == "1.31.0");
    }

    [Fact]
    public async Task IsNewVersionAsync_needs_both_the_image_and_the_version_to_match()
    {
        var watch = newWatch("home-cluster");
        var repository = new InMemoryInventoryWatchConfigurationRepository([watch]);

        await repository.SaveVersionAsync(watch.Id, version("nginx", "1.29.0", Detected), CancellationToken.None);

        Assert.False(await repository.IsNewVersionAsync(watch.Id, version("nginx", "1.29.0", Detected), CancellationToken.None));
        Assert.True(await repository.IsNewVersionAsync(watch.Id, version("nginx", "1.31.0", Detected), CancellationToken.None));
        Assert.True(await repository.IsNewVersionAsync(watch.Id, version("redis", "1.29.0", Detected), CancellationToken.None));
    }

    [Fact]
    public async Task SaveVersionAsync_stamps_the_watch_and_keeps_the_image_name()
    {
        var watch = newWatch("home-cluster");
        var repository = new InMemoryInventoryWatchConfigurationRepository([watch]);

        await repository.SaveVersionAsync(watch.Id, new InventoryVersion { Name = "registry:5000/redis", Version = "7" }, CancellationToken.None);

        var versions = await repository.GetEventsAsync(watch.Id, 10, 0, CancellationToken.None);

        Assert.Single(versions);
        Assert.Equal(watch.Id, versions[0].SourceId);
        Assert.Equal("registry:5000/redis", versions[0].Name);
        Assert.True(versions[0].DetectedAt != default);
    }

    [Fact]
    public async Task DeleteEventsAsync_discards_the_versions_of_one_cluster()
    {
        var first = newWatch("home-cluster");
        var second = newWatch("work-cluster");
        var repository = new InMemoryInventoryWatchConfigurationRepository([first, second]);

        await repository.SaveVersionAsync(first.Id, version("nginx", "1.29.0", Detected), CancellationToken.None);
        await repository.SaveVersionAsync(second.Id, version("redis", "7.2.4", Detected), CancellationToken.None);

        await repository.DeleteEventsAsync(first.Id, CancellationToken.None);

        Assert.Empty(await repository.GetEventsAsync(first.Id, 10, 0, CancellationToken.None));
        Assert.Single(await repository.GetEventsAsync(null, 10, 0, CancellationToken.None));
    }

    private static InventoryWatchConfiguration newWatch(string name)
    {
        return new InventoryWatchConfiguration
        {
            Id = Guid.NewGuid(),
            Name = name,
            Type = "kubernetes"
        };
    }

    private static InventoryVersion version(string name, string imageVersion, DateTimeOffset detectedAt)
    {
        return new InventoryVersion
        {
            Name = name,
            Version = imageVersion,
            DetectedAt = detectedAt
        };
    }

    private static InventoryVersionFeedService CreateFeed(IInventoryWatchRepository repository)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IInventoryWatchRepository>(repository);

        return new InventoryVersionFeedService(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>());
    }
}
