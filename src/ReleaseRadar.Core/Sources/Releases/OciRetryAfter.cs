using System.Globalization;

namespace ReleaseRadar.Core.Sources.Releases;

// The `Retry-After` a registry answers a `429` with, read as the wait it names rather than the text it is
// written in, since both spellings the RFC allows are in use: a number of seconds, and an HTTP-date naming the
// instant to come back at. A `429` naming no wait at all answers `null`, which is the case the source guesses
// for itself, doubling what it guessed each time it is refused (see `OciReleaseSource`).
public static class OciRetryAfter
{
    // The longest wait a dating pass will sit out for a `Retry-After` it was asked to wait. A wait past it is
    // honored by ending the pass and leaving the versions it has not reached queued, which costs a full registry
    // nothing at all until the wait has gone by: `Retry-After: 3600` means the queue stops, not that it waits an
    // hour inside a scan (see `OciReleaseSource.QuotaOpenAsync`).
    public static readonly TimeSpan Patient = TimeSpan.FromSeconds(5);

    // The one format an HTTP-date is written in, and the format this header is allowed to use. Read as an
    // instant, so the wait is measured from the moment the request was made rather than from an hour later.
    private static readonly string[] Written = ["r"];

    public static TimeSpan? From(HttpResponseMessage response, DateTimeOffset askedAt)
    {
        var written = Value(response, "Retry-After");
        if (string.IsNullOrWhiteSpace(written))
        {
            return null;
        }

        // A whole number of seconds needs no clock of its own to read, and is the spelling the registries that
        // rate limit a tag list answer with.
        if (long.TryParse(written, out var seconds))
        {
            return TimeSpan.FromSeconds(Math.Max(seconds, 0));
        }

        if (!DateTime.TryParseExact(written, Written, CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp))
        {
            return null;
        }

        // An HTTP-date is always GMT, and `TryParseExact` hands back a clock with no zone on it at all, so it is
        // read at offset zero rather than against whatever clock this process happens to run on.
        var resets = new DateTimeOffset(DateTime.SpecifyKind(stamp, DateTimeKind.Unspecified), TimeSpan.Zero);

        // A registry naming an instant already gone by has spent its wait, not asked to be made to wait again.
        return resets > askedAt ? resets - askedAt : TimeSpan.Zero;
    }

    private static string? Value(HttpResponseMessage response, string header)
    {
        if (!response.Headers.TryGetValues(header, out var values))
        {
            return null;
        }

        return values.FirstOrDefault();
    }
}
