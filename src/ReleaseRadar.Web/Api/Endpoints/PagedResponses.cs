using ReleaseRadar.Shared;
using ReleaseRadar.Web.Components.Shared;

namespace ReleaseRadar.Web.Api.Endpoints;

/// The pages around the one being answered, told to a client that reads headers instead of the body: follow
/// <c>rel="next"</c> until it is gone to walk a whole feed, <c>rel="prev"</c> to step back. This path with the
/// take and the skip to ask it with - and the filter, when the feed being paged is a narrowed one - so a
/// per-watch feed's links are that watch's own pages and a filtered feed stays filtered all the way along it,
/// and the same addresses are what the UI puts in the browser's location bar: one way of naming a page,
/// shared by both halves.
public static class PagedResponses
{
    public static void WriteLinkHeaders(HttpResponse response, HttpRequest http, Page page, FeedFilter? filter = null)
    {
        var links = new List<string>();

        if (page.HasMore)
        {
            links.Add($"<{QueryValues.PageUri(http.Path, page.Take, page.NextSkip, filter ?? FeedFilter.Empty)}>; rel=\"next\"");
        }

        if (page.HasPrevious)
        {
            links.Add($"<{QueryValues.PageUri(http.Path, page.Take, page.PreviousSkip, filter ?? FeedFilter.Empty)}>; rel=\"prev\"");
        }

        if (links.Count > 0)
        {
            response.Headers["Link"] = string.Join(", ", links);
        }
    }
}
