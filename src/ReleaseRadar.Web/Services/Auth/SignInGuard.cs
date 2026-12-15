using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace ReleaseRadar.Web.Services.Auth;

/// The watch forms are for signed-in browsers only. Reading the recorded versions, and the API
/// endpoints that serve them, stay open to everyone.
public static class SignInGuard
{
    // The forms and the page that lists them. A sign-in ends here, which is where a browser was
    // looking when it was sent to the sign-in page.
    public const string ManagementRoute = "/configurations";

    /// The middleware in front of the pages: an unsigned browser that asks for a form is sent to the
    /// sign-in page instead, and brought back once it is signed in.
    public static RequestDelegate RequireSignIn(RequestDelegate next)
    {
        return async (http) =>
        {
            if (IsManagementRoute(http.Request.Path) && !IsSignedIn(http))
            {
                http.Response.Redirect(SignInUrlFor(http.Request.Path));
                return;
            }

            await next(http);
        };
    }

    /// Whether the request carries a session this application minted. The endpoints that change a
    /// watch check this themselves, so a configuration write never happens unsigned.
    public static bool IsSignedIn(HttpContext http)
    {
        return IsSignedIn(http.User);
    }

    public static bool IsSignedIn(ClaimsPrincipal? principal)
    {
        return principal?.Identity?.IsAuthenticated == true;
    }

    /// The answer an unsigned caller gets from the endpoints that change a watch. A browser asking for
    /// a page is redirected to the sign-in form by the middleware above; an API client gets a 401 it can
    /// act on, and is never silently sent into a sign-in form.
    public static ProblemHttpResult NotSignedIn()
    {
        return TypedResults.Problem(
            title: "Sign in first",
            detail: "Creating, changing, deleting or scanning a watch needs a signed-in browser.",
            statusCode: StatusCodes.Status401Unauthorized);
    }

    private static bool IsManagementRoute(string requestPath)
    {
        return requestPath == ManagementRoute || requestPath.StartsWith($"{ManagementRoute}/", StringComparison.Ordinal);
    }

    /// Where an unsigned browser goes instead of a form: the sign-in page, carrying the path it asked
    /// for so it can be offered again once the user is signed in.
    private static string SignInUrlFor(string requestPath)
    {
        return $"{AuthSettings.SignInPath}?return={Uri.EscapeDataString(requestPath)}";
    }

    /// The page a sign-in should end on: the one the browser was sent from, carried along as
    /// <c>?return=&hellip;</c>. The watch list when nothing was asked for.
    public static string ReturnTo(HttpRequest request)
    {
        var requested = request.Query["return"];

        return string.IsNullOrWhiteSpace(requested) ? ManagementRoute : LocalRedirectTo(requested);
    }

    /// The page to send a signed-in user on to. Anything that is not a path of this application is
    /// dropped, so a sign-in link can not point somewhere else.
    public static string LocalRedirectTo(string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested)
            || !requested.StartsWith("/", StringComparison.Ordinal)
            || requested.StartsWith("//", StringComparison.Ordinal)
            || requested.StartsWith("/\\", StringComparison.Ordinal))
        {
            return "/";
        }

        return requested;
    }
}
