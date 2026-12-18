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

    private static ReleaseWatchConfiguration watch(string registry, string image, string version, bool includePrerelease)
    {
        return new ReleaseWatchConfiguration
        {
            Name = $"{registry}/{image}",
            Type = OciReleaseSource.TypeName,
            Parameters = new Dictionary<string, string>
            {
                [OciReleaseParameters.RegistryKey] = registry,
                [OciReleaseParameters.ImageKey] = image,
                [OciReleaseParameters.VersionKey] = version,
                [OciReleaseParameters.IncludePrereleaseKey] = ParameterText.Of(includePrerelease),
            },
        };
    }
}
