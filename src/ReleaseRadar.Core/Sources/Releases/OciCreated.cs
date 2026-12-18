using System.Globalization;

namespace ReleaseRadar.Core.Sources.Releases;

/// The instant a registry says an image was built, read from either of the two places it is written: the
/// `org.opencontainers.image.created` annotation of a manifest, and the `created` field of the config blob one
/// of its manifests names. Nothing obliges a registry to write either one - the annotation is a choice the
/// builder makes rather than something a registry adds, and most builders make it - so both answers arrive as
/// text that may be absent, may be written in no recognisable form, or may be written as a placeholder instead
/// of a date. A date that cannot be read contributes nothing here rather than ending the scan of a watch that
/// tracks this image: the version is already known, and only its published date is at stake (see
/// `OciReleaseSource`, which falls back to the moment its scan saw the version).
public static class OciCreated
{
    // A build date implausible enough to be a placeholder rather than a date. A build pinned for reproducibility
    // writes the epoch instead of a clock - `0001-01-01T00:00:00Z`, or `1970-01-01T00:00:00Z` - and a container
    // image older than 2013 is not a thing any watch here can be tracking, so a date at or below this one tells
    // nothing about when this version was published.
    private static readonly DateTimeOffset EarliestPlausibleBuild = new(2013, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// A created date read as an instant: nothing for a value that is absent, is not written as a date, or is
    /// written as the placeholder a pinned build writes instead of one.
    public static DateTimeOffset? Parse(string? written)
    {
        if (string.IsNullOrEmpty(written))
        {
            return null;
        }

        DateTime parsed;

        // The instant form the spec asks a registry to write, and the form every timestamp in this application
        // is read from. `AssumeUniversal` is not a preference here: a value written without an offset is read as
        // UTC rather than as the time of whatever machine this scan happens to run on, and an answer that moves
        // with the clock it is read on is worse than no answer, which the fallback gives either way.
        if (!DateTime.TryParse(
            written,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out parsed))
        {
            return null;
        }

        var created = new DateTimeOffset(parsed);

        if (created < EarliestPlausibleBuild)
        {
            return null;
        }

        return created;
    }
}
