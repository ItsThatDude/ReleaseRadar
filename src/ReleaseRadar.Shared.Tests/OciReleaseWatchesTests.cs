using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Shared.Tests;

public class OciReleaseWatchesTests
{
    [Fact]
    public void NotYetWatched_stays_empty_while_the_watch_has_not_asked_for_it()
    {
        var watch = cluster("home-cluster");
        var observed = new List<InventoryVersion> { version("nginx", "1.29.0") };

        Assert.Empty(OciReleaseWatches.NotYetWatched(watch, observed, []));

        // The flag is read the way includePrerelease is: the text "true", not a value that merely
        // has a word in it.
        Assert.False(OciReleaseWatches.CreatesRequested(watch));
        Assert.True(OciReleaseWatches.CreatesRequested(cluster("home-cluster", createReleaseWatches: "true")));
    }

    [Fact]
    public void NotYetWatched_turns_an_observed_image_into_the_oci_watch_that_covers_it()
    {
        var watch = cluster("home-cluster", createReleaseWatches: "true");
        var observed = new List<InventoryVersion> { version("nginx", "1.29.0") };

        var created = OciReleaseWatches.NotYetWatched(watch, observed, []);

        Assert.Single(created);
        Assert.Equal("nginx", created[0].Name);
        Assert.Equal("oci", created[0].Type);
        Assert.Equal("registry-1.docker.io", created[0].Parameters["registry"]);
        Assert.Equal("library/nginx", created[0].Parameters["image"]);

        // No range: a range sends the source to the registry for tags that are not versions at all
        // ("latest"), so the watch is left to report what the registry answers with.
        Assert.Equal(string.Empty, created[0].Parameters["version"]);

        // No id either: the repository gives a created watch one, so two watches made in one scan
        // cannot be handed the same empty key.
        Assert.Equal(Guid.Empty, created[0].Id);
    }

    [Fact]
    public void NotYetWatched_puts_an_image_on_the_registry_its_reference_names()
    {
        var watch = cluster("home-cluster", createReleaseWatches: "true");
        var observed = new List<InventoryVersion>
        {
            version("ghcr.io/radar/app", "1.4.0"),
            version("registry:5000/redis", "7"),
            version("localhost/postgres", "16"),
            version("library/nginx", "1.29.0"),
            version("other-org/tools", "2"),
        };

        var created = OciReleaseWatches.NotYetWatched(watch, observed, []);

        Assert.Equal(
            new[]
            {
                "ghcr.io/radar/app",
                "registry:5000/redis",
                "localhost/postgres",
                "library/nginx",
                "other-org/tools",
            },
            created.Select(w => w.Name).ToArray());

        // A reference whose first part names a registry keeps it; a Hub image keeps its namespace,
        // and a bare name gets the one Docker gives it.
        Assert.Equal(new[] { "ghcr.io", "registry:5000", "localhost" }, created.Take(3).Select(w => w.Parameters["registry"]).ToArray());
        Assert.Equal(new[] { "radar/app", "redis", "postgres" }, created.Take(3).Select(w => w.Parameters["image"]).ToArray());
        Assert.Equal("library/nginx", created[3].Parameters["image"]);
        Assert.Equal("registry-1.docker.io", created[4].Parameters["registry"]);
        Assert.Equal("other-org/tools", created[4].Parameters["image"]);
    }

    [Fact]
    public void NotYetWatched_leaves_an_image_another_watch_already_covers_alone()
    {
        var watch = cluster("home-cluster", createReleaseWatches: "true");
        var observed = new List<InventoryVersion> { version("nginx", "1.29.0"), version("redis", "7.2.4") };

        // A watch made by hand, or by an earlier scan of the same cluster, covers nginx already.
        var tracked = new List<ReleaseWatchConfiguration>
        {
            new()
            {
                Id = Guid.NewGuid(),
                Name = "nginx from the UI",
                Type = "oci",
                Parameters = new Dictionary<string, string>
                {
                    ["registry"] = "registry-1.docker.io",
                    ["image"] = "library/nginx",
                },
            },
        };

        var created = OciReleaseWatches.NotYetWatched(watch, observed, tracked);

        Assert.Single(created);
        Assert.Equal("redis", created[0].Name);

        // A second scan of the same cluster adds nothing, and neither does one that sees the same
        // image twice under two versions.
        Assert.Empty(OciReleaseWatches.NotYetWatched(watch, observed, [.. created, .. tracked]));
        Assert.Single(OciReleaseWatches.NotYetWatched(
            watch,
            new List<InventoryVersion> { version("nginx", "1.29.0"), version("nginx", "1.31.0") },
            []));
    }

    [Fact]
    public void NotYetWatched_only_answers_for_images_a_registry_can_be_asked_about()
    {
        var watch = cluster("home-cluster", createReleaseWatches: "true");
        var observed = new List<InventoryVersion>
        {
            version(string.Empty, "1"),
            version("sha256:1a2b3c", "2"),
            version("registry:5000/", "3"),
            version("nginx", "1.29.0"),
        };

        var created = OciReleaseWatches.NotYetWatched(watch, observed, []);

        Assert.Single(created);
        Assert.Equal("nginx", created[0].Name);
    }

    [Fact]
    public void NotYetWatched_carries_the_inventory_watch_onto_the_watches_it_creates()
    {
        var watch = cluster("home-cluster", createReleaseWatches: "true", includePrerelease: "true");

        var created = OciReleaseWatches.NotYetWatched(watch, new List<InventoryVersion> { version("redis", "7.2.4-rc1") }, []);

        Assert.Equal("true", created[0].Parameters["includePrerelease"]);

        // And an inventory watch that says nothing about pre-releases creates a watch that excludes
        // them.
        var plain = OciReleaseWatches.NotYetWatched(
            cluster("home-cluster", createReleaseWatches: "true"),
            new List<InventoryVersion> { version("redis", "7.2.4") },
            []);

        Assert.Equal("false", plain[0].Parameters["includePrerelease"]);
    }

    [Fact]
    public void NotYetWatched_links_the_watch_to_the_inventory_watch_that_created_it()
    {
        var watch = cluster("home-cluster", createReleaseWatches: "true");

        var created = OciReleaseWatches.NotYetWatched(watch, new List<InventoryVersion> { version("nginx", "1.29.0") }, []);

        // The link is what a later scan removes the watch by, and what tells the configurations page
        // which watch made it. It is the inventory watch's own key, the one the repository gave it.
        Assert.Equal(watch.Id, created[0].CreatedByInventoryWatchId);

        // A watch made by hand carries no link, which is what keeps a scan from ever removing one.
        Assert.False(new ReleaseWatchConfiguration { Name = "nginx", Type = "oci" }.CreatedByInventoryWatchId.HasValue);

        // And an inventory watch that has never been saved has no key to link anything by.
        var unsaved = cluster("home-cluster", createReleaseWatches: "true");
        unsaved.Id = Guid.Empty;

        Assert.Null(
            OciReleaseWatches.NotYetWatched(unsaved, new List<InventoryVersion> { version("nginx", "1.29.0") }, [])[0]
                .CreatedByInventoryWatchId);
    }

    [Fact]
    public void NoLongerObserved_answers_the_watch_of_an_image_this_watch_no_longer_sees()
    {
        var watch = cluster("home-cluster", createReleaseWatches: "true");

        // Two watches an earlier scan of this cluster made; the cluster now runs only redis.
        var tracked = new List<ReleaseWatchConfiguration>
        {
            createdBy(watch, "nginx", "registry-1.docker.io", "library/nginx"),
            createdBy(watch, "redis", "registry-1.docker.io", "library/redis"),
        };

        var leftovers = OciReleaseWatches.NoLongerObserved(
            watch,
            new List<InventoryVersion> { version("redis", "7.2.4") },
            tracked);

        Assert.Single(leftovers);
        Assert.Same(tracked[0], leftovers[0]);

        // Nothing is left over while the image is still running, however the cluster spells it: the
        // reference is read as the registry and image the watch itself tracks.
        Assert.Empty(OciReleaseWatches.NoLongerObserved(
            watch,
            new List<InventoryVersion> { version("library/nginx", "1.31.0") },
            [tracked[0]]));

        // And a cluster that runs nothing any more leaves every watch it made.
        Assert.Equal(2, OciReleaseWatches.NoLongerObserved(watch, [], tracked).Count);
    }

    [Fact]
    public void NoLongerObserved_leaves_a_watch_it_did_not_create_alone()
    {
        var watch = cluster("home-cluster", createReleaseWatches: "true");

        // Someone wrote this one: it tracks an image this cluster stopped running, and no inventory watch
        // has a claim on it, so nothing about it says an image stopped being observed.
        var handMade = new ReleaseWatchConfiguration
        {
            Id = Guid.NewGuid(),
            Name = "nginx from the UI",
            Type = "oci",
            Parameters = new Dictionary<string, string>
            {
                ["registry"] = "registry-1.docker.io",
                ["image"] = "library/nginx",
            },
        };

        Assert.Empty(OciReleaseWatches.NoLongerObserved(watch, [], [handMade]));

        // A watch created by another inventory watch is that one's business: the clusters may overlap
        // as much as they like without one being allowed to remove the other's watches.
        var other = cluster("other-cluster", createReleaseWatches: "true");
        var nginx = createdBy(other, "nginx", "registry-1.docker.io", "library/nginx");

        Assert.Empty(OciReleaseWatches.NoLongerObserved(watch, [], [nginx]));
        Assert.Single(OciReleaseWatches.NoLongerObserved(other, [], [nginx]));

        // A watch the person editing turned into another kind of watch is theirs by now, link and all.
        var converted = createdBy(watch, "nginx", "registry-1.docker.io", "library/nginx");
        converted.Type = "github";

        Assert.Empty(OciReleaseWatches.NoLongerObserved(watch, [], [converted]));

        // Left without a registry or an image, a watch names nothing this scan could compare with, so
        // nothing about it says an image stopped being observed.
        var stripped = createdBy(watch, "nginx", string.Empty, string.Empty);

        Assert.Empty(OciReleaseWatches.NoLongerObserved(watch, [], [stripped]));
    }

    [Fact]
    public void NoLongerObserved_stays_empty_while_the_watch_has_not_let_it_happen()
    {
        // The watch carries the link of a cluster that is asking for release watches.
        var asking = cluster("home-cluster", createReleaseWatches: "true");
        var tracked = new List<ReleaseWatchConfiguration>
        {
            createdBy(asking, "nginx", "registry-1.docker.io", "library/nginx"),
        };

        // A watch that stopped asking for release watches is done managing them: what it made becomes an
        // ordinary watch, and no scan removes it for that cluster any more.
        Assert.Empty(OciReleaseWatches.NoLongerObserved(cluster("home-cluster"), [], tracked));
        Assert.Single(OciReleaseWatches.NoLongerObserved(asking, [], tracked));

        // The other half of the pair: this watch asked, and asked for its leftovers to be kept.
        var keeping = cluster("home-cluster", createReleaseWatches: "true", keepReleaseWatches: "true");

        Assert.Empty(OciReleaseWatches.NoLongerObserved(keeping, [], tracked));
        Assert.True(OciReleaseWatches.KeepsUnobserved(keeping));

        // A flag, so it answers only for the text "true", and a watch made before the flag existed keeps
        // behaving the way it always did.
        Assert.False(OciReleaseWatches.KeepsUnobserved(cluster("home-cluster", createReleaseWatches: "true")));
        Assert.False(OciReleaseWatches.KeepsUnobserved(cluster("home-cluster", createReleaseWatches: "true", keepReleaseWatches: "yes")));
    }

    private static InventoryWatchConfiguration cluster(
        string name,
        string createReleaseWatches = "false",
        string includePrerelease = "false",
        string keepReleaseWatches = "false")
    {
        return new InventoryWatchConfiguration
        {
            Id = Guid.NewGuid(),
            Name = name,
            Type = "kubernetes",
            Parameters = new Dictionary<string, string>
            {
                ["namespace"] = "production",
                [OciReleaseWatches.CreateParameter] = createReleaseWatches,
                ["includePrerelease"] = includePrerelease,
                [OciReleaseWatches.KeepParameter] = keepReleaseWatches,
            },
        };
    }

    // A release watch an earlier scan of this inventory watch made: linked, and reading the registry and
    // image the way an oci source reads them.
    private static ReleaseWatchConfiguration createdBy(
        InventoryWatchConfiguration watch,
        string name,
        string registry,
        string image)
    {
        return new ReleaseWatchConfiguration
        {
            Id = Guid.NewGuid(),
            Name = name,
            Type = "oci",
            CreatedByInventoryWatchId = watch.Id,
            Parameters = new Dictionary<string, string>
            {
                ["registry"] = registry,
                ["image"] = image,
            },
        };
    }

    private static InventoryVersion version(string name, string imageVersion)
    {
        return new InventoryVersion
        {
            Name = name,
            Version = imageVersion,
        };
    }
}
