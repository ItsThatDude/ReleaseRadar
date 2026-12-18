using ReleaseRadar.Core.Sources.Parameters;

namespace ReleaseRadar.Core.Sources.Releases;

/// The parameters an `oci` watch carries: which registry to ask, which image to ask it about, and how
/// to narrow the tags it answers with. Declared once here, so the watches an inventory scan creates
/// (see `OciReleaseWatches`) and the form a person fills in cannot
/// disagree about a key's spelling.
[SourceParameters(OciReleaseSource.TypeName)]
public sealed class OciReleaseParameters
{
    public const string RegistryKey = "registry";
    public const string ImageKey = "image";
    public const string VersionKey = "version";
    public const string IncludePrereleaseKey = "includePrerelease";
    public const string DateVersionsKey = "dateVersions";

    /// The registry to fetch the tag list from. A host name, so the form gives it a URL box; Docker Hub
    /// is spelled `registry-1.docker.io` there.
    [SourceParameter(
        Key = RegistryKey,
        Kind = ParameterKind.Url,
        Hint = "registry-1.docker.io",
        Order = 1)]
    public string Registry { get; set; } = string.Empty;

    /// The image within that registry. Official Docker Hub images live under `library/`.
    [SourceParameter(Key = ImageKey, Hint = "library/nginx", Order = 2)]
    public string Image { get; set; } = string.Empty;

    /// A version range to narrow the tags down to. Not required: an empty range accepts every tag, which
    /// includes ones that are not versions ("latest"), and that is what a watch created for an observed
    /// image gets until someone narrows it.
    [SourceParameter(
        Key = VersionKey,
        Required = false,
        Hint = "*.*",
        Help = "Leave empty to accept every tag.",
        Order = 3)]
    public string Version { get; set; } = string.Empty;

    /// Whether pre-releases count as versions.
    [SourceParameter(
        Key = IncludePrereleaseKey,
        Kind = ParameterKind.Boolean,
        Required = false,
        Default = "false",
        Help = "A pre-release is a tag like 1.2.3-beta.1.",
        Order = 4)]
    public bool IncludePrerelease { get; set; }

    /// Whether this watch may spend the requests a published date costs to date the versions it found. A registry
    /// answers a tag list with names alone, so a date costs one manifest per version the range kept - and one
    /// more read per multi-platform image, which is the majority for any popular one - which is what carries a
    /// watch into a registry's rate limit (see `OciReleaseSource`).
    ///
    /// The two answers a watch can give without saying anything differ on purpose: a watch written before this
    /// flag existed carries no key at all, and dated its versions as it always did, while a form offering the
    /// field starts unticked, since a watch made today should not pay for those requests until someone asks for
    /// the dates (see `ParameterText.IsEnabled`'s `whenUnset`).
    [SourceParameter(
        Key = DateVersionsKey,
        Label = "Date versions",
        Kind = ParameterKind.Boolean,
        Required = false,
        Default = "false",
        Help = "Ask for the manifest of every version the range kept to read when that image was built. "
            + "Off, the versions a watch reports are published at the moment the scan saw them, and the "
            + "registry is asked once, for the tag list. On, dates are read a batch at a time, after the "
            + "scan has reported the versions, so a watch over many versions stays fast to report and fills "
            + "its dates in afterwards. Off by default.",
        Order = 5)]
    public bool DateVersions { get; set; }

    /// The values a watch carries, as this class reads them.
    public static OciReleaseParameters ReadFrom(Dictionary<string, string> parameters)
    {
        return new OciReleaseParameters
        {
            Registry = parameters.GetValueOrDefault(RegistryKey, string.Empty),
            Image = parameters.GetValueOrDefault(ImageKey, string.Empty),
            Version = parameters.GetValueOrDefault(VersionKey, string.Empty),
            IncludePrerelease = ParameterText.IsEnabled(parameters.GetValueOrDefault(IncludePrereleaseKey)),

            // No key at all is a watch made before this flag existed, and such a watch dated its versions:
            // only a watch that says `false` stops dating them.
            DateVersions = ParameterText.IsEnabled(parameters, DateVersionsKey, whenUnset: true),
        };
    }
}
