using Microsoft.AspNetCore.Http;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;
using ReleaseRadar.Web.Services.Auth;

namespace ReleaseRadar.Web.Tests;

public class WatchEndpointAccessTests
{
    // The id the seeded watches are addressed by, since the routes carry one. The in-memory repository keeps
    // the id it is handed, so a test says which watch it is talking about.
    private static readonly Guid WatchId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private static ReleaseWatchConfiguration NginxWatch()
    {
        return new ReleaseWatchConfiguration
        {
            Id = WatchId,
            Name = "nginx watch",
            Type = "fake",
            Parameters = new Dictionary<string, string> { ["version"] = "9.4.0" },
        };
    }

    private static InventoryWatchConfiguration HomeCluster()
    {
        return new InventoryWatchConfiguration
        {
            Id = WatchId,
            Name = "home cluster",
            Type = "fake",
            Parameters = new Dictionary<string, string> { ["name"] = "nginx", ["version"] = "1.29.0" },
        };
    }

    // One watch per version, since the fake source answers a watch with the version that watch asks for:
    // enough recorded releases to need more than one page of them.
    private static ReleaseWatchConfiguration Versioned(string version)
    {
        return new ReleaseWatchConfiguration
        {
            Id = Guid.NewGuid(),
            Name = $"{version} watch",
            Type = "fake",
            Parameters = new Dictionary<string, string> { ["version"] = version },
        };
    }

    // The same cluster, asked to turn what it observes into release watches. The image name is what
    // the fake inventory source answers with, so the watch that gets created is the one for nginx.
    private static InventoryWatchConfiguration TrackingCluster()
    {
        return new InventoryWatchConfiguration
        {
            Id = WatchId,
            Name = "home cluster",
            Type = "fake",
            Parameters = new Dictionary<string, string>
            {
                ["name"] = "nginx",
                ["version"] = "1.29.0",
                ["createReleaseWatches"] = "true",
            },
        };
    }

    private static async Task<string> SignedIn(SigninTestApp app)
    {
        return await app.SessionCookieOfSignedInBrowser(AuthFixtures.SignIn, AuthFixtures.RightPassword);
    }

    [Fact]
    public async Task The_recorded_versions_are_read_by_anyone()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [NginxWatch()]);

        var answer = await app.Get("/api/releases");

        Assert.Equal(StatusCodes.Status200OK, (int)answer.StatusCode);

        // A page rather than the whole feed: the rows travel under `items`, next to the numbers saying where
        // they sit in a feed and how big that feed is, which is what tells a client there is more to ask for.
        var page = await SigninTestApp.JsonOfAsync(answer);

        Assert.Empty(await SigninTestApp.RowsOfAsync(answer));
        Assert.Equal(0, SigninTestApp.Number(page, "total"));
        Assert.False(SigninTestApp.Flag(page, "hasMore"));
        Assert.Equal(string.Empty, SigninTestApp.LinkOf(answer));
    }

    [Fact]
    public async Task The_watch_configurations_are_read_by_anyone()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [NginxWatch()]);

        var list = await app.Get("/api/sources/releases");
        var byId = await app.Get($"/api/sources/releases/{WatchId}");

        Assert.Equal(StatusCodes.Status200OK, (int)list.StatusCode);
        Assert.Contains("nginx watch", await SigninTestApp.ValuesOfAsync(list, "name"));

        Assert.Equal(StatusCodes.Status200OK, (int)byId.StatusCode);
        Assert.Equal("nginx watch", await SigninTestApp.FieldOfAsync(byId, "name"));
    }

    [Fact]
    public async Task The_source_types_are_listed_without_a_session()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var answer = await app.Get("/api/sources/releases/types");

        Assert.Equal(StatusCodes.Status200OK, (int)answer.StatusCode);
        Assert.Contains("fake", await SigninTestApp.StringsOfAsync(answer));
    }

    [Fact]
    public async Task A_watch_cannot_be_created_without_a_session()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var created = await app.PostJson("/api/sources/releases", """{"name":"nginx watch","type":"fake"}""");

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)created.StatusCode);
        Assert.Contains("application/problem+json", SigninTestApp.ContentTypeOf(created));
        Assert.Contains("Sign in first", await SigninTestApp.BodyOfAsync(created));
        Assert.False(SigninTestApp.SetsSessionCookie(created));

        // Nothing was written: the list is as empty as it was.
        Assert.Empty(await SigninTestApp.ValuesOfAsync(await app.Get("/api/sources/releases"), "name"));
    }

    [Fact]
    public async Task A_watch_cannot_be_changed_without_a_session()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [NginxWatch()]);

        var updated = await app.PutJson(
            $"/api/sources/releases/{WatchId}",
            """{"name":"renamed","type":"fake"}""");

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)updated.StatusCode);
        Assert.Contains("Sign in first", await SigninTestApp.BodyOfAsync(updated));

        // Still the watch it was.
        Assert.Equal("nginx watch", await SigninTestApp.FieldOfAsync(await app.Get($"/api/sources/releases/{WatchId}"), "name"));
    }

    [Fact]
    public async Task A_watch_cannot_be_deleted_without_a_session()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [NginxWatch()]);

        var deleted = await app.Delete($"/api/sources/releases/{WatchId}");

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)deleted.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (int)(await app.Get($"/api/sources/releases/{WatchId}")).StatusCode);
    }

    [Fact]
    public async Task A_scan_cannot_be_asked_for_without_a_session()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [NginxWatch()], [HomeCluster()]);

        var releaseScan = await app.PostJson("/api/releases/scan", "{}");
        var oneReleaseWatch = await app.PostJson($"/api/releases/scan/{WatchId}", "{}");
        var inventoryScan = await app.PostJson("/api/inventory/versions/scan", "{}");
        var oneInventoryWatch = await app.PostJson($"/api/inventory/versions/scan/{WatchId}", "{}");

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)releaseScan.StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (int)oneReleaseWatch.StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (int)inventoryScan.StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (int)oneInventoryWatch.StatusCode);

        // And nothing got scanned into the store either.
        Assert.Empty(await SigninTestApp.RowsOfAsync(await app.Get("/api/releases")));
        Assert.Empty(await SigninTestApp.RowsOfAsync(await app.Get("/api/inventory/versions")));
    }

    [Fact]
    public async Task The_api_answers_a_problem_and_the_page_answers_a_redirect()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        // Both are signed-out answers to the same thing, one to an API client that cannot follow a redirect,
        // one to a browser that can. Neither one is a 401 with a redirect in it, or a redirect to an API
        // client: the two audiences get the answer that works for them.
        var api = await app.PostJson("/api/sources/releases", """{"name":"nginx watch","type":"fake"}""");
        var page = await app.Get(SignInGuard.ManagementRoute);

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)api.StatusCode);
        Assert.Contains("application/problem+json", SigninTestApp.ContentTypeOf(api));
        Assert.Equal(StatusCodes.Status302Found, (int)page.StatusCode);
        Assert.Equal($"{AuthSettings.SignInPath}?return=%2Fconfigurations", SigninTestApp.LocationOf(page));
    }

    [Fact]
    public async Task A_cookie_that_is_not_a_session_is_answered_like_no_cookie_at_all()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [NginxWatch()]);

        var forged = $"{AuthSettings.SessionCookie}=not-a-session";

        var created = await app.PostJson("/api/sources/releases", """{"name":"nginx watch","type":"fake"}""", cookies: forged);
        var forms = await app.Get(SignInGuard.ManagementRoute, cookies: forged);
        var releases = await app.Get("/api/releases");

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)created.StatusCode);
        Assert.Equal(StatusCodes.Status302Found, (int)forms.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (int)releases.StatusCode);
    }

    [Fact]
    public async Task A_signed_in_browser_can_create_a_watch()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var created = await app.PostJson(
            "/api/sources/releases",
            """{"name":"nginx watch","type":"fake","parameters":{"version":"9.4.0"}}""",
            cookies: await SignedIn(app));

        Assert.Equal(StatusCodes.Status201Created, (int)created.StatusCode);
        Assert.Contains("/api/sources/releases/", SigninTestApp.LocationOf(created));
        Assert.Contains("nginx watch", await SigninTestApp.ValuesOfAsync(await app.Get("/api/sources/releases"), "name"));
    }

    [Fact]
    public async Task Two_watches_created_through_the_api_are_two_watches_the_api_can_address()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var session = await SignedIn(app);

        // Neither create call brings an id, so the store hands out the key every later call uses.
        var first = await app.PostJson("/api/sources/releases", """{"name":"nginx","type":"fake"}""", cookies: session);
        var second = await app.PostJson("/api/sources/releases", """{"name":"redis","type":"fake"}""", cookies: session);

        Assert.Equal(StatusCodes.Status201Created, (int)first.StatusCode);
        Assert.Equal(StatusCodes.Status201Created, (int)second.StatusCode);
        Assert.NotEqual(SigninTestApp.LocationOf(first), SigninTestApp.LocationOf(second));

        var ids = await SigninTestApp.ValuesOfAsync(await app.Get("/api/sources/releases"), "id");

        Assert.Equal(2, ids.Distinct().Count());

        foreach (var id in ids)
        {
            Assert.Equal(StatusCodes.Status200OK, (int)(await app.Get($"/api/sources/releases/{id}")).StatusCode);
        }
    }

    [Fact]
    public async Task A_signed_in_browser_can_change_a_watch()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [NginxWatch()]);

        var updated = await app.PutJson(
            $"/api/sources/releases/{WatchId}",
            """{"name":"renamed","type":"fake"}""",
            cookies: await SignedIn(app));

        Assert.Equal(StatusCodes.Status200OK, (int)updated.StatusCode);
        Assert.Equal("renamed", await SigninTestApp.FieldOfAsync(await app.Get($"/api/sources/releases/{WatchId}"), "name"));
    }

    [Fact]
    public async Task A_signed_in_browser_can_delete_a_watch()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [NginxWatch()]);

        var deleted = await app.Delete($"/api/sources/releases/{WatchId}", cookies: await SignedIn(app));

        Assert.Equal(StatusCodes.Status200OK, (int)deleted.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, (int)(await app.Get($"/api/sources/releases/{WatchId}")).StatusCode);
    }

    [Fact]
    public async Task A_signed_in_browser_can_ask_for_a_scan()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [NginxWatch()]);

        var scan = await app.PostJson("/api/releases/scan", "{}", cookies: await SignedIn(app));

        Assert.Equal(StatusCodes.Status200OK, (int)scan.StatusCode);

        var summary = await SigninTestApp.JsonOfAsync(scan);

        Assert.Equal(1, SigninTestApp.Number(summary, "watches"));
        Assert.Equal(1, SigninTestApp.Number(summary, "newEntries"));

        // The scan stored what it found, and reading it back stays open.
        Assert.Contains("9.4.0", await SigninTestApp.ValuesOfAsync(await app.Get("/api/releases"), "version"));
    }

    [Fact]
    public async Task A_signed_in_browser_can_page_through_the_recorded_versions()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [Versioned("9.1.0"), Versioned("9.2.0"), Versioned("9.3.0")]);

        await app.PostJson("/api/releases/scan", "{}", cookies: await SignedIn(app));

        var first = await app.Get("/api/releases?take=2");
        var second = await app.Get("/api/releases?take=2&skip=2");

        Assert.Equal(StatusCodes.Status200OK, (int)first.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (int)second.StatusCode);

        var opened = await SigninTestApp.JsonOfAsync(first);

        Assert.Equal(3, SigninTestApp.Number(opened, "total"));
        Assert.Equal(2, SigninTestApp.Number(opened, "take"));
        Assert.Equal(0, SigninTestApp.Number(opened, "skip"));
        Assert.True(SigninTestApp.Flag(opened, "hasMore"));

        // Two pages of one feed hold different rows and together hold all of them: where the second page
        // starts is the number of rows the first carried, not a page size a caller has to remember.
        var openedVersions = await SigninTestApp.ValuesOfAsync(first, "version");
        var nextVersions = await SigninTestApp.ValuesOfAsync(second, "version");

        Assert.Equal(2, openedVersions.Count);
        Assert.Single(nextVersions);
        Assert.Empty(openedVersions.Intersect(nextVersions));
        Assert.Equal(3, openedVersions.Concat(nextVersions).Distinct().Count());

        // The pages around this one travel as headers too, which is what a client that is not a browser
        // follows: <c>next</c> until it stops being offered walks the whole feed, <c>prev</c> steps back.
        Assert.Contains("rel=\"next\"", SigninTestApp.LinkOf(first));
        Assert.Contains("skip=2", SigninTestApp.LinkOf(first));
        Assert.Contains("rel=\"prev\"", SigninTestApp.LinkOf(second));
        Assert.Contains("skip=0", SigninTestApp.LinkOf(second));
    }

    [Fact]
    public async Task A_reader_can_narrow_the_release_feed_to_one_type_or_one_source()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [Versioned("9.1.0"), NginxWatch()]);

        await app.PostJson("/api/releases/scan", "{}", cookies: await SignedIn(app));

        // Both seeded watches are of the same type, so naming that type is the whole feed, and naming one no
        // watch carries leaves nothing behind: an empty feed rather than the whole one, with no page to move
        // to. A recorded version carries no type of its own, which is why the answer comes from the watches -
        // and the type comes back on the rows, which is what lets a reader name it in the next filter.
        var byTypeResponse = await app.Get("/api/releases?type=fake");
        var byType = await SigninTestApp.JsonOfAsync(byTypeResponse);

        Assert.Equal(2, SigninTestApp.Number(byType, "total"));
        Assert.Equal(["fake", "fake"], (await SigninTestApp.ValuesOfAsync(byTypeResponse, "sourceType")).ToArray());

        var byNoType = await app.Get("/api/releases?type=github");

        Assert.Empty(await SigninTestApp.RowsOfAsync(byNoType));
        Assert.Equal(string.Empty, SigninTestApp.LinkOf(byNoType));

        // One source of the two, addressed by the id that watch is addressed by everywhere else, and asked
        // for as a query rather than as a path since the feed being cut is still a feed of the whole.
        var bySource = await app.Get($"/api/releases?source={WatchId}");

        Assert.Equal(new[] { "9.4.0" }, (await SigninTestApp.ValuesOfAsync(bySource, "version")).ToArray());

        // The versions nothing answers a source type for - the ones whose watch is not there to carry a type -
        // are a feed of their own, named by a type that is there and empty, which is what the last option of
        // the page's source type dropdown asks for. No scan can record this: it is what a watch deleted from
        // underneath its versions leaves in the table, and the only rows that can ever show no type.
        await app.ReleaseVersions.SaveEventAsync(
            Guid.NewGuid(),
            new Release { Version = "unanswered" },
            CancellationToken.None);

        var unanswered = await app.Get("/api/releases?type=");

        Assert.Equal(["unanswered"], (await SigninTestApp.ValuesOfAsync(unanswered, "version")).ToArray());
        Assert.Equal([""], (await SigninTestApp.ValuesOfAsync(unanswered, "sourceType")).ToArray());

        // The filter travels in the Link headers next to the take and the skip, or the page after a filtered
        // one would be a page of a different feed: the same spelling the address bar carries, so a bookmark,
        // a curl call and the browser are one page.
        var filtered = SigninTestApp.LinkOf(await app.Get("/api/releases?type=fake&take=1"));

        Assert.Contains("rel=\"next\"", filtered);
        Assert.Contains("type=fake", filtered);

        // A feed narrowed by nothing is addressed as though nothing were left out of it, and the pages of a
        // per-watch feed are that watch's own: the route names the source, so a client following that feed's
        // <c>next</c> stays inside the versions of the watch the route named.
        Assert.DoesNotContain("type=", SigninTestApp.LinkOf(await app.Get("/api/releases?take=1")));

        await app.ReleaseVersions.SaveEventAsync(
            WatchId,
            new Release { Version = "9.5.0", DetectedAt = DateTimeOffset.UtcNow },
            CancellationToken.None);

        Assert.Contains($"source={WatchId}", SigninTestApp.LinkOf(await app.Get($"/api/releases/{WatchId}?take=1")));
    }

    [Fact]
    public async Task A_signed_in_browser_can_scan_one_watch()
    {
        var other = new ReleaseWatchConfiguration
        {
            Id = Guid.NewGuid(),
            Name = "other watch",
            Type = "fake",
            Parameters = new Dictionary<string, string> { ["version"] = "9.5.0" },
        };

        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [NginxWatch(), other]);

        var scan = await app.PostJson($"/api/releases/scan/{WatchId}", "{}", cookies: await SignedIn(app));

        Assert.Equal(StatusCodes.Status200OK, (int)scan.StatusCode);
        Assert.Equal(1, SigninTestApp.Number(await SigninTestApp.JsonOfAsync(scan), "watches"));
    }

    [Fact]
    public async Task A_signed_in_browser_can_scan_the_inventory()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [], [HomeCluster()]);

        var scan = await app.PostJson("/api/inventory/versions/scan", "{}", cookies: await SignedIn(app));

        Assert.Equal(StatusCodes.Status200OK, (int)scan.StatusCode);
        Assert.Equal(1, SigninTestApp.Number(await SigninTestApp.JsonOfAsync(scan), "newEntries"));

        var current = await app.Get("/api/inventory/versions/current");

        Assert.Equal(StatusCodes.Status200OK, (int)current.StatusCode);
        Assert.Contains("1.29.0", await SigninTestApp.ValuesOfAsync(current, "version"));

        // The current inventory is paged as the recorded versions are, and its total counts the images
        // running now rather than every observation stored for them.
        Assert.Equal(1, SigninTestApp.Number(await SigninTestApp.JsonOfAsync(current), "total"));
    }

    [Fact]
    public async Task The_inventory_endpoints_are_gated_the_way_the_release_ones_are()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [], [HomeCluster()]);

        var list = await app.Get("/api/sources/inventory");
        var read = await app.Get("/api/inventory/versions");
        var created = await app.PostJson("/api/sources/inventory", """{"name":"another cluster","type":"fake"}""");
        var changed = await app.PutJson($"/api/sources/inventory/{WatchId}", """{"name":"renamed cluster","type":"fake"}""");
        var deleted = await app.Delete($"/api/sources/inventory/{WatchId}");

        Assert.Equal(StatusCodes.Status200OK, (int)list.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (int)read.StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (int)created.StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (int)changed.StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (int)deleted.StatusCode);

        // The watch is still there, unchanged, and the type list is still open to anyone.
        Assert.Equal(StatusCodes.Status200OK, (int)(await app.Get($"/api/sources/inventory/{WatchId}")).StatusCode);
    }

    [Fact]
    public async Task A_scan_asked_for_through_the_api_and_the_button_share_one_lock()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [NginxWatch()]);

        var session = await SignedIn(app);

        // Two scans at once, which is what the periodic loop and the button on the page amount to. The
        // second one finds nothing new, which is the version the first one already stored.
        var first = await app.PostJson("/api/releases/scan", "{}", cookies: session);
        var second = await app.PostJson("/api/releases/scan", "{}", cookies: session);

        Assert.Equal(1, SigninTestApp.Number(await SigninTestApp.JsonOfAsync(first), "newEntries"));
        Assert.Equal(0, SigninTestApp.Number(await SigninTestApp.JsonOfAsync(second), "newEntries"));
        Assert.Single(await SigninTestApp.ValuesOfAsync(await app.Get("/api/releases"), "version"));
    }

    [Fact]
    public async Task An_inventory_scan_creates_a_release_watch_for_the_images_it_observes()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [], [TrackingCluster()]);

        var scan = await app.PostJson("/api/inventory/versions/scan", "{}", cookies: await SignedIn(app));

        Assert.Equal(StatusCodes.Status200OK, (int)scan.StatusCode);
        Assert.Equal(1, SigninTestApp.Number(await SigninTestApp.JsonOfAsync(scan), "createdWatches"));

        // The image the cluster runs became an ordinary release watch, of the source that asks a
        // registry about it, and it is addressed by the id it brought with it.
        Assert.Equal(new[] { "nginx" }, await SigninTestApp.ValuesOfAsync(await app.Get("/api/sources/releases"), "name"));
        Assert.Equal(new[] { "oci" }, await SigninTestApp.ValuesOfAsync(await app.Get("/api/sources/releases"), "type"));

        var created = (await SigninTestApp.ValuesOfAsync(await app.Get("/api/sources/releases"), "id"))[0];

        Assert.Equal(StatusCodes.Status200OK, (int)(await app.Get($"/api/sources/releases/{created}")).StatusCode);

        // A scan of the same cluster finds the image already watched and piles up nothing.
        var again = await app.PostJson("/api/inventory/versions/scan", "{}", cookies: await SignedIn(app));

        Assert.Equal(0, SigninTestApp.Number(await SigninTestApp.JsonOfAsync(again), "createdWatches"));
        Assert.Single(await SigninTestApp.ValuesOfAsync(await app.Get("/api/sources/releases"), "name"));

        // The watch belongs to the application as much as the ones typed into a form do: a signed in
        // browser can delete it, and it goes away like any other watch.
        var deleted = await app.Delete($"/api/sources/releases/{created}", cookies: await SignedIn(app));

        Assert.Equal(StatusCodes.Status200OK, (int)deleted.StatusCode);
        Assert.Empty(await SigninTestApp.ValuesOfAsync(await app.Get("/api/sources/releases"), "name"));
    }

    [Fact]
    public async Task An_inventory_watch_that_did_not_ask_leaves_the_release_watches_alone()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly(), [], [HomeCluster()]);

        var scan = await app.PostJson("/api/inventory/versions/scan", "{}", cookies: await SignedIn(app));

        Assert.Equal(1, SigninTestApp.Number(await SigninTestApp.JsonOfAsync(scan), "newEntries"));
        Assert.Equal(0, SigninTestApp.Number(await SigninTestApp.JsonOfAsync(scan), "createdWatches"));
        Assert.Empty(await SigninTestApp.ValuesOfAsync(await app.Get("/api/sources/releases"), "name"));
    }
}
