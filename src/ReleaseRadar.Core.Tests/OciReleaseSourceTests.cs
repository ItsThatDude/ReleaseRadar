using System.Net;
using ReleaseRadar.Core.Sources.Parameters;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

public class OciReleaseSourceTests
{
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
        var registry = new RegistryHttpClientFactory();
        var source = new OciReleaseSource(registry);

        // Act
        var releases = await source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false), CancellationToken.None);

        // Assert
        Assert.Equal(["1.29.0", "latest", "1-alpine", "2.0.0", "2.1.0-rc1"], releases.Select(r => r.Version));

        // Asked for: the tags, then the token the challenge names, then the tags again with it. The scope
        // travels as the registry spelled it, escaped, and the version's URL is the manifest of the image
        // the watch tracks.
        Assert.Equal(
        [
            new RegistryHttpClientFactory.Request(RegistryHttpClientFactory.TagsUrl, null),
            new RegistryHttpClientFactory.Request(RegistryHttpClientFactory.TokenUrl, null),
            new RegistryHttpClientFactory.Request(RegistryHttpClientFactory.TagsUrl, "Bearer ghcr-token"),
        ],
        registry.Asked);

        Assert.Equal("https://ghcr.io/v2/org/image/manifests/2.0.0", releases.Single(r => r.Version == "2.0.0").Url);
    }

    [Fact]
    public async Task OciReleaseSource_AsksWithoutATokenWhenTheRegistryAsksForNone()
    {
        // Arrange
        // A registry that answers the request outright is asked once, exactly as it was before the exchange:
        // nothing here is ghcr-specific, and nothing here costs a watch that needs no token.
        var registry = new RegistryHttpClientFactory();
        registry.Challenge = null;
        var source = new OciReleaseSource(registry);

        // Act
        var releases = await source.CheckAsync(watch("registry-1.docker.io", "library/nginx", string.Empty, false), CancellationToken.None);

        // Assert
        Assert.Equal(["1.29.0", "latest", "1-alpine", "2.0.0", "2.1.0-rc1"], releases.Select(r => r.Version));
        Assert.Equal(
            [new RegistryHttpClientFactory.Request("https://registry-1.docker.io/v2/library/nginx/tags/list", null)],
            registry.Asked);
    }

    [Fact]
    public async Task OciReleaseSource_ReadsEitherSpellingOfTheToken()
    {
        // Arrange
        // The same exchange, answered with the other spelling of the value.
        var registry = new RegistryHttpClientFactory();
        registry.TokenBody = "{\"access_token\":\"quay-token\",\"expires_in\":1200}";
        var source = new OciReleaseSource(registry);

        // Act
        var releases = await source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false), CancellationToken.None);

        // Assert
        Assert.NotEmpty(releases);
        Assert.Equal(RegistryHttpClientFactory.TagsUrl, registry.Asked[^1].Url);
        Assert.Equal("Bearer quay-token", registry.Asked[^1].Authorization);
    }

    [Fact]
    public async Task OciReleaseSource_FiltersTheTagsItWasGivenAsTheWatchAsks()
    {
        // Arrange
        // The registry answers with what it always answers with: versions among names nobody wrote as one.
        // A range keeps the versions the watch asked for and leaves those names out, and the pre-release
        // counts only when the watch asks for it - which holds whatever the exchange was.
        var registry = new RegistryHttpClientFactory();
        var source = new OciReleaseSource(registry);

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
        var registry = new RegistryHttpClientFactory();
        registry.Challenge = "Basic realm=\"Registry\"";
        var source = new OciReleaseSource(registry);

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
        var registry = new RegistryHttpClientFactory();
        registry.TokenStatus = HttpStatusCode.Forbidden;
        var source = new OciReleaseSource(registry);

        // Act & Assert
        var failure = await Assert.ThrowsAnyAsync<HttpRequestException>(() => source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false), CancellationToken.None));

        Assert.Contains("token endpoint", failure.Message);
        Assert.DoesNotContain(registry.Asked, request => request.Authorization != null);
    }

    [Fact]
    public async Task OciReleaseSource_FailsWhenTheTokenEndpointAnswersWithoutAToken()
    {
        // Arrange
        var registry = new RegistryHttpClientFactory();
        registry.TokenBody = "{\"errors\":[{\"code\":\"UNAUTHORIZED\"}]}";
        var source = new OciReleaseSource(registry);

        // Act & Assert
        var failure = await Assert.ThrowsAnyAsync<HttpRequestException>(() => source.CheckAsync(watch("ghcr.io", "org/image", string.Empty, false), CancellationToken.None));

        Assert.Contains("without a token", failure.Message);
        Assert.DoesNotContain(registry.Asked, request => request.Authorization != null);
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
