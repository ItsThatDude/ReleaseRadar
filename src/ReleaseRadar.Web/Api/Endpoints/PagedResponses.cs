using ReleaseRadar.Shared;

namespace ReleaseRadar.Web.Api.Endpoints;

/// The pages around the one being answered, told to a client that reads headers instead of the body: follow
/// <c>rel="next"</c> until it is gone to walk a whole feed, <c>rel="prev"</c> to step back. Both are this
/// same path with the take and the skip to ask it with, so a per-watch feed's links are that watch's own
/// pages, and the same two addresses are what the UI puts in the browser's location bar - one way of
/// naming a page, shared by both halves.
public static class PagedResponses
{
    public static void WriteLinkHeaders(HttpResponse response, HttpRequest http, Page page)
    {
        var links = new List<string>();

        if (page.HasMore)
        {
            links.Add($"<{http.Path}?take={page.Take}&skip={page.NextSkip}>; rel=\"next\"");
        }

        if (page.HasPrevious)
        {
            links.Add($"<{http.Path}?take={page.Take}&skip={page.PreviousSkip}>; rel=\"prev\"");
        }

        if (links.Count > 0)
        {
            response.Headers["Link"] = string.Join(", ", links);
        }
    }
}
