using System.Net;
using ReleaseRadar.Core.Sources.Parameters;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

public class OciReleaseSourceTests
{
    // What a registry and the builder that pushed its images write, which is what most of these tests are about
    // rather than the token: a fresh registry and a fresh source every time, since a date this source has read it
    // remembers against a digest for as long as it lives, and a test that reused one would be pinning its memory
    // rather than its reads.
    private static (RegistryHttpClientFactory Registry, OciReleaseSource Source) ARegistry()
    {
        var registry = new RegistryHttpClientFactory();

        return (registry, new OciReleaseSource(registry));
    }

    // What asking for a published date looks like now: `CheckAsync` reads a tag list and answers the versions it
    // named carrying none, and `DateVersionsAsync` is the pass that reads the manifests, the platforms under an
    // index and the config blobs under those - which is what the queue of undated versions calls. So the tests
    // about what a registry writes below a tag list are about that pass, and a scan's own asks stop at the tag list.
    private static async Task<(IReadOnlyList<Release> Reported, Dictionary<string, DateTimeOffset?> Dates)> ScanThenDate(
        OciReleaseSource source,
        ReleaseWatchConfiguration watch)
    {
        var reported = await source.CheckAsync(watch, CancellationToken.None);

        // The dictionary a dated watch's queue would be owed: a version absent from it was not answered for,
        // and a version in it under no date is one whose registry writes nothing.
        var dated = await source.DateVersionsAsync(
            watch,
            reported.Select(release => release.Version).ToList(),
            CancellationToken.None);

        return (reported, dated);
    }

    // The manifest of a multi-platform version, as ghcr.io and Docker Hub answer it: an index of platforms,
    // annotated with nothing at all. Where a date is to be found at all, it is one or two levels below this.
    private const string IndexOfPlatforms =
        "{\"mediaType\":\"application/vnd.oci.image.index.v1+json\",\"manifests\":[{\"digest\":\"sha256:child\",\"platform\":{\"os\":\"linux\",\"architecture\":\"amd64\"}}]}";

    [Fact]
    public void OciReleaseSource_Type_ReturnsOci()
    {
        // Arrange
        var mockFactory = new TestHttpClientFactory();
        var ociReleaseSource = new OciReleaseSource(mockFactory);

        // Act
        var type = ociReleaseSource.Type;

        // Assert
        Assert.Equal("oci", type);
    }

    [Fact]
    public void OciReleaseSource_ImplementsIReleaseSource()
    {
        // Arrange
        var mockFactory = new TestHttpClientFactory();
        var ociReleaseSource = new OciReleaseSource(mockFactory);

        // Act & Assert
        Assert.IsAssignableFrom<IReleaseSource>(ociReleaseSource);
    }

    [Fact]
    public async Task OciReleaseSource_ExchangesTheTokenAChallengeDescribes()
    {
        // Arrange
        // ghcr.io challenges the tag list of an image anyone may pull and hands out an anonymous token at the
        // realm that challenge names, so the watch is answered by the request that carries that token.
        var (registry, source) = ARegistry();

        // Act
        var (releases, dates) = await ScanThenDate(source, watch("ghcr.io", "org/image", string.Empty, false));

        // Assert
        // The tags this registry answers with, in the order it answers with them: versions, names nobody wrote
        // as one, and a pre-release. With no range on the watch, every one of them is a version it keeps.
        string[] kept = ["1.29.0", "latest", "1-alpine", "2.0.0", "2.1.0-rc1"];

        Assert.Equal(kept, releases.Select(r => r.Version));

        // Asked for: the tags, then the token the challenge names, then the tags again with it. The scope
        // travels as the registry spelled it, escaped, and the version's URL is the manifest of the image
        // the watch tracks.
        List<RegistryHttpClientFactory.Request> expected =
        [
            new(RegistryHttpClientFactory.TagsUrl, null),
            new(RegistryHttpClientFactory.TokenUrl, null),
            new(RegistryHttpClientFactory.TagsUrl, "Bearer ghcr-token"),
        ];

        // Then the manifest of every version the watch kept, asked with that same token: reading dates is the
        // queue's business rather than the scan's, so these follow the tag list instead of travelling with it, and
        // the `pull` scope the exchange fetched already covers reading this image's manifests, so no second
        // exchange is started for any of them. These manifests carry their own created date, so none of them is
        // followed up: a source that already has the date does not go one level deeper.
        expected.AddRange(
            kept.Select(tag => new RegistryHttpClientFactory.Request(
                RegistryHttpClientFactory.ManifestUrl(tag),
                "Bearer ghcr-token",
                OciManifest.AcceptHeader)));

        Assert.Equal(expected, registry.Asked);

        // The date those manifests carry is what the versions end up published at, and the URL of a version is
        // the manifest of the image its watch tracks.
        Assert.All(dates.Values, created =>
            Assert.Equal(new DateTimeOffset(2026, 5, 30, 14, 53, 26, TimeSpan.Zero), created));

        Assert.Equal("https://ghcr.io/v2/org/image/manifests/2.0.0", releases.Single(r => r.Version == "2.0.0").Url);
    }

    [Fact]
    public async Task OciReleaseSource_AsksWithoutATokenWhenTheRegistryAsksForNone()
    {
        // Arrange
        // A registry that answers the request outright is asked once, exactly as it was before the exchange:
        // nothing here is ghcr-specific, and nothing here costs a watch that needs no token.
        var (registry, source) = ARegistry();
        registry.Challenge = null;

        // Act
        var (releases, _) = await ScanThenDate(source, watch("registry-1.docker.io", "library/nginx", string.Empty, false));

        // Assert
        Assert.Equal(["1.29.0", "latest", "1-alpine", "2.0.0", "2.1.0-rc1"], releases.Select(r => r.Version));

        // The tag list is asked for once and with nothing to carry it, exactly as it was before the exchange:
        // nothing here is ghcr-specific, and nothing here costs a watch that needs no token. The manifests the
        // dating pass reads for the versions that list named are asked the same way, still with nothing to carry -
        // the token they would travel with is simply nothing, which is what the pass remembers against the image
        // rather than fetching an exchange of its own.
        Assert.Equal(
            [
                "https://registry-1.docker.io/v2/library/nginx/tags/list",
                "https://registry-1.docker.io/v2/library/nginx/manifests/1.29.0",
                "https://registry-1.docker.io/v2/library/nginx/manifests/latest",
                "https://registry-1.docker.io/v2/library/nginx/manifests/1-alpine",
                "https://registry-1.docker.io/v2/library/nginx/manifests/2.0.0",
                "https://registry-1.docker.io/v2/library/nginx/manifests/2.1.0-rc1",
            ],
            registry.Asked.Select(request => request.Url));

        Assert.DoesNotContain(registry.Asked, request => request.Authorization != null);
    }

    [Fact]
    public async Task OciReleaseSource_ReadsEitherSpellingOfTheToken()
    {
        // Arrange
        // The same exchange, answered with the other spelling of the value.
        var (registry, source) = ARegistry();
        registry.TokenBody = "{\"access_token\":\"quay-token\",\"expires_in\":1200}";

        // Act
        var (releases, _) = await ScanThenDate(source, watch("ghcr.io", "org/image", string.Empty, false));

        // Assert
        Assert.NotEmpty(releases);

        // The request for the tags is the one carrying the token under the other spelling, and the requests
        // after it carry that same token - the last of them a manifest read by the dating pass, which is where
        // those extra reads turn out to travel with the token the tag exchange fetched rather than starting
        // another one.
        var retagged = registry.Asked.Single(request => request.Url == RegistryHttpClientFactory.TagsUrl && request.Authorization != null);

        Assert.Equal("Bearer quay-token", retagged.Authorization);
        Assert.Equal("Bearer quay-token", registry.Asked[^1].Authorization);
        Assert.Equal(1, registry.Asked.Count(request => request.Url == RegistryHttpClientFactory.TokenUrl));
    }

    [Fact]
    public async Task OciReleaseSource_FiltersTheTagsItWasGivenAsTheWatchAsks()
    {
        // Arrange
        // The registry answers with what it always answers with: versions among names nobody wrote as one.
        // A range keeps the versions the watch asked for and leaves those names out, and the pre-release
        // counts only when the watch asks for it - which holds whatever the exchange was.
        var (registry, source) = ARegistry();

        // Act
        var without = await source.CheckAsync(watch("ghcr.io", "org/image", "2.*", false), CancellationToken.None);
        var with = await source.CheckAsync(watch("ghcr.io", "org/image", "2.*", true), CancellationToken.None);

        // Assert
        Assert.Equal(["2.0.0"], without.Select(r => r.Version));
        Assert.Equal(["2.0.0", "2.1.0-rc1"], with.Select(r => r.Version));
    }

    [Fact]
    public async Task OciReleaseSource_FailsWhenTheChallengeIsNotOneItCanAnswer()
    {
        // Arrange
        // A registry asking for Basic credentials wants something a person would have to configure: the source
        // says it could not answer rather than guessing, and does not go looking for a token it was not offered.
        var (registry, source) = ARegistry();
        registry.Challenge = "Basic realm=\"Registry\"";

        // Act & Assert
        var failure = await Assert.ThrowsAnyAsync<HttpRequestException>(() => source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false), CancellationToken.None));

        Assert.Contains("401", failure.Message);
        Assert.Equal([new RegistryHttpClientFactory.Request(RegistryHttpClientFactory.TagsUrl, null)], registry.Asked);
    }

    [Fact]
    public async Task OciReleaseSource_FailsWhenTheTokenEndpointRefuses()
    {
        // Arrange
        // A private image: the challenge is real, and the token it asks for is not something an anonymous
        // request is given.
        var (registry, source) = ARegistry();
        registry.TokenStatus = HttpStatusCode.Forbidden;

        // Act & Assert
        var failure = await Assert.ThrowsAnyAsync<HttpRequestException>(() => source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false), CancellationToken.None));

        Assert.Contains("token endpoint", failure.Message);
        Assert.DoesNotContain(registry.Asked, request => request.Authorization != null);
    }

    [Fact]
    public async Task OciReleaseSource_FailsWhenTheTokenEndpointAnswersWithoutAToken()
    {
        // Arrange
        var (registry, source) = ARegistry();
        registry.TokenBody = "{\"errors\":[{\"code\":\"UNAUTHORIZED\"}]}";

        // Act & Assert
        var failure = await Assert.ThrowsAnyAsync<HttpRequestException>(() => source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false), CancellationToken.None));

        Assert.Contains("without a token", failure.Message);
        Assert.DoesNotContain(registry.Asked, request => request.Authorization != null);
    }

    [Fact]
    public async Task OciReleaseSource_DatesAVersionAtTheCreatedDateItsManifestCarries()
    {
        // The tag list answers with names and never with when the image behind a name was built, so a version's
        // date is asked of the registry as a manifest, and the created annotation of that manifest is what the
        // version is published at. This registry writes one, which ends the search: nothing below a manifest that
        // carries a date is worth another request.
        var (registry, source) = ARegistry();

        // Act
        var (releases, dates) = await ScanThenDate(source, watch("ghcr.io", "org/image", "2.*", false));

        // Assert
        Assert.Single(releases);
        Assert.Equal(new DateTimeOffset(2026, 5, 30, 14, 53, 26, TimeSpan.Zero), dates["2.0.0"]);

        // Asked about: the one version the range kept, and not the tags it threw away - a manifest is a request
        // of its own, so it is made only for the versions this watch reports, which is what the watch tracks and
        // what the queue of undated versions works through.
        Assert.Equal([RegistryHttpClientFactory.ManifestUrl("2.0.0")], registry.Manifests);
        Assert.Empty(registry.Blobs);
        Assert.Equal(registry.Manifests.Single(), releases.Single().Url);
    }

    [Fact]
    public async Task OciReleaseSource_PublishesAtTheDateOfTheConfigItsManifestNames()
    {
        // The answer most registries and most builders actually give: a version of a multi-platform image is
        // handed over as an index of platforms, and an index that annotates no date says nothing about when the
        // platforms under it were built - writing a created annotation at all is the builder's choice, and ghcr.io
        // and Docker Hub make it for nothing. The config of one of those platforms is where the build that
        // produced it wrote its date, so the search goes down: the manifest, one of the manifests it is made of,
        // and the config blob that manifest is about.
        var (registry, source) = ARegistry();
        registry.ManifestBody = IndexOfPlatforms;

        // Act
        var (releases, dates) = await ScanThenDate(source, watch("ghcr.io", "org/image", "2.*", false));

        // Assert
        Assert.Single(releases);
        Assert.Equal(new DateTimeOffset(2026, 4, 14, 9, 41, 7, TimeSpan.Zero), dates["2.0.0"]);

        // Down the tree and no further: one platform of the index rather than every platform of it, since what is
        // wanted here is a date accurate to the minute, not a survey of when each platform was built.
        Assert.Equal(
            [RegistryHttpClientFactory.ManifestUrl("2.0.0"), RegistryHttpClientFactory.ChildUrl],
            registry.Manifests);
        Assert.Equal([RegistryHttpClientFactory.BlobUrl], registry.Blobs);

        // The blob travels with the token this scan already holds: the `pull` scope a tag list is answered with
        // covers reading this image's config as well as its manifests, so no exchange is started for it.
        var blob = registry.Asked.Single(request => request.Url == RegistryHttpClientFactory.BlobUrl);

        Assert.Equal("Bearer ghcr-token", blob.Authorization);
        Assert.Equal(1, registry.Asked.Count(request => request.Url == RegistryHttpClientFactory.TokenUrl));

        // A blob is asked for by digest, so it names no media type to pick an answer out of: the content type it
        // comes back with is the media type it was pushed with, and no promise about what is inside it.
        Assert.Null(blob.Accept);
    }

    [Fact]
    public async Task OciReleaseSource_LeavesAVersionUndatedWhenNoDateIsWrittenToRead()
    {
        // A registry that writes no date anywhere down the tree it hands over answers nothing, which is a thing
        // worth saying on its own: the version is looked for and stays with no published date rather than carrying
        // the moment of a scan off as the moment of a build. A manifest annotated with nothing, a config whose
        // created field is written in no form that reads as an instant, and a reproducible build that pins its
        // clock to the epoch rather than the time it ran at are three answers, and all three tell nothing about
        // when this version was published - so all three settle the version, which is what leaves it out of the
        // queue rather than back in it.

        var (empty, emptySource) = ARegistry();
        empty.ManifestBody = IndexOfPlatforms;
        // A platform that is a manifest of its own, and that manifest about no config at all: the end of this
        // tree, with nothing in any of it to date the version with.
        empty.ChildManifestBody = "{\"mediaType\":\"application/vnd.oci.image.manifest.v1+json\"}";

        var (listedEmpty, unannotated) = await ScanThenDate(emptySource, watch("ghcr.io", "org/image", "2.*", false));

        var (unreadable, unreadableSource) = ARegistry();
        unreadable.ManifestBody = IndexOfPlatforms;
        unreadable.BlobBody = "{\"created\":\"last tuesday\"}";

        var (listedUnreadable, miswritten) = await ScanThenDate(unreadableSource, watch("ghcr.io", "org/image", "2.*", false));

        var (epoch, epochSource) = ARegistry();
        epoch.ManifestBody = IndexOfPlatforms;
        epoch.BlobBody = "{\"created\":\"0001-01-01T00:00:00Z\"}";

        var (listedEpoch, pinned) = await ScanThenDate(epochSource, watch("ghcr.io", "org/image", "2.*", false));

        // Assert
        // A version each: the tag list is still answered, whatever the tree below it says.
        Assert.Equal(["2.0.0"], listedEmpty.Select(release => release.Version));
        Assert.Equal(["2.0.0"], listedUnreadable.Select(release => release.Version));
        Assert.Equal(["2.0.0"], listedEpoch.Select(release => release.Version));

        // Looked for and answered nothing, which is a different answer from a read that never got one: the
        // version is in each dictionary under a null date, which settles it, rather than being left out of it,
        // which would send it back to the queue.
        Assert.Null(unannotated.Single().Value);
        Assert.Null(miswritten.Single().Value);
        Assert.Null(pinned.Single().Value);

        // Only the tree that was walked, and only by the dating pass: no blob is asked for when the manifest
        // below the index names no config to ask about, and a blob that answers with a date nobody can read is
        // asked for once rather than chased any further down. A later scan of the same watch asks nothing at all,
        // since the version is settled and the source remembers the nothing against the digest.
        Assert.Equal([RegistryHttpClientFactory.ManifestUrl("2.0.0"), RegistryHttpClientFactory.ChildUrl], empty.Manifests);
        Assert.Empty(empty.Blobs);
        Assert.Equal([RegistryHttpClientFactory.BlobUrl], unreadable.Blobs);
        Assert.Equal([RegistryHttpClientFactory.BlobUrl], epoch.Blobs);
    }

    [Fact]
    public async Task OciReleaseSource_StillReportsTheVersionWhenTheRegistryRefusesTheDateReads()
    {
        // A manifest, and everything below it, are the requests of this source allowed to fail, and to fail
        // quietly: the version is already known from the tag list, so a registry that will not describe its images
        // - or has no manifest left for a tag it stopped keeping, or no blob under the digest one of its manifests
        // names - costs a published date and nothing else. The tag list keeps the opposite rule, where an
        // unanswered watch means an empty list and an empty list reads as an image that publishes nothing, which
        // for a watch an inventory scan made would remove the versions recorded for every image it failed to see.
        var (registry, source) = ARegistry();
        registry.ManifestBody = IndexOfPlatforms;
        registry.ManifestStatus = HttpStatusCode.Forbidden;

        var (refused, refusedDates) = await ScanThenDate(source, watch("ghcr.io", "org/image", "2.*", false));

        // A tag list that names a tag this registry no longer has a manifest for: same answer, no throw.
        registry.ManifestStatus = HttpStatusCode.OK;
        registry.ManifestBody = string.Empty;

        var (missing, missingDates) = await ScanThenDate(source, watch("ghcr.io", "org/image", "2.*", false));

        // A registry that hands over the tree and refuses the bottom of it: the version it named is still a version.
        var (bottom, bottomSource) = ARegistry();
        bottom.ManifestBody = IndexOfPlatforms;
        bottom.BlobStatus = HttpStatusCode.Forbidden;

        var (refusedBlob, refusedBlobDates) = await ScanThenDate(bottomSource, watch("ghcr.io", "org/image", "2.*", false));

        // Assert
        Assert.Equal(["2.0.0"], refused.Select(release => release.Version));
        Assert.Equal(["2.0.0"], missing.Select(release => release.Version));
        Assert.Equal(["2.0.0"], refusedBlob.Select(release => release.Version));

        // A refusal says nothing about the content, so it is no answer about a version's date either, and the
        // version is left out of the dates its watch was owed rather than answered with nothing among them: that
        // is what sends it back to the queue - up to `MaxAttempts` times - where a date a registry will never
        // write settles it instead (see `VersionDatingQueue.Requeue`).
        Assert.Empty(refusedDates);
        Assert.Empty(missingDates);
        Assert.Empty(refusedBlobDates);

        // A refusal at the top of the tree is not chased, and says nothing about this image worth remembering
        // against its digest forever: the version's manifest is asked for twice here - once refused with a status,
        // once answered with no manifest at all - and the platform under it never. The tag list of each scan is
        // what reported these versions, so an unanswered manifest costs nothing else about the watch.
        Assert.Equal(
            [RegistryHttpClientFactory.ManifestUrl("2.0.0"), RegistryHttpClientFactory.ManifestUrl("2.0.0")],
            registry.Manifests);
        Assert.Empty(registry.Blobs);
        Assert.Equal([RegistryHttpClientFactory.BlobUrl], bottom.Blobs);

        // And asked with the token the exchange for that image handed over: a refusal is a registry's answer, not
        // this source failing to ask about the version - and the dating pass asked with nothing new, since the
        // scan that read the tag list is what fetched the token.
        Assert.All(
            registry.Asked.Where(request => request.Url == RegistryHttpClientFactory.ManifestUrl("2.0.0")),
            request => Assert.Equal("Bearer ghcr-token", request.Authorization));
    }

    [Fact]
    public async Task OciReleaseSource_ReadsTheDateOfAVersionOnceWhileItsContentIsTheSame()
    {
        // A digest names content that cannot change underneath it, so the instant one version of one image was
        // built is a fact to keep for as long as this process lives rather than one to re-ask a registry for.
        // That matters more now a version can be asked about more than once - the queue of undated versions
        // requeues one a read refused, and a watch's backlog is worked through over several passes - and the
        // manifest of the tag is still asked for every time, since a tag is a mutable name and the digest the
        // registry answered with is what a remembered date is true of.
        var (registry, source) = ARegistry();
        registry.ManifestBody = IndexOfPlatforms;

        var (first, firstDates) = await ScanThenDate(source, watch("ghcr.io", "org/image", "2.*", false));
        var (second, secondDates) = await ScanThenDate(source, watch("ghcr.io", "org/image", "2.*", false));

        // Assert
        Assert.Equal(new DateTimeOffset(2026, 4, 14, 9, 41, 7, TimeSpan.Zero), firstDates["2.0.0"]);
        Assert.Equal(firstDates["2.0.0"], secondDates["2.0.0"]);

        // Two scans of this watch and two passes over its one version: the version's manifest asked for twice,
        // the date below it read once.
        Assert.Equal(
            [
                RegistryHttpClientFactory.ManifestUrl("2.0.0"),
                RegistryHttpClientFactory.ChildUrl,
                RegistryHttpClientFactory.ManifestUrl("2.0.0"),
            ],
            registry.Manifests);
        Assert.Equal([RegistryHttpClientFactory.BlobUrl], registry.Blobs);
    }

    [Fact]
    public async Task OciReleaseSource_RereadsTheDateOfAVersionWhoseContentWasRebuilt()
    {
        // Keyed on the digest the registry named rather than on the tag asked with: a tag re-pushed is new content
        // under a name this source has already dated, and answering it with the date of what used to be there
        // would report a fact about a version that is no longer published.
        var (registry, source) = ARegistry();
        registry.ManifestBody = IndexOfPlatforms;
        registry.DigestHeader = "sha256:first";

        var (_, pushed) = await ScanThenDate(source, watch("ghcr.io", "org/image", "2.*", false));

        registry.DigestHeader = "sha256:rebuild";
        registry.BlobBody = "{\"created\":\"2026-12-09T21:17:39Z\",\"architecture\":\"amd64\",\"os\":\"linux\"}";

        var (_, rebuilt) = await ScanThenDate(source, watch("ghcr.io", "org/image", "2.*", false));

        // Assert
        Assert.Equal(new DateTimeOffset(2026, 4, 14, 9, 41, 7, TimeSpan.Zero), pushed["2.0.0"]);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 21, 17, 39, TimeSpan.Zero), rebuilt["2.0.0"]);
        Assert.Equal(2, registry.Blobs.Count);
    }

    // A registry answering with a tag list of the length a test is asking about: versions only, since what is
    // being counted here is the requests a watch over many versions pays rather than what it filters out.
    private static string Tags(int count)
    {
        var names = string.Join(",", Enumerable.Range(0, count).Select(index => "\"" + "1." + index + ".0\""));

        return "{\"name\":\"org/image\",\"tags\":[" + names + "]}";
    }

    [Fact]
    public void OciReleaseSource_DatesVersionsAnswersWhetherTheWatchAsksForThem()
    {
        // Whether the requests a published date costs are worth making for this watch is a thing the watch says.
        // A watch made before the setting existed carries no key at all, and dated its versions as it always did
        // - which is what keeps the watches an inventory scan makes, which write no keys beyond the image they
        // name, dating as they did - while a form starts the field unticked, so a watch made today asks its
        // registry once for its tag list and nothing else.
        var source = new OciReleaseSource(new RegistryHttpClientFactory());

        Assert.True(source.DatesVersions(watch("ghcr.io", "org/image", "2.*", false)));
        Assert.True(source.DatesVersions(watch("ghcr.io", "org/image", "2.*", false, true)));
        Assert.False(source.DatesVersions(watch("ghcr.io", "org/image", "2.*", false, false)));
    }

    [Fact]
    public async Task OciReleaseSource_DatesNothingOfAWatchThatTurnedDatingOff()
    {
        // The whole of what the setting buys: a watch that does not ask for published dates asks its registry
        // once, for the tag list, and its versions are published at the moment this scan saw them - a date is
        // answered once rather than owed to a queue nobody wants, which is the difference between this watch and
        // one that asks for its dates and is reported with none at all.
        var (registry, source) = ARegistry();
        registry.Challenge = null;

        var before = DateTimeOffset.UtcNow;

        var releases = await source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false, false), CancellationToken.None);

        // Assert
        Assert.Equal(["1.29.0", "latest", "1-alpine", "2.0.0", "2.1.0-rc1"], releases.Select(release => release.Version));
        var settled = releases.Select(release => release.PublishedAt ?? DateTimeOffset.MinValue);
        Assert.All(settled, publishedAt => Assert.InRange(publishedAt, before, DateTimeOffset.UtcNow));
        Assert.All(releases, release => Assert.NotNull(release.PublishedAt));

        // One request for the whole watch, and no manifest among them - and there is nothing for the queue to
        // ask about later, which is what the source's answer and `DatesVersions` telling the drain to leave this
        // watch alone settle together.
        Assert.Equal(["https://ghcr.io/v2/org/image/tags/list"], registry.Asked.Select(request => request.Url));
        Assert.Empty(registry.Manifests);
    }

    [Fact]
    public async Task OciReleaseSource_ReportsItsVersionsBeforeDatingAnyOfThem()
    {
        // A wide range is the case the queue is for: dating the versions a watch keeps costs a manifest per
        // version - up to three for a multi-platform image that annotates nothing - which is how a watch over
        // many versions is carried into a registry's rate limit. So the tag list is the whole of a scan of a
        // dated watch: it answers every version the range keeps carrying no date at all, and the queue is what
        // populates them afterwards, in bounded batches (`VersionDatingQueue.BatchSize` per ask, pinned down in
        // `VersionDatingQueueTests`), which is what lets a hundred-version watch's first scan say what is new
        // immediately rather than holding that scan - and a "scan now" request - open for a request per version.
        var (registry, source) = ARegistry();
        registry.Challenge = null;
        registry.TagsBody = Tags(VersionDatingQueue.BatchSize + 5);

        var dating = watch("ghcr.io", "org/image", string.Empty, false, true);

        var releases = await source.CheckAsync(dating, CancellationToken.None);

        // Assert
        Assert.Equal(VersionDatingQueue.BatchSize + 5, releases.Count);
        Assert.All(releases, release => Assert.Null(release.PublishedAt));

        // One request - the tag list - and nothing below it: a scan of a dated watch asks a registry no date at
        // all, so the fast path cannot be carried into a rate limit by a watch whose range keeps many versions.
        Assert.Equal(["https://ghcr.io/v2/org/image/tags/list"], registry.Asked.Select(request => request.Url));
        Assert.Empty(registry.Manifests);

        List<string> kept = [.. releases.Select(release => release.Version)];

        var dated = await source.DateVersionsAsync(dating, kept, CancellationToken.None);

        // Everything the scan owed is answered by the pass, one manifest each, and without another tag list or a
        // second token exchange: what this process learned about that image is what the pass travels with.
        Assert.Equal(kept.Count, dated.Count);
        Assert.All(dated.Values, created =>
            Assert.Equal(new DateTimeOffset(2026, 5, 30, 14, 53, 26, TimeSpan.Zero), created));
        Assert.Equal(kept.Count, registry.Manifests.Count);
        Assert.Equal(1, registry.Asked.Count(request => request.Url == "https://ghcr.io/v2/org/image/tags/list"));
    }

    [Fact]
    public async Task OciReleaseSource_LeavesVersionsUndatedWhileARegistryWaitsOutItsWindow()
    {
        // A `429`, and the `Retry-After` that comes with it: a wait a pass can afford it sits out there and
        // then, and one it cannot ends that pass, which leaves the versions it has not reached in the queue rather
        // than pushing on a registry that has just said it is full. Undated is not lost here: the version is
        // stored, and stays owed to the queue until a later scan finds the window open again.
        var (registry, source) = ARegistry();
        registry.Challenge = null;
        registry.TagsBody = Tags(3);
        registry.ManifestStatus = HttpStatusCode.TooManyRequests;
        registry.Headers = new Dictionary<string, string[]> { ["Retry-After"] = ["3600"] };

        var dating = watch("ghcr.io", "org/image", string.Empty, false);

        var releases = await source.CheckAsync(dating, CancellationToken.None);

        // Assert
        Assert.Equal(3, releases.Count);
        Assert.All(releases, release => Assert.Null(release.PublishedAt));

        // The scan met no `429` at all, because a scan of a dated watch asks nothing but the tag list: the refusal
        // belongs to the pass that goes after dates, which is where the wait is worth spending.
        Assert.Equal(["https://ghcr.io/v2/org/image/tags/list"], registry.Asked.Select(request => request.Url));

        var first = await source.DateVersionsAsync(dating, ["1.0.0", "1.1.0", "1.2.0"], CancellationToken.None);

        // One manifest and no more: the wait this registry named is an hour, longer than a pass may sit out, so
        // the versions this pass has not reached are not asked about either - the queue spends the wait by leaving
        // them where they are, and a pass that asks nothing costs a full registry nothing.
        Assert.Empty(first);
        Assert.Single(registry.Manifests);

        var second = await source.DateVersionsAsync(dating, ["1.0.0", "1.1.0", "1.2.0"], CancellationToken.None);

        // Still the one manifest this registry refused: the quota is remembered for the process rather than
        // rediscovered per version, and `DateVersionsAsync` ends a pass it is handed while that window is open
        // rather than pushing on.
        Assert.Empty(second);
        Assert.Single(registry.Manifests);
    }

    [Fact]
    public async Task OciReleaseSource_SitsOutTheShortWaitARegistryAskedFor()
    {
        // A `Retry-After` of a second is a wait a dating pass can afford, and sitting it out is what makes the
        // header worth reading: the versions after the refusal are still asked about, rather than given up on
        // over a refusal a second apart. Measured, because what is pinned is that the source asked nothing while
        // the wait it named was open - about a second of the pass spent not asking.
        var (registry, source) = ARegistry();
        registry.Challenge = null;
        registry.TagsBody = Tags(2);
        registry.ManifestStatus = HttpStatusCode.TooManyRequests;
        registry.Headers = new Dictionary<string, string[]> { ["Retry-After"] = ["1"] };

        var before = DateTimeOffset.UtcNow;

        var dated = await source.DateVersionsAsync(
            watch("ghcr.io", "org/image", string.Empty, false),
            ["1.0.0", "1.1.0"],
            CancellationToken.None);

        // Assert
        // Both versions answered nothing this go - the only answer this registry gave was a refusal, and a
        // refusal sends a version back to the queue rather than settling it - and both were asked about, a second
        // apart. The loose bound is deliberate: the wait is measured from the answer that named it, so what is
        // pinned is a pass that stopped asking for about as long as the header asked for, not the exact millisecond
        // of a clock.
        Assert.Empty(dated);
        Assert.Equal(2, registry.Manifests.Count);
        Assert.True(DateTimeOffset.UtcNow - before >= TimeSpan.FromMilliseconds(900));
    }

    [Fact]
    public async Task OciReleaseSource_DatesNoVersionsWhileTheRegistrySaysItsWindowIsSpent()
    {
        // `X-RateLimit-Remaining` at its end, with `X-RateLimit-Limit` and `X-RateLimit-Reset` naming how full
        // the window is and when it refills: read off an answer that is not a refusal at all, which is the point
        // of those headers - a pass that can see the last of the budget stops there and never pays for the `429`
        // it is about to be handed. The watch is still answered, since what was asked for - the tag list - was.
        var (registry, source) = ARegistry();
        registry.Challenge = null;
        registry.TagsBody = Tags(3);
        registry.Headers = new Dictionary<string, string[]>
        {
            ["X-RateLimit-Limit"] = ["100"],
            ["X-RateLimit-Remaining"] = ["0"],
            ["X-RateLimit-Reset"] = [$"{DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds()}"],
        };

        var dating = watch("ghcr.io", "org/image", string.Empty, false);

        var releases = await source.CheckAsync(dating, CancellationToken.None);

        // Assert
        Assert.Equal(["1.0.0", "1.1.0", "1.2.0"], releases.Select(release => release.Version));
        Assert.All(releases, release => Assert.Null(release.PublishedAt));

        var dated = await source.DateVersionsAsync(dating, ["1.0.0", "1.1.0", "1.2.0"], CancellationToken.None);

        // Nothing owed and nothing asked: the tag list's own answer already said the window was spent, so the
        // pass that would have paid for a `429` stops at the header instead - and the versions stay in the queue
        // for a scan that finds it open.
        Assert.Empty(dated);
        Assert.Empty(registry.Manifests);
    }

    [Fact]
    public async Task OciReleaseSource_FailsWhenTheRegistryWontAnswerATagList()
    {
        // The tag list is the one read of this source that is never forgiven, whatever reason is given for
        // refusing it, and a `429` is a reason: an empty answer would read as an image that publishes nothing,
        // which for a watch an inventory scan made would remove the watch and the versions recorded for it. The
        // wait this registry named is still noted for the process, so the next scan does not walk into it.
        var (registry, source) = ARegistry();
        registry.Challenge = null;
        registry.TagsStatus = HttpStatusCode.TooManyRequests;
        registry.Headers = new Dictionary<string, string[]> { ["Retry-After"] = ["3600"] };

        // Act & Assert
        var failure = await Assert.ThrowsAnyAsync<HttpRequestException>(() => source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false), CancellationToken.None));

        Assert.Contains("429", failure.Message);
        Assert.Empty(registry.Manifests);
    }

    [Fact]
    public async Task OciReleaseSource_AsksAManifestTheRegistryFaultsOnAgain()
    {
        // A `500` blames this registry's server rather than this watch, so the read is asked for once more
        // inside the request that made it, after a delay that doubles each attempt - which is not what a `429`
        // is given: that one says the registry is full for every watch in this process, not that one read
        // hitched. What the retries cost is bounded, and the version survives either way.
        var (registry, source) = ARegistry();
        registry.Challenge = null;
        registry.TagsBody = Tags(1);
        registry.ManifestStatus = HttpStatusCode.InternalServerError;

        var dated = await source.DateVersionsAsync(watch("ghcr.io", "org/image", string.Empty, false), ["1.0.0"], CancellationToken.None);

        // Assert
        Assert.Equal(3, registry.Manifests.Count);

        // And the version answered with nothing, which is what sends it back to the queue rather than settling
        // it: a faulted read says nothing about what the content is, so it cannot answer what its date is.
        Assert.Empty(dated);
    }

    private static ReleaseWatchConfiguration watch(string registry, string image, string version, bool includePrerelease, bool? dateVersions = null)
    {
        var parameters = new Dictionary<string, string>
        {
            [OciReleaseParameters.RegistryKey] = registry,
            [OciReleaseParameters.ImageKey] = image,
            [OciReleaseParameters.VersionKey] = version,
            [OciReleaseParameters.IncludePrereleaseKey] = ParameterText.Of(includePrerelease),
        };

        // Left out entirely for most of these tests, which is what a watch made before `dateVersions` existed
        // looks like - and what the watches an inventory scan makes look like.
        if (dateVersions is not null)
        {
            parameters[OciReleaseParameters.DateVersionsKey] = ParameterText.Of(dateVersions.Value);
        }

        return new ReleaseWatchConfiguration
        {
            Name = $"{registry}/{image}",
            Type = OciReleaseSource.TypeName,
            Parameters = parameters,
        };
    }
}
