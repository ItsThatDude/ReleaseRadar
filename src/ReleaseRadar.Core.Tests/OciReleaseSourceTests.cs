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
        var releases = await source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false), CancellationToken.None);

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

        // Then the manifest of every version the watch kept - and each asked with that same token. The `pull`
        // scope a tag list is answered with already covers reading an image's manifests, so the token is fetched
        // once for the scan rather than once per request. These manifests carry their own created date, so none
        // of them is followed up: a source that already has the date does not go one level deeper.
        expected.AddRange(
            kept.Select(tag => new RegistryHttpClientFactory.Request(
                RegistryHttpClientFactory.ManifestUrl(tag),
                "Bearer ghcr-token",
                OciManifest.AcceptHeader)));

        Assert.Equal(expected, registry.Asked);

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
        var releases = await source.CheckAsync(watch("registry-1.docker.io", "library/nginx", string.Empty, false), CancellationToken.None);

        // Assert
        Assert.Equal(["1.29.0", "latest", "1-alpine", "2.0.0", "2.1.0-rc1"], releases.Select(r => r.Version));

        // The tag list is asked for once and with nothing to carry it, exactly as it was before the exchange:
        // nothing here is ghcr-specific, and nothing here costs a watch that needs no token. The manifests of
        // the versions that list named are asked the same way, still with nothing to carry.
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
        var releases = await source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false), CancellationToken.None);

        // Assert
        Assert.NotEmpty(releases);

        // The request for the tags is the one carrying the token under the other spelling, and the requests
        // after it carry that same token - the last of them a manifest, which is where the extra reads turn out
        // to travel with the token the tag exchange fetched rather than starting another one.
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
    public async Task OciReleaseSource_PublishesAtTheDateItsManifestCarries()
    {
        // The tag list answers with names and never with when the image behind a name was built, so a version
        // the watch keeps is asked of the registry once more as a manifest, and the created annotation of that
        // manifest is the date the release is published at. This registry writes one, which ends the search:
        // nothing below a manifest that carries a date is worth another request.
        var (registry, source) = ARegistry();

        // Act
        var releases = await source.CheckAsync(watch("ghcr.io", "org/image", "2.*", false), CancellationToken.None);

        // Assert
        Assert.Equal(new DateTimeOffset(2026, 5, 30, 14, 53, 26, TimeSpan.Zero), Assert.Single(releases).PublishedAt);

        // Asked about: the one version the range kept, and not the tags it threw away - a manifest is a request
        // of its own, so it is made only for the versions this watch reports, which is what the watch tracks and
        // the scan repeats on its interval.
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
        var releases = await source.CheckAsync(watch("ghcr.io", "org/image", "2.*", false), CancellationToken.None);

        // Assert
        Assert.Equal(new DateTimeOffset(2026, 4, 14, 9, 41, 7, TimeSpan.Zero), Assert.Single(releases).PublishedAt);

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
    public async Task OciReleaseSource_PublishesAtTheScanDateWhenNoDateIsWrittenToRead()
    {
        // A registry that writes no date anywhere down the tree it hands over leaves the version published at
        // the moment this scan asked for it - what every oci release carried before - and no version is lost over
        // it: a manifest annotated with nothing, a config whose created field is written in no form that reads
        // as an instant, and a reproducible build that pins its clock to the epoch rather than the time it ran at
        // are three answers, and all three tell nothing about when this version was published.
        var before = DateTimeOffset.UtcNow;

        var (empty, emptySource) = ARegistry();
        empty.ManifestBody = IndexOfPlatforms;
        // A platform that is a manifest of its own, and that manifest about no config at all: the end of this
        // tree, with nothing in any of it to date the version with.
        empty.ChildManifestBody = "{\"mediaType\":\"application/vnd.oci.image.manifest.v1+json\"}";

        var unannotated = await emptySource.CheckAsync(watch("ghcr.io", "org/image", "2.*", false), CancellationToken.None);

        var (unreadable, unreadableSource) = ARegistry();
        unreadable.ManifestBody = IndexOfPlatforms;
        unreadable.BlobBody = "{\"created\":\"last tuesday\"}";

        var miswritten = await unreadableSource.CheckAsync(watch("ghcr.io", "org/image", "2.*", false), CancellationToken.None);

        var (epoch, epochSource) = ARegistry();
        epoch.ManifestBody = IndexOfPlatforms;
        epoch.BlobBody = "{\"created\":\"0001-01-01T00:00:00Z\"}";

        var pinned = await epochSource.CheckAsync(watch("ghcr.io", "org/image", "2.*", false), CancellationToken.None);

        var after = DateTimeOffset.UtcNow;

        // Assert
        Assert.Equal(["2.0.0"], unannotated.Select(r => r.Version));
        Assert.Equal(["2.0.0"], miswritten.Select(r => r.Version));
        Assert.Equal(["2.0.0"], pinned.Select(r => r.Version));

        Assert.InRange(unannotated.Single().PublishedAt, before, after);
        Assert.InRange(miswritten.Single().PublishedAt, before, after);
        Assert.InRange(pinned.Single().PublishedAt, before, after);

        // Only the tree that was walked: no blob is asked for when the manifest below the index names no config
        // to ask about, and a blob that answers with a date nobody can read is asked for once rather than chased
        // any further down.
        Assert.Equal([RegistryHttpClientFactory.ManifestUrl("2.0.0"), RegistryHttpClientFactory.ChildUrl], empty.Manifests);
        Assert.Empty(empty.Blobs);
        Assert.Equal([RegistryHttpClientFactory.BlobUrl], unreadable.Blobs);
        Assert.Equal([RegistryHttpClientFactory.BlobUrl], epoch.Blobs);
    }

    [Fact]
    public async Task OciReleaseSource_StillReportsTheVersionWhenTheRegistryRefusesTheManifest()
    {
        // The manifest, and everything below it, are the requests of this scan allowed to fail, and to fail quietly:
        // the version is already known from the tag list, so a registry that will not describe its images - or has
        // no manifest left for a tag it stopped keeping, or no blob under the digest one of its manifests names -
        // costs a published date and nothing else. The tag list keeps the opposite rule, where an unanswered watch
        // means an empty list and an empty list reads as an image that publishes nothing, which for a watch an
        // inventory scan made would remove the versions recorded for every image it failed to see.
        var (registry, source) = ARegistry();
        registry.ManifestBody = IndexOfPlatforms;
        registry.ManifestStatus = HttpStatusCode.Forbidden;

        var before = DateTimeOffset.UtcNow;

        var refused = await source.CheckAsync(watch("ghcr.io", "org/image", "2.*", false), CancellationToken.None);

        // A tag list that names a tag this registry no longer has a manifest for: same answer, no throw.
        registry.ManifestStatus = HttpStatusCode.OK;
        registry.ManifestBody = string.Empty;

        var missing = await source.CheckAsync(watch("ghcr.io", "org/image", "2.*", false), CancellationToken.None);

        // A registry that hands over the tree and refuses the bottom of it: the version it named is still a version.
        var (bottom, bottomSource) = ARegistry();
        bottom.ManifestBody = IndexOfPlatforms;
        bottom.BlobStatus = HttpStatusCode.Forbidden;

        var refusedBlob = await bottomSource.CheckAsync(watch("ghcr.io", "org/image", "2.*", false), CancellationToken.None);

        var after = DateTimeOffset.UtcNow;

        // Assert
        Assert.Equal(["2.0.0"], refused.Select(r => r.Version));
        Assert.Equal(["2.0.0"], missing.Select(r => r.Version));
        Assert.Equal(["2.0.0"], refusedBlob.Select(r => r.Version));

        Assert.InRange(refused.Single().PublishedAt, before, after);
        Assert.InRange(missing.Single().PublishedAt, before, after);
        Assert.InRange(refusedBlob.Single().PublishedAt, before, after);

        // A refusal at the top of the tree is not chased, and says nothing about this image worth remembering
        // against its digest forever: the version's manifest is asked for twice here - once refused with a status,
        // once answered with no manifest at all - and the platform under it never.
        Assert.Equal(
            [RegistryHttpClientFactory.ManifestUrl("2.0.0"), RegistryHttpClientFactory.ManifestUrl("2.0.0")],
            registry.Manifests);
        Assert.Empty(registry.Blobs);
        Assert.Equal([RegistryHttpClientFactory.BlobUrl], bottom.Blobs);

        // And asked with the token that scan's exchange handed over: a refusal is a registry's answer, not this
        // source failing to ask about the version.
        Assert.All(
            registry.Asked.Where(request => request.Url == RegistryHttpClientFactory.ManifestUrl("2.0.0")),
            request => Assert.Equal("Bearer ghcr-token", request.Authorization));
    }

    [Fact]
    public async Task OciReleaseSource_ReadsTheDateOfAVersionOnceWhileItsContentIsTheSame()
    {
        // A digest names content that cannot change underneath it, and a stored version is never rewritten, so
        // the instant one version of one image was built is a fact to keep for as long as this process lives
        // rather than one to re-ask a registry for on every interval: a wide version range would otherwise pay
        // two requests per version per scan to date versions the feed already carries. The manifest of the tag
        // is still asked for, since a tag is a mutable name and the digest the registry answered with is what a
        // remembered date is true of.
        var (registry, source) = ARegistry();
        registry.ManifestBody = IndexOfPlatforms;

        var first = await source.CheckAsync(watch("ghcr.io", "org/image", "2.*", false), CancellationToken.None);
        var second = await source.CheckAsync(watch("ghcr.io", "org/image", "2.*", false), CancellationToken.None);

        // Assert
        Assert.Equal(new DateTimeOffset(2026, 4, 14, 9, 41, 7, TimeSpan.Zero), first.Single().PublishedAt);
        Assert.Equal(first.Single().PublishedAt, second.Single().PublishedAt);

        // Two scans of this watch: the version's manifest asked for twice, the date below it read once.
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

        var pushed = await source.CheckAsync(watch("ghcr.io", "org/image", "2.*", false), CancellationToken.None);

        registry.DigestHeader = "sha256:rebuild";
        registry.BlobBody = "{\"created\":\"2026-12-09T21:17:39Z\",\"architecture\":\"amd64\",\"os\":\"linux\"}";

        var rebuilt = await source.CheckAsync(watch("ghcr.io", "org/image", "2.*", false), CancellationToken.None);

        // Assert
        Assert.Equal(new DateTimeOffset(2026, 4, 14, 9, 41, 7, TimeSpan.Zero), pushed.Single().PublishedAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 21, 17, 39, TimeSpan.Zero), rebuilt.Single().PublishedAt);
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
        // once, for the tag list, whatever the range it carries keeps, and what its versions are published at
        // stays the moment this scan asked - which is what every oci version meant before.
        var (registry, source) = ARegistry();
        registry.Challenge = null;

        var before = DateTimeOffset.UtcNow;

        var releases = await source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false, false), CancellationToken.None);

        // Assert
        Assert.Equal(["1.29.0", "latest", "1-alpine", "2.0.0", "2.1.0-rc1"], releases.Select(r => r.Version));
        Assert.All(releases, release => Assert.InRange(release.PublishedAt, before, DateTimeOffset.UtcNow));

        // One request for the whole watch, and no manifest among them.
        Assert.Equal(["https://ghcr.io/v2/org/image/tags/list"], registry.Asked.Select(request => request.Url));
        Assert.Empty(registry.Manifests);
    }

    [Fact]
    public async Task OciReleaseSource_DatesTheVersionsOfAWideWatchInBatchesAfterTheTagList()
    {
        // A wide range is the case the queue is for: dating every version a watch keeps on every interval costs
        // a manifest per version, which is how a watch is carried into a registry's rate limit. A scan reports
        // what its tag list named and dates one bounded batch of it, and the versions it left are what the drain
        // works through afterwards - asked for directly here, which is what that pass does with them.
        var (registry, source) = ARegistry();
        registry.Challenge = null;
        registry.TagsBody = Tags(VersionDatingQueue.BatchSize + 5);

        var ticking = watch("ghcr.io", "org/image", string.Empty, false, true);

        var before = DateTimeOffset.UtcNow;

        var releases = await source.CheckAsync(ticking, CancellationToken.None);

        // Assert
        Assert.Equal(VersionDatingQueue.BatchSize + 5, releases.Count);

        // The first batch dated from the manifest each of its versions was asked for, and the rest still owed a
        // date: the scan paid one request per version of one batch, plus the tag list, and no more.
        Assert.All(releases.Take(VersionDatingQueue.BatchSize), release =>
            Assert.Equal(new DateTimeOffset(2026, 5, 30, 14, 53, 26, TimeSpan.Zero), release.PublishedAt));
        Assert.All(releases.Skip(VersionDatingQueue.BatchSize), release =>
            Assert.InRange(release.PublishedAt, before, DateTimeOffset.UtcNow));
        Assert.Equal(VersionDatingQueue.BatchSize, registry.Manifests.Count);

        List<string> left = [.. releases.Skip(VersionDatingQueue.BatchSize).Select(release => release.Version)];

        var dated = await source.DateVersionsAsync(ticking, left, CancellationToken.None);

        // The versions this scan left, answered now - and asked for without another tag list or a second token
        // exchange, since what this process already learned about that image is what the pass travels with.
        Assert.Equal(left.Count, dated.Count);
        Assert.All(dated.Values, created => Assert.Equal(new DateTimeOffset(2026, 5, 30, 14, 53, 26, TimeSpan.Zero), created));
        Assert.Equal(VersionDatingQueue.BatchSize + left.Count, registry.Manifests.Count);
        Assert.Equal(1, registry.Asked.Count(request => request.Url == "https://ghcr.io/v2/org/image/tags/list"));
    }

    [Fact]
    public async Task OciReleaseSource_LeavesVersionsUndatedWhileARegistryWaitsOutItsWindow()
    {
        // A `429`, and the `Retry-After` that comes with it: a wait one pass can afford it sits out there and
        // then, and one it cannot ends that pass, which leaves the versions it has not reached queued rather
        // than pushing on a registry that has just said it is full. Undated is not lost here: the version keeps
        // the moment this scan saw it, and its date stays owed to the queue for the next scan.
        var (registry, source) = ARegistry();
        registry.Challenge = null;
        registry.TagsBody = Tags(3);
        registry.ManifestStatus = HttpStatusCode.TooManyRequests;
        registry.Headers = new Dictionary<string, string[]> { ["Retry-After"] = ["3600"] };

        var before = DateTimeOffset.UtcNow;

        var releases = await source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false), CancellationToken.None);

        // Assert
        Assert.Equal(3, releases.Count);
        Assert.All(releases, release => Assert.InRange(release.PublishedAt, before, DateTimeOffset.UtcNow));

        // One manifest and no more: the wait this registry named is longer than a pass may sit out, so the
        // versions left undated are not asked about again here either - the queue is what spends the wait,
        // and a pass that asks nothing costs a full registry nothing.
        Assert.Single(registry.Manifests);

        Assert.Empty(await source.DateVersionsAsync(
            watch("ghcr.io", "org/image", string.Empty, false),
            ["1.0.0"],
            CancellationToken.None));

        // Still the one manifest this registry refused, and the queue asked about nothing while its wait was
        // open: `DateVersionsAsync` ends the pass it was handed rather than pushing on.
        Assert.Single(registry.Manifests);
    }

    [Fact]
    public async Task OciReleaseSource_SitsOutTheShortWaitARegistryAskedFor()
    {
        // A `Retry-After` of a second is a wait this pass can afford, and sitting it out is what makes the
        // header worth reading: the versions that follow are dated rather than given up on over a refusal a
        // second apart. Measured, because what is being pinned is that the source asked nothing while the
        // wait it named was open.
        var (registry, source) = ARegistry();
        registry.Challenge = null;
        registry.TagsBody = Tags(2);
        registry.ManifestStatus = HttpStatusCode.TooManyRequests;
        registry.Headers = new Dictionary<string, string[]> { ["Retry-After"] = ["1"] };

        var before = DateTimeOffset.UtcNow;

        await source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false), CancellationToken.None);

        // The versions are dated rather than given up on, and the wait was sat out rather than skipped. Measured
        // loosely on purpose: the wait is measured from the answer that named it, so what is pinned here is that
        // about a second of asking stopped in the middle of the pass, not the exact millisecond of a clock.
        Assert.Equal(2, registry.Manifests.Count);
        Assert.True(DateTimeOffset.UtcNow - before >= TimeSpan.FromMilliseconds(900));
    }

    [Fact]
    public async Task OciReleaseSource_DatesNoVersionsWhileTheRegistrySaysItsWindowIsSpent()
    {
        // `X-RateLimit-Remaining` at its end with `X-RateLimit-Limit` and `X-RateLimit-Reset` naming how full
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

        var before = DateTimeOffset.UtcNow;

        var releases = await source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false), CancellationToken.None);

        // Assert
        Assert.Equal(["1.0.0", "1.1.0", "1.2.0"], releases.Select(release => release.Version));
        Assert.All(releases, release => Assert.InRange(release.PublishedAt, before, DateTimeOffset.UtcNow));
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

        var before = DateTimeOffset.UtcNow;

        var releases = await source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false), CancellationToken.None);

        // Assert
        Assert.Single(releases);
        Assert.InRange(releases.Single().PublishedAt, before, DateTimeOffset.UtcNow);
        Assert.Equal(3, registry.Manifests.Count);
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
