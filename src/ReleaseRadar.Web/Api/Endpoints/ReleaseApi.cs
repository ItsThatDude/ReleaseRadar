using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using ReleaseRadar.Core.Sources.Releases;
using ReleaseRadar.ReleaseSources.Worker.Services;
using ReleaseRadar.Shared;
using ReleaseRadar.Web.Api;
using ReleaseRadar.Web.Services;
using ReleaseRadar.Web.Services.Auth;

namespace ReleaseRadar.Web.Api.Endpoints;

/// Everything under /api/releases plus the release watch configuration routes.
public static class ReleaseApi
{
    public static void AddReleaseApi(RouteGroupBuilder api)
    {
        var watches = api.MapGroup("sources/releases");

        watches.MapGet("", GetWatchList);
        watches.MapGet("{watchId:guid}", GetWatchById);
        watches.MapGet("types", GetSourceTypes);

        // Reading a watch configuration is open to everyone. Changing one, and asking the application
        // to scan, checks the session in the handler: an API client gets a 401 problem+json rather than
        // a redirect it would have no hope of following.
        watches.MapPost("", CreateWatch);
        watches.MapPut("{watchId:guid}", UpdateWatch);
        watches.MapDelete("{watchId:guid}", DeleteWatch);

        var events = api.MapGroup("releases");

        events.MapGet("", GetRecentEvents);
        events.MapGet("latest", GetLatestPerWatch);
        events.MapGet("{watchId:guid}", GetRecentEventsForWatch);
        events.MapGet("{watchId:guid}/latest", GetLatestEventForWatch);
        events.MapPost("scan", ScanAllWatches);
        events.MapPost("scan/{watchId:guid}", ScanWatch);
    }

    private static async Task<Ok<List<WatchView>>> GetWatchList(IConfigurationService service)
    {
        var watches = await service.GetReleaseWatchesAsync(CancellationToken.None);

        return TypedResults.Ok(watches.Select(WatchViews.From).ToList());
    }

    private static async Task<Results<Ok<WatchView>, NotFound>> GetWatchById(
        IConfigurationService service,
        Guid watchId)
    {
        var watch = await service.GetReleaseWatchAsync(watchId, CancellationToken.None);

        return watch is null ? TypedResults.NotFound() : TypedResults.Ok(WatchViews.From(watch));
    }

    private static async Task<Ok<List<string>>> GetSourceTypes(IConfigurationService service)
    {
        return TypedResults.Ok(await service.GetReleaseSourceTypesAsync(CancellationToken.None));
    }

    private static async Task<Results<Created<WatchView>, ProblemHttpResult>> CreateWatch(
        IConfigurationService service,
        WatchRequest body,
        HttpContext http)
    {
        if (!SignInGuard.IsSignedIn(http))
        {
            return SignInGuard.NotSignedIn();
        }

        var problems = Validate(body, await service.GetReleaseSourceTypesAsync(CancellationToken.None));
        if (problems.Count > 0)
        {
            return TypedResults.Problem(
                title: "Invalid release watch",
                detail: string.Join("; ", problems),
                statusCode: StatusCodes.Status400BadRequest);
        }

        var created = await service.CreateReleaseWatchAsync(ToConfiguration(body), CancellationToken.None);

        return TypedResults.Created($"/api/sources/releases/{created.Id}", WatchViews.From(created));
    }

    private static async Task<Results<Ok<WatchView>, NotFound, ProblemHttpResult>> UpdateWatch(
        IConfigurationService service,
        Guid watchId,
        WatchRequest body,
        HttpContext http)
    {
        if (!SignInGuard.IsSignedIn(http))
        {
            return SignInGuard.NotSignedIn();
        }

        var problems = Validate(body, await service.GetReleaseSourceTypesAsync(CancellationToken.None));
        if (problems.Count > 0)
        {
            return TypedResults.Problem(
                title: "Invalid release watch",
                detail: string.Join("; ", problems),
                statusCode: StatusCodes.Status400BadRequest);
        }

        var updated = await service.UpdateReleaseWatchAsync(watchId, ToConfiguration(body), CancellationToken.None);

        return updated is null ? TypedResults.NotFound() : TypedResults.Ok(WatchViews.From(updated));
    }

    private static async Task<Results<Ok, NotFound, ProblemHttpResult>> DeleteWatch(
        IConfigurationService service,
        Guid watchId,
        HttpContext http)
    {
        if (!SignInGuard.IsSignedIn(http))
        {
            return SignInGuard.NotSignedIn();
        }

        // The recorded versions for this watch go with it.
        return await service.DeleteReleaseWatchAsync(watchId, CancellationToken.None)
            ? TypedResults.Ok()
            : TypedResults.NotFound();
    }

    private static async Task<Ok<Page<ReleaseEventView>>> GetRecentEvents(
        ReleaseFeedService feed,
        HttpRequest http,
        HttpResponse response,
        int take = 50,
        int skip = 0,
        string? type = null,
        string? source = null)
    {
        var filter = FeedFilter.From(type, source);
        var page = await feed.GetRecentPageAsync(filter, take, skip, CancellationToken.None);

        // The filter goes in the Link headers with the take and the skip: a client walking a filtered feed
        // one page after another has to keep the filter, or the second page is a different feed.
        PagedResponses.WriteLinkHeaders(response, http, page, filter);

        return TypedResults.Ok(page);
    }

    private static async Task<Ok<Page<ReleaseEventView>>> GetLatestPerWatch(
        ReleaseFeedService feed,
        HttpRequest http,
        HttpResponse response,
        int take = 50,
        int skip = 0,
        string? type = null,
        string? source = null)
    {
        var filter = FeedFilter.From(type, source);
        var page = await feed.GetLatestPerWatchPageAsync(filter, take, skip, CancellationToken.None);

        PagedResponses.WriteLinkHeaders(response, http, page, filter);

        return TypedResults.Ok(page);
    }

    private static async Task<Ok<Page<ReleaseEventView>>> GetRecentEventsForWatch(
        ReleaseFeedService feed,
        HttpRequest http,
        HttpResponse response,
        Guid watchId,
        int take = 50,
        int skip = 0)
    {
        // The address already names the watch in its path, so that is the filter this feed is cut by - and
        // the filter goes into the Link headers too, which is what lets the pages this route hands out stay
        // pages of that one watch rather than of the whole feed.
        var filter = new FeedFilter(watchId);
        var page = await feed.GetRecentPageAsync(filter, take, skip, CancellationToken.None);

        PagedResponses.WriteLinkHeaders(response, http, page, filter);

        return TypedResults.Ok(page);
    }

    private static async Task<Results<Ok<ReleaseEventView>, NotFound>> GetLatestEventForWatch(
        ReleaseFeedService feed,
        Guid watchId)
    {
        var latest = await feed.GetLatestAsync(watchId, CancellationToken.None);

        return latest is null ? TypedResults.NotFound() : TypedResults.Ok(latest);
    }

    private static async Task<Results<Ok<ScanSummary>, ProblemHttpResult>> ScanAllWatches(
        ReleaseScanService scanService,
        HttpContext http)
    {
        if (!SignInGuard.IsSignedIn(http))
        {
            return SignInGuard.NotSignedIn();
        }

        return TypedResults.Ok(await scanService.ScanAllAsync(CancellationToken.None));
    }

    private static async Task<Results<Ok<ScanSummary>, NotFound, ProblemHttpResult>> ScanWatch(
        IConfigurationService service,
        ReleaseScanService scanService,
        Guid watchId,
        HttpContext http)
    {
        if (!SignInGuard.IsSignedIn(http))
        {
            return SignInGuard.NotSignedIn();
        }

        if (await service.GetReleaseWatchAsync(watchId, CancellationToken.None) == null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await scanService.ScanAsync(watchId, CancellationToken.None));
    }

    private static ReleaseWatchConfiguration ToConfiguration(WatchRequest body)
    {
        return new ReleaseWatchConfiguration
        {
            Name = body.Name,
            Type = body.Type,
            Parameters = body.Parameters ?? [],
        };
    }

    private static List<string> Validate(WatchRequest body, List<string> supportedTypes)
    {
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(body.Name))
        {
            problems.Add("name is required");
        }

        if (string.IsNullOrWhiteSpace(body.Type) || !supportedTypes.Contains(body.Type))
        {
            problems.Add($"type must be one of {string.Join(", ", supportedTypes)}");
        }

        if (body.Parameters is not null && body.Parameters.Any(p => string.IsNullOrWhiteSpace(p.Key)))
        {
            problems.Add("parameter names cannot be empty");
        }

        // What a watch of this type has to carry comes from the class describing its parameters, so a
        // missing value is answered the same way here as the form keeps the field ready for it. A key
        // the type says nothing about is left alone: a source may read one this application does not.
        problems.AddRange(SourceParameterSchema.MissingRequired(body.Type, body.Parameters ?? []));

        return problems;
    }
}
