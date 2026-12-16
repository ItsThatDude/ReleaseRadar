using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;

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

    /// /signin/external starts the provider flow. The challenge answers the redirect to the provider itself,
    /// so this handler only asks for it, and carries where the browser should be sent once the provider is
    /// done with it.
    public static async Task ExternalFlow(HttpContext http)
    {
        await http.ChallengeAsync(
            AuthSettings.ExternalScheme,
            new AuthenticationProperties { RedirectUri = SignInGuard.ReturnTo(http.Request) });
    }

    /// Where the provider sends the browser back with a code. The external scheme answers this path itself -
    /// the middleware hands the callback path to any scheme that can answer a path, and it is the one that
    /// mints the session, see <see cref="ExternalSignin"/> - so this endpoint only sees the requests that
    /// scheme declined: a callback that is not an exchange at all, a consent screen the user turned down.
    /// Either way there is no account to sign in.
    public static Results<RedirectHttpResult, ProblemHttpResult> ExternalCallback(
        HttpContext http)
    {
        return SignInGuard.IsSignedIn(http)
            ? TypedResults.Redirect(SignInGuard.ManagementRoute)
            : ProviderDidNotIdentify();
    }

    /// The answer a browser gets when the provider flow produced no account: either the provider refused the
    /// exchange or it never looked like one. Same answer either way, since both mean the flow has to start
    /// again.
    public static ProblemHttpResult ProviderDidNotIdentify()
    {
        return TypedResults.Problem(
            title: "Provider did not identify this browser",
            detail: "The authorization code was not exchanged for an account. Start the flow again at /signin.",
            statusCode: StatusCodes.Status401Unauthorized);
    }

    /// The answer when the provider exchanged the code but named no one: the claim paths this deployment
    /// configured do not match what this provider answers with, which is a configuration problem rather than
    /// the browser's, so the detail says which setting to look at.
    public static ProblemHttpResult ProviderNamedNoAccount()
    {
        return TypedResults.Problem(
            title: "Provider named no account",
            detail: "No claim held an account name. Check Auth.External.IdClaimPath against this provider.",
            statusCode: StatusCodes.Status401Unauthorized);
    }

    /// Drops the session cookie, so the browser is unsigned again.
    public static async Task SignOut(HttpContext http)
    {
        await http.SignOutAsync(AuthSettings.SessionScheme);
        http.Response.Redirect(AuthSettings.SignInPath);
    }

    /// The session the cookie is minted with. Both sign-in modes go through the session scheme, which is
    /// what turns a set of claims into a cookie and back again, and both of them mint the same two claims.
    internal static async Task SignInAsync(
        HttpContext http,
        ClaimsPrincipal principal,
        AuthSettings settings)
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
