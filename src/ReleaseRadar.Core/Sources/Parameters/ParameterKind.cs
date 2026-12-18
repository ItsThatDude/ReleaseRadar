namespace ReleaseRadar.Core.Sources.Parameters;

/// What a parameter is for, which is what the watch forms read to pick the control they show for it.
/// The kind is about the value rather than the size of the box: a flag is stored as the text "true"
/// because a watch's parameters are a dictionary of strings, so it deserves a checkbox instead of a
/// box the user has to type a word into.
public enum ParameterKind
{
    /// Free text: a name, a path, a version range.
    Text,

    /// An endpoint to fetch, so the form can use a URL box and a browser can tell "example.com" from
    /// "https://example.com/releases".
    Url,

    /// On or off, stored as "true" or "false".
    Boolean,
}
