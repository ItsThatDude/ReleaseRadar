using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.InventorySources.Worker.Services;
using ReleaseRadar.Shared;
using ReleaseRadar.Web.Api;
using ReleaseRadar.Web.Services;
using ReleaseRadar.Web.Services.Auth;

namespace ReleaseRadar.Web.Api.Endpoints;

/// Everything under /api/inventory plus the inventory watch configuration routes.
public static class InventoryApi
{
    public static void AddInventoryApi(RouteGroupBuilder api)
    {
        var watches = api.MapGroup("sources/inventory");

        watches.MapGet("", GetWatchList);
        watches.MapGet("{watchId:guid}", GetWatchById);
        watches.MapGet("types", GetSourceTypes);

        // Reading a watch configuration is open to everyone. Changing one, and asking the application
        // to scan, checks the session in the handler: an API client gets a 401 problem+json rather than
        // a redirect it would have no hope of following.
        watches.MapPost("", CreateWatch);
        watches.MapPut("{watchId:guid}", UpdateWatch);
        watches.MapDelete("{watchId:guid}", DeleteWatch);

        var versions = api.MapGroup("inventory/versions");

        versions.MapGet("", GetRecentVersions);
        versions.MapGet("current", GetCurrentVersions);
        versions.MapGet("{watchId:guid}", GetRecentVersionsForWatch);
        versions.MapPost("scan", ScanAllWatches);
        versions.MapPost("scan/{watchId:guid}", ScanWatch);
    }

    private static async Task<Ok<List<WatchView>>> GetWatchList(IConfigurationService service)
    {
        var watches = await service.GetInventoryWatchesAsync(CancellationToken.None);

        return TypedResults.Ok(watches.Select(WatchViews.From).ToList());
    }

    private static async Task<Results<Ok<WatchView>, NotFound>> GetWatchById(
        IConfigurationService service,
        Guid watchId)
    {
        var watch = await service.GetInventoryWatchAsync(watchId, CancellationToken.None);

        return watch is null ? TypedResults.NotFound() : TypedResults.Ok(WatchViews.From(watch));
    }

    private static async Task<Ok<List<string>>> GetSourceTypes(IConfigurationService service)
    {
        return TypedResults.Ok(await service.GetInventorySourceTypesAsync(CancellationToken.None));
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

        var problems = Validate(body, await service.GetInventorySourceTypesAsync(CancellationToken.None));
        if (problems.Count > 0)
        {
            return TypedResults.Problem(
                title: "Invalid inventory watch",
                detail: string.Join("; ", problems),
                statusCode: StatusCodes.Status400BadRequest);
        }

        var created = await service.CreateInventoryWatchAsync(ToConfiguration(body), CancellationToken.None);

        return TypedResults.Created($"/api/sources/inventory/{created.Id}", WatchViews.From(created));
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

        var problems = Validate(body, await service.GetInventorySourceTypesAsync(CancellationToken.None));
        if (problems.Count > 0)
        {
            return TypedResults.Problem(
                title: "Invalid inventory watch",
                detail: string.Join("; ", problems),
                statusCode: StatusCodes.Status400BadRequest);
        }

        var updated = await service.UpdateInventoryWatchAsync(watchId, ToConfiguration(body), CancellationToken.None);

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
        return await service.DeleteInventoryWatchAsync(watchId, CancellationToken.None)
            ? TypedResults.Ok()
            : TypedResults.NotFound();
    }

    private static async Task<Ok<Page<InventoryVersionView>>> GetRecentVersions(
        InventoryVersionFeedService feed,
        HttpRequest http,
        HttpResponse response,
        int take = 100,
        int skip = 0)
    {
        var page = await feed.GetRecentPageAsync(null, take, skip, CancellationToken.None);

        PagedResponses.WriteLinkHeaders(response, http, page);

        return TypedResults.Ok(page);
    }

    private static async Task<Ok<Page<InventoryVersionView>>> GetCurrentVersions(
        InventoryVersionFeedService feed,
        HttpRequest http,
        HttpResponse response,
        int take = 100,
        int skip = 0)
    {
        var page = await feed.GetCurrentPageAsync(null, take, skip, CancellationToken.None);

        PagedResponses.WriteLinkHeaders(response, http, page);

        return TypedResults.Ok(page);
    }

    private static async Task<Ok<Page<InventoryVersionView>>> GetRecentVersionsForWatch(
        InventoryVersionFeedService feed,
        HttpRequest http,
        HttpResponse response,
        Guid watchId,
        int take = 100,
        int skip = 0)
    {
        var page = await feed.GetRecentPageAsync(watchId, take, skip, CancellationToken.None);

        PagedResponses.WriteLinkHeaders(response, http, page);

        return TypedResults.Ok(page);
    }

    private static async Task<Results<Ok<ScanSummary>, ProblemHttpResult>> ScanAllWatches(
        InventoryScanService scanService,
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
        InventoryScanService scanService,
        Guid watchId,
        HttpContext http)
    {
        if (!SignInGuard.IsSignedIn(http))
        {
            return SignInGuard.NotSignedIn();
        }

        if (await service.GetInventoryWatchAsync(watchId, CancellationToken.None) == null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await scanService.ScanAsync(watchId, CancellationToken.None));
    }

    private static InventoryWatchConfiguration ToConfiguration(WatchRequest body)
    {
        return new InventoryWatchConfiguration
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
