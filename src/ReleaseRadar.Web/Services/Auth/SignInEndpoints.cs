using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Features;

namespace ReleaseRadar.Web.Services.Auth;

/// The endpoints behind the sign-in page: the password form, the provider flow and signing out. They
/// are plain HTML - no interactive Blazor runtime involved - and all of them decide the same thing:
/// whether this application's session cookie gets set. A failure answers with a problem document rather
/// than an empty status, so the status page middleware has nothing to re-execute over it.
public static class SignInEndpoints
{
    /// Checks the password against the configured local accounts and, on a match, signs the browser
    /// in and sends it on to the page it came from. An unknown account and a wrong password get the
    /// same answer, which is not the account's to confirm either way.
    public static async Task<Results<RedirectHttpResult, ProblemHttpResult>> SignInPassword(
        LocalAccounts accounts,
        AuthSettings settings,
        HttpContext http)
    {
        if (!accounts.Enabled)
        {
            return TypedResults.Problem(
                title: "No local accounts",
                detail: "This deployment signs in through an external provider only.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var form = await http.Request.ReadFormAsync(new FormOptions(), CancellationToken.None);
        var account = accounts.Match(form["signIn"], form["password"]);

        if (account is null)
        {
            return TypedResults.Problem(
                title: "Still signed out",
                detail: "No account with that name, or the password did not match.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        await SignInAsync(http, accounts.CreatePrincipal(account), settings);

        return TypedResults.Redirect(SignInGuard.LocalRedirectTo(form["return"]));
    }

    /// /signin/external starts the provider flow, and the callback below finishes it. The path is the
    /// one to register with the provider, along with the client id and secret. The challenge answers the
    /// redirect to the provider itself, so this handler only asks for it.
    public static async Task ExternalFlow(HttpContext http)
    {
        await http.ChallengeAsync(
            AuthSettings.ExternalScheme,
            new AuthenticationProperties { RedirectUri = SignInGuard.ReturnTo(http.Request) });
    }

    /// Where the provider sends the browser back with a code. The external scheme answers this path
    /// itself, so this endpoint is the fallback for the case where it only produced a principal and left
    /// the session to be minted: sign the browser in and go on to the watch list.
    public static async Task<Results<RedirectHttpResult, ProblemHttpResult>> ExternalCallback(
        AuthSettings settings,
        HttpContext http)
    {
        if (SignInGuard.IsSignedIn(http))
        {
            return TypedResults.Redirect(SignInGuard.ManagementRoute);
        }

        var principal = (await http.AuthenticateAsync(AuthSettings.ExternalScheme)).Principal;

        if (principal is null)
        {
            return TypedResults.Problem(
                title: "Provider did not identify this browser",
                detail: "The authorization code was not exchanged for an account. Start the flow again at /signin.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var signInId = AuthSettings.SignInIdOf(principal);

        if (string.IsNullOrEmpty(signInId))
        {
            // Nothing the session could be named after, which is a configuration problem rather than
            // the browser's: the claim path does not match what this provider answers with.
            return TypedResults.Problem(
                title: "Provider named no account",
                detail: "No claim held an account name. Check Auth.External.IdClaimPath against this provider.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        await SignInAsync(
            http,
            AuthSettings.CreatePrincipal(signInId, principal.FindFirst(AuthSettings.DisplayNameClaim)?.Value),
            settings);

        return TypedResults.Redirect(SignInGuard.ManagementRoute);
    }

    /// Drops the session cookie, so the browser is unsigned again.
    public static async Task SignOut(HttpContext http)
    {
        await http.SignOutAsync(AuthSettings.SessionScheme);
        http.Response.Redirect(AuthSettings.SignInPath);
    }

    /// The session the cookie is minted with. Both sign-in modes go through the session scheme, which
    /// is what turns a set of claims into a cookie and back again.
    private static async Task SignInAsync(HttpContext http, ClaimsPrincipal principal, AuthSettings settings)
    {
        await http.SignInAsync(
            AuthSettings.SessionScheme,
            principal,
            new AuthenticationProperties
            {
                ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(settings.SessionMinutes),
                IsPersistent = true,
            });
    }
}
