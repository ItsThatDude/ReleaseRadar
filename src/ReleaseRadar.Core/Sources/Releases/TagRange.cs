namespace ReleaseRadar.Core.Sources.Releases;

/// How a watch's `version` range is asked of one of the versions a source found. A range is a
/// <see cref="SemanticVersioning.Range"/>, but what a source found is a tag: a registry answers an image with
/// `latest` and `1-alpine`, and a repository tags a release `latest` as well. Asking the range about the tag
/// rather than parsing the tag first is what keeps such a name out of the range instead of ending the scan of
/// a watch that is otherwise answering fine: a source says it cannot answer by throwing, and a tag nobody wrote
/// as a version is not a source that failed.
public static class TagRange
{
    /// Whether a tag is in that range, read as loosely as the range allows - and whether a pre-release counts
    /// as one here, which is what the watch's `includePrerelease` answers.
    public static bool Satisfies(
        SemanticVersioning.Range range,
        string tag,
        bool includePrerelease)
    {
        return range.IsSatisfied(tag, true, includePrerelease);
    }
}
