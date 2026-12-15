using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Http;

namespace ReleaseRadar.Web.Services.Auth;

/// Registers the provider a browser is redirected to. It is off unless a client id is configured, and
/// the session cookie stays the session scheme's own: the provider only produces a principal.
public static class ExternalSignin
{
    public static void Configure(AuthenticationBuilder auth, AuthSettings settings)
    {
        var provider = settings.External;

        if (string.IsNullOrWhiteSpace(provider.ClientId))
        {
            return;
        }

        auth.AddOAuth(AuthSettings.ExternalScheme, options =>
        {
            options.ClientId = provider.ClientId;
            options.ClientSecret = provider.ClientSecret;
            options.AuthorizationEndpoint = provider.AuthorizationEndpoint;
            options.TokenEndpoint = provider.TokenEndpoint;
            options.UserInformationEndpoint = provider.UserInformationEndpoint;
            options.UsePkce = provider.UsePkce;

            foreach (var scope in provider.Scopes)
            {
                options.Scope.Add(scope);
            }

            // Where the provider sends the browser back, which is also the path to register as this
            // application's callback URL with the provider.
            options.CallbackPath = new PathString(AuthSettings.ExternalCallbackPath);

            // The two claims the session is built from. The names come from the configuration because
            // providers answer the user information endpoint in their own shape.
            options.ClaimActions.MapJsonKey(AuthSettings.SignInIdClaim, provider.IdClaimPath);
            options.ClaimActions.MapJsonKey(AuthSettings.DisplayNameClaim, provider.DisplayNameClaimPath);
            options.ClaimActions.MapAll();
        });
    }
}
