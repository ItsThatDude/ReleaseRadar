using System.Net.Http.Json;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Sources.Releases;

public class GitHubReleaseSource : HttpReleaseSource
{
    // The type name a watch uses to pick this source. The parameters it reads are declared in
    // GitHubReleaseParameters, which is marked with this name, so the form and the scan share them.
    public const string TypeName = "github";

    public override string Type => TypeName;

    public GitHubReleaseSource(IHttpClientFactory clientFactory)
        : base(clientFactory) {}

    public override async Task<IReadOnlyList<Release>> CheckAsync(
        ReleaseWatchConfiguration config,
        CancellationToken token)
    {
        var _http = HttpClientFactory.CreateClient(nameof(GitHubReleaseSource));

        var parameters = GitHubReleaseParameters.ReadFrom(config.Parameters);

        var url = $"https://api.github.com/repos/{parameters.Owner}/{parameters.Repository}/releases";

        var releases = await _http.GetFromJsonAsync<List<GitHubRelease>>(url, token);

        if (releases == null)
        {
            return [];
        }

        var linq = releases.AsQueryable();

        if (!string.IsNullOrWhiteSpace(parameters.Version)) {
            var semver = new SemanticVersioning.Range(parameters.Version);

            // A tag name that is not a version at all - `latest`, a name a repository uses for something else
            // - is out of the range rather than an error (see `TagRange`).
            linq = linq.Where(v => TagRange.Satisfies(semver, v.TagName, parameters.IncludePrerelease));
        }

        return linq
            .Select(r => new Release
            {
                Version = r.TagName,
                PublishedAt = r.PublishedAt,
                Url = r.HtmlUrl
            }).ToList();
    }
}