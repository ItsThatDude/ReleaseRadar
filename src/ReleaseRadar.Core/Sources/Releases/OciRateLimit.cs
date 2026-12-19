using System.Globalization;

namespace ReleaseRadar.Core.Sources.Releases;

// The budget a registry publishes about its own requests: `X-RateLimit-Limit` says how many a window holds,
// `X-RateLimit-Remaining` how many of them are left, and `X-RateLimit-Reset` the instant they are filled again.
// Read off every answer rather than only a `429`, which is the point of them: a watch keeping a thousand
// versions says so with these headers long before the registry refuses one of its requests, and a dating pass
// that stops where they name stops short of the refusal (see `OciReleaseSource`).
public static class OciRateLimit
{
    // The one format an `X-RateLimit-Reset` written as an HTTP-date uses, which is also the format the RFC
    // allows a `Retry-After` to use.
    private static readonly string[] Written = ["r"];

    // Reads of the budget worth stopping a pass for. A version costs a manifest and, for the multi-platform
    // images most registries serve, one read more below it, so the last handful of a window is spent by the
    // next version a pass would ask about; a tenth of the window is where a pass stops rather than the last
    // request of it. A `Remaining` of zero is the same answer spelled exactly, and read without a `Limit` to
    // compare against.
    public static bool Spent(HttpResponseMessage response)
    {
        var remaining = Of(response, "X-RateLimit-Remaining");
        if (remaining == 0)
        {
            return true;
        }

        var limit = Of(response, "X-RateLimit-Limit");
        return remaining is not null
            && limit is not null
            && limit > 0
            && remaining * 10 <= limit;
    }

    // The instant the window refills, spelled the way registries spell it - the seconds since the epoch - or as
    // an HTTP-date, or as an instant. Nothing for a registry that publishes how much of its budget is left but
    // not when it is refilled, which the source answers with the wait it guesses for itself (see `OciRetryAfter`).
    public static DateTimeOffset? ResetsAt(HttpResponseMessage response, DateTimeOffset askedAt)
    {
        var written = Value(response, "X-RateLimit-Reset");
        if (string.IsNullOrWhiteSpace(written))
        {
            return null;
        }

        if (long.TryParse(written, out var seconds))
        {
            return DateTimeOffset.UnixEpoch.AddSeconds(Math.Max(seconds, 0));
        }

        if (DateTime.TryParseExact(written, Written, CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp))
        {
            // An HTTP-date is always GMT, and `TryParseExact` hands back a clock with no zone on it at all, so
            // it is read at offset zero rather than against whatever clock this process happens to run on.
            return new DateTimeOffset(DateTime.SpecifyKind(stamp, DateTimeKind.Unspecified), TimeSpan.Zero);
        }

        if (!DateTimeOffset.TryParse(written, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var instant))
        {
            return null;
        }

        return instant;
    }

    private static string? Value(HttpResponseMessage response, string header)
    {
        if (!response.Headers.TryGetValues(header, out var values))
        {
            return null;
        }

        return values.FirstOrDefault();
    }

    private static int? Of(HttpResponseMessage response, string header)
    {
        var written = Value(response, header);
        if (!int.TryParse(written, out var count))
        {
            return null;
        }

        return count;
    }
}
