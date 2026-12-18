using ReleaseRadar.Core.Sources.Parameters;

namespace ReleaseRadar.Core.Sources.Releases;

/// The parameters a `github` watch carries, and what each one asks of the person filling in a form.
/// A source and its form read the same names out of here: the key a scan looks a value up under is the
/// key the form writes, so neither of them can drift away from the other, and the labels and defaults
/// the form shows have no second copy to keep in step either.
[SourceParameters(GitHubReleaseSource.TypeName)]
public sealed class GitHubReleaseParameters
{
    public const string OwnerKey = "owner";
    public const string RepositoryKey = "repo";
    public const string VersionKey = "version";
    public const string IncludePrereleaseKey = "includePrerelease";

    /// The account the repository belongs to.
    [SourceParameter(Key = OwnerKey, Hint = "microsoft", Order = 1)]
    public string Owner { get; set; } = string.Empty;

    /// The repository whose releases are listed. Spelled out here because a form should say "Repository",
    /// while the key stays the `repo` a watch has always stored it under.
    [SourceParameter(Key = RepositoryKey, Hint = "microsoft/vscode", Order = 2)]
    public string Repository { get; set; } = string.Empty;

    /// A version range to narrow the list down to. An empty range means "every tag", which is a useful
    /// watch, so this is not required.
    [SourceParameter(
        Key = VersionKey,
        Required = false,
        Hint = "9.*.*",
        Help = "Leave empty to accept every version.",
        Order = 3)]
    public string Version { get; set; } = string.Empty;

    /// Whether pre-releases count as versions. A flag is the text "true" on the wire, and a box to tick
    /// in a form, which is why it is a bool here and a string in a watch's parameters.
    [SourceParameter(
        Key = IncludePrereleaseKey,
        Kind = ParameterKind.Boolean,
        Required = false,
        Default = "false",
        Help = "A pre-release is a version like 1.2.3-beta.1.",
        Order = 4)]
    public bool IncludePrerelease { get; set; }

    /// The values a watch carries, as this class reads them.
    public static GitHubReleaseParameters ReadFrom(Dictionary<string, string> parameters)
    {
        return new GitHubReleaseParameters
        {
            Owner = parameters.GetValueOrDefault(OwnerKey, string.Empty),
            Repository = parameters.GetValueOrDefault(RepositoryKey, string.Empty),
            Version = parameters.GetValueOrDefault(VersionKey, string.Empty),
            IncludePrerelease = ParameterText.IsEnabled(parameters.GetValueOrDefault(IncludePrereleaseKey)),
        };
    }
}
