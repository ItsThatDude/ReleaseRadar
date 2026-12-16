using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.CookiePolicy;
using Microsoft.AspNetCore.Routing;

namespace ReleaseRadar.Web.Services.Auth;

/// The sign-in wiring in one place: what the authentication stack is given, the order the middleware has
/// to run in, and which endpoints exist. The application and its tests mount the same three calls, so a
/// test cannot pass on a pipeline the running application does not have.
public static class SignInPipeline
{
    /// The scheme that owns the session cookie, plus the provider that can mint it. Both modes end in that
    /// one cookie, and the provider stays off while no client id is configured.
    public static void ConfigureAuthentication(AuthenticationBuilder auth, AuthSettings settings)
    {
        auth.AddCookie(AuthSettings.SessionScheme, options =>
        {
            options.Cookie.Name = AuthSettings.SessionCookie;
            options.Cookie.HttpOnly = true;
            // A secure cookie needs https to reach the application, which is why the development
            // configuration turns this off.
            options.Cookie.SecurePolicy = settings.CookieSecure
                ? CookieSecurePolicy.Always
                : CookieSecurePolicy.SameAsRequest;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(settings.SessionMinutes);
            options.SlidingExpiration = true;
        });

        ExternalSignin.Configure(auth, settings);
    }

    /// The middleware order the flow depends on: the session cookie is turned into a user before the page
    /// guard reads it, and antiforgery comes after both, since it is the last thing in front of a handler.
    public static void UseSignIn(IApplicationBuilder app)
    {
        app.UseAuthentication();
        app.Use(SignInGuard.RequireSignIn);
        app.UseAntiforgery();
    }

    /// The plumbing behind the sign-in page. The provider pair only exists when a provider is configured,
    /// which is what keeps /signin from offering a flow that cannot finish.
    public static void MapSignInEndpoints(IEndpointRouteBuilder app, AuthSettings settings)
    {
        // The password endpoint skips antiforgery validation: its body is a plain HTML form, and a browser
        // cannot post a form with the JSON content type the watch endpoints take. All a successful post does
        // is mint a session for the browser that posted the credentials it already has.
        app.MapPost(AuthSettings.PasswordPath, SignInEndpoints.SignInPassword).DisableAntiforgery();
        app.MapGet(AuthSettings.SignOutPath, SignInEndpoints.SignOut);

        if (settings.HasExternalProvider)
        {
            // /signin/external starts the provider flow, and its callback finishes it. The callback path is
            // the URL to register with the provider, along with the client id and secret.
            app.MapGet(AuthSettings.ExternalPath, SignInEndpoints.ExternalFlow);
            app.MapGet(AuthSettings.ExternalCallbackPath, SignInEndpoints.ExternalCallback);
        }
    }
}
