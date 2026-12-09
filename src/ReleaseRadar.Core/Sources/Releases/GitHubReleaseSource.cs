using System.Net.Http.Json;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Sources.Releases;

public class GitHubReleaseSource : HttpReleaseSource
{
    public override string Type => "github";

    public GitHubReleaseSource(IHttpClientFactory clientFactory)
        : base(clientFactory) {}

    public override async Task<IReadOnlyList<ReleaseEvent>> CheckAsync(
        ReleaseWatchConfiguration config,
        CancellationToken token)
    {
        var _http = HttpClientFactory.CreateClient(nameof(GitHubReleaseSource));

        var owner = config.Parameters.GetValueOrDefault("owner", "");
        var repo = config.Parameters.GetValueOrDefault("repo", "");
        var includePrerelease = config.Parameters.GetValueOrDefault("includePrerelease", "");
        var version = config.Parameters.GetValueOrDefault("version", "");

        var url = $"https://api.github.com/repos/{owner}/{repo}/releases";

        var releases = await _http.GetFromJsonAsync<List<GitHubRelease>>(url, token);

        if (releases == null)
        {
            return [];
        }

        var linq = releases.AsQueryable();

        if (!string.IsNullOrWhiteSpace(version)) {
            var semver = new SemanticVersioning.Range(version);
            linq = linq.Where(v => semver.IsSatisfied(SemanticVersioning.Version.Parse(v.TagName, true), includePrerelease == "true"));
        }

        return linq
            .Select(r => new ReleaseEvent
            {
                Version = r.TagName,
                PublishedAt = r.PublishedAt,
                Url = r.HtmlUrl
            }).ToList();
    }
}