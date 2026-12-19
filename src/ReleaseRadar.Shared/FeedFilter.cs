using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Shared;

/// Which watches a page of a version feed is cut by: every watch, one watch, every watch of one source
/// type (`github`, `oci`, ... - a version carries no type of its own, only the watch that recorded it has
/// one), or one watch already narrowed by its type. Both halves of the question belong to the store rather
/// than to the rows it answers with: a page's take and skip are positions inside the filtered feed, so a
/// filter applied after the cut would silently lose rows the page was promised.
///
/// The pairs below are how a filtered page addresses itself, next to the take and the skip - the spelling the
/// paged endpoints' `Link` headers use and the spelling the UI puts in the browser's location bar - which is
/// what lets a reader walk a filtered feed one page after another without the filter falling out of the
/// address half way along it.
public record FeedFilter(Guid? WatchId = null, string? SourceType = null)
{
    /// A feed with nothing left out of it.
    public static FeedFilter Empty => new();

    /// The versions nothing answers a source type for - a source type of nothing at all, which is what an empty
    /// <c>type=</c> asks the store to keep (see <see cref="IReleaseWatchRepository"/>). A recorded version takes
    /// its type from the watch that recorded it, so this is the set of versions whose watch has gone, or carries
    /// no type: the only ones the feed can answer an empty type for, and the ones no named type filter reaches.
    public static FeedFilter WithoutSource => new(SourceType: string.Empty);

    /// The two pairs as read off a query string, which is what both halves of the application have to turn
    /// back into a filter: a page re-reads the address it was opened with, and an API handler gets the same
    /// two names as query parameters. Nothing that is not a watch id is no filter at all - the way a take
    /// that is not a number is answered with the page size this feed uses rather than with a fault. A source
    /// type that is a blank is not a missing one: the pair is there, and says the type is nothing, so it comes
    /// back as <see cref="WithoutSource"/> rather than as no filter.
    public static FeedFilter From(string? sourceType, string? watchId)
    {
        return new(
            WatchId: Guid.TryParse(watchId, out var id) ? id : null,
            SourceType: sourceType is null ? null : Named(sourceType));
    }

    /// Something is left out of the feed this filter cuts. A source type of nothing left out is still something
    /// left out, which is why this reads the blank type as narrowing rather than as an absent one.
    public bool Narrows => WatchId.HasValue || SourceType is not null;

    /// The filter as the query of an address: empty when it narrows nothing, so an unfiltered page is
    /// addressed exactly as it was before filters existed, and a bare <c>type=</c> when the feed is the one
    /// nothing answers a type for.
    public string Query
    {
        get
        {
            var pairs = new List<string>();

            if (SourceType is not null)
            {
                pairs.Add($"type={Uri.EscapeDataString(SourceType)}");
            }

            if (WatchId.HasValue)
            {
                pairs.Add($"source={WatchId.Value}");
            }

            return string.Join("&", pairs);
        }
    }

    private static string Named(string sourceType)
    {
        var trimmed = sourceType.Trim();

        return trimmed.Length == 0 ? string.Empty : trimmed;
    }
}
