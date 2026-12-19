using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

// What a registry says about its own budget, read before any of it is acted on: the wait a refusal names, the
// instant a window refills, the budget it says is left. Registries spell the same fact in more than one header
// and in more than one form, and a source that reads only one of those spellings is the difference between a
// watch that costs a registry nothing while its window is spent and one that keeps paying for `429`s.
public class OciQuotaTests
{
    private static DateTimeOffset AskedAt = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    // Half an hour each side of the moment this test pretends the request was answered at, for the HTTP-date
    // spelling of `Retry-After`: one still to come, one already gone by.
    private static DateTimeOffset Later = new(2026, 12, 18, 12, 30, 0, TimeSpan.Zero);
    private static DateTimeOffset Earlier = new(2026, 12, 18, 11, 30, 0, TimeSpan.Zero);

    private static HttpResponseMessage Answered(HttpStatusCode status, Dictionary<string, string> headers)
    {
        var response = new HttpResponseMessage(status);

        foreach (var (name, value) in headers)
        {
            response.Headers.Add(name, value);
        }

        return response;
    }

    private static string Written(DateTimeOffset instant)
    {
        return instant.ToString("r", CultureInfo.InvariantCulture);
    }

    [Fact]
    public void The_wait_a_registry_names_is_read_whichever_way_it_is_written()
    {
        // Both spellings the RFC allows are in use: a count of seconds, and the instant to come back at. That
        // instant is measured from the moment the request was answered rather than from the clock read whenever
        // the header is looked at, which is what would turn a wait of half an hour into a wait of no seconds at
        // all the moment that instant has gone by.
        Assert.Equal(
            TimeSpan.FromSeconds(120),
            OciRetryAfter.From(Answered(HttpStatusCode.TooManyRequests, new Dictionary<string, string>
            {
                ["Retry-After"] = "120",
            }), AskedAt));
        Assert.Equal(
            TimeSpan.FromMinutes(30),
            OciRetryAfter.From(Answered(HttpStatusCode.TooManyRequests, new Dictionary<string, string>
            {
                ["Retry-After"] = Written(Later),
            }), AskedAt));

        // Asked to wait nothing, and asked to come back at a moment already gone by, are one answer: nothing
        // to wait for, and a pass may go straight back to asking. A negative count is not pinned here because
        // the client refuses a `Retry-After` it cannot read as seconds or as an instant before this source ever
        // sees one - which is the same reason the empty value is not pinned: this header is validated on the way
        // in, so the only values reaching a source are ones a registry could honestly have written.
        Assert.Equal(TimeSpan.Zero, OciRetryAfter.From(Answered(HttpStatusCode.TooManyRequests, new Dictionary<string, string>
        {
            ["Retry-After"] = "0",
        }), AskedAt));
        Assert.Equal(TimeSpan.Zero, OciRetryAfter.From(Answered(HttpStatusCode.TooManyRequests, new Dictionary<string, string>
        {
            ["Retry-After"] = Written(Earlier),
        }), AskedAt));
    }

    [Fact]
    public void A_refusal_that_names_no_wait_answers_nothing()
    {
        // The case a source has to guess about, and the one it must not guess about as though the registry had
        // said: a `429` naming no wait at all is answered with nothing, which is what leaves the source doubling
        // a wait of its own making rather than honouring one nobody named. A value that is neither a count nor an
        // instant is not pinned here, and that is the client's doing rather than this source's: `Retry-After` is
        // one of the headers the HTTP stack reads for itself, and it refuses to store a value it cannot read as
        // either form, so a source never has to guess whether a nonsense wait means now or in an hour.
        Assert.Null(OciRetryAfter.From(Answered(HttpStatusCode.TooManyRequests, []), AskedAt));

        // And the bound a dating pass works to: a wait past it is honored by ending the pass, since what costs a
        // full registry nothing is the queue waiting between scans rather than a scan sitting an hour (see
        // `OciReleaseSource.QuotaOpenAsync`).
        Assert.Equal(TimeSpan.FromSeconds(5), OciRetryAfter.Patient);
    }

    [Fact]
    public void The_end_of_a_windows_budget_is_read_off_an_answer_that_is_not_a_refusal()
    {
        // `X-RateLimit-Remaining` travels with a request that succeeded: a pass that can see the last of a
        // window stops there and never pays for the `429` it is about to be handed, so the requests the next
        // version of a wide watch would spend are left unasked. A tenth of the window is where a pass stops
        // rather than the last request of it, and a `Remaining` of zero is the same answer spelled exactly -
        // read whether or not a `Limit` was published to compare it against, since some registries publish only
        // that one header.
        Assert.True(OciRateLimit.Spent(Answered(HttpStatusCode.OK, new Dictionary<string, string>
        {
            ["X-RateLimit-Remaining"] = "0",
        })));
        Assert.True(OciRateLimit.Spent(Answered(HttpStatusCode.OK, new Dictionary<string, string>
        {
            ["X-RateLimit-Limit"] = "100",
            ["X-RateLimit-Remaining"] = "10",
        })));
        Assert.True(OciRateLimit.Spent(Answered(HttpStatusCode.OK, new Dictionary<string, string>
        {
            ["X-RateLimit-Limit"] = "0",
            ["X-RateLimit-Remaining"] = "0",
        })));
        Assert.False(OciRateLimit.Spent(Answered(HttpStatusCode.OK, new Dictionary<string, string>
        {
            ["X-RateLimit-Limit"] = "100",
            ["X-RateLimit-Remaining"] = "50",
        })));

        // A registry that publishes nothing about its budget, or publishes something that is not a count, is
        // nothing spent as far as this source can tell, and it keeps asking until it is told otherwise.
        Assert.False(OciRateLimit.Spent(Answered(HttpStatusCode.OK, [])));
        Assert.False(OciRateLimit.Spent(Answered(HttpStatusCode.OK, new Dictionary<string, string>
        {
            ["X-RateLimit-Remaining"] = "five",
        })));
    }

    [Fact]
    public void The_instant_a_window_refills_is_read_whichever_way_it_is_written()
    {
        // The seconds since the epoch, which is how the registries that publish this header mostly publish it,
        // an HTTP-date, and an ISO instant: all three name the moment to ask again, and a source reading one of
        // them leaves the registries that use the others to the wait it guesses for itself.
        var refills = new DateTimeOffset(2026, 12, 18, 12, 5, 0, TimeSpan.Zero);

        Assert.Equal(
            refills,
            OciRateLimit.ResetsAt(Answered(HttpStatusCode.OK, new Dictionary<string, string>
            {
                ["X-RateLimit-Reset"] = $"{refills.ToUnixTimeSeconds()}",
            }), AskedAt));
        Assert.Equal(
            refills,
            OciRateLimit.ResetsAt(Answered(HttpStatusCode.OK, new Dictionary<string, string>
            {
                ["X-RateLimit-Reset"] = "Fri, 18 Dec 2026 12:05:00 GMT",
            }), AskedAt));
        Assert.Equal(
            refills,
            OciRateLimit.ResetsAt(Answered(HttpStatusCode.OK, new Dictionary<string, string>
            {
                ["X-RateLimit-Reset"] = "2026-12-18T12:05:00Z",
            }), AskedAt));

        // A registry that says how much of its budget is left but not when it is refilled is answered with
        // nothing, which is where the source's own doubled wait takes over - and a value that is an instant in
        // no form at all is the same answer.
        Assert.Null(OciRateLimit.ResetsAt(Answered(HttpStatusCode.OK, new Dictionary<string, string>
        {
            ["X-RateLimit-Remaining"] = "0",
        }), AskedAt));
        Assert.Null(OciRateLimit.ResetsAt(Answered(HttpStatusCode.OK, new Dictionary<string, string>
        {
            ["X-RateLimit-Reset"] = "soon",
        }), AskedAt));
    }
}
