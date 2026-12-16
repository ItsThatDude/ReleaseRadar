using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Http;

namespace ReleaseRadar.Web.Services.Auth;

/// Registers the provider a browser is redirected to. It is off unless a client id is configured, and
/// the session cookie stays the session scheme's own: the provider only produces a principal.
///
/// The provider answers the callback path itself - the authentication middleware hands a callback to
/// whichever scheme can answer a path, and never gets as far as the routing layer when one does - so the
/// moments this application has a say about are the events set here: what the provider is asked for once the
/// code is spent, what a session is minted from once the provider names an account, and what a browser the
/// provider refuses gets instead. The endpoint mapped behind <c>/signin/external/callback</c> only sees a
/// callback that never looked like an exchange at all.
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

            // Everything the provider answered about this account, and then the two claims the session is
            // built from. <c>MapAll</c> throws away whatever was mapped before it, so it goes first: the
            // names below are what makes a provider name an account at all, and losing them to a call that
            // clears the map is silent.
            options.ClaimActions.MapAll();
            options.ClaimActions.MapJsonKey(AuthSettings.SignInIdClaim, provider.IdClaimPath);
            options.ClaimActions.MapJsonKey(AuthSettings.DisplayNameClaim, provider.DisplayNameClaimPath);

            // The scheme spends the code and stops there: the user information document is this application's
            // call to make, and the one place the claim paths above mean anything. Asking with the access
            // token the exchange just produced is what a provider expects.
            options.Events.OnCreatingTicket = (creating) => AskTheProviderWhoThisIs(creating, provider);

            // The provider named an account: mint the session here, from that account, rather than letting
            // the scheme mint one out of whatever else the provider happened to answer with. That is what
            // makes a session mean the same thing whichever way the browser obtained it.
            options.Events.OnTicketReceived = (ticket) => SignInTheAccount(ticket, settings);

            // The provider reports a browser it is not sure about by failing the exchange: a state this
            // application never issued, a code the provider will not spend, a consent screen the user turned
            // down. Those are the browser's to put right, so a refusal answers the 401 the sign-in page can
            // show rather than being rethrown into a stack trace on a status page.
            options.Events.OnRemoteFailure = (refusal) => RefuseTheBrowser(refusal);
        });
    }

    /// The account lookup: the document the claim paths are written against. A provider that will not answer
    /// about this browser fails the flow, which ends as the refusal below; one that answers without naming
    /// anyone mints no session, which ends as the answer below.
    private static async Task AskTheProviderWhoThisIs(
        OAuthCreatingTicketContext creating,
        ExternalProvider provider)
    {
        if (string.IsNullOrWhiteSpace(provider.UserInformationEndpoint))
        {
            // No document to read the claim paths off, so nothing is mapped and the flow ends as an account
            // that was named by nothing.
            return;
        }

        var request = new HttpRequestMessage(HttpMethod.Get, provider.UserInformationEndpoint);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", creating.AccessToken);

        var answer = await creating.Backchannel.SendAsync(request, creating.HttpContext.RequestAborted);

        if (!answer.IsSuccessStatusCode)
        {
            throw new AuthenticationFailureException(
                $"The provider answered the user information endpoint with {answer.StatusCode}.");
        }

        using var document = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());

        // The claim paths configured for this deployment, run over that document.
        creating.RunClaimActions(document.RootElement);
    }

    /// The session for the account the provider named, and the page the browser was heading for when it
    /// was sent off to the provider. The claims that are not the two this application uses stay with the
    /// provider's answer and do not come along.
    private static async Task SignInTheAccount(TicketReceivedContext ticket, AuthSettings settings)
    {
        var principal = ticket.Principal;
        var signInId = principal is null ? string.Empty : AuthSettings.SignInIdOf(principal);

        if (string.IsNullOrEmpty(signInId))
        {
            // The code was spent and no one was named by it: the claim paths this deployment configured do
            // not match what this provider answers with. Nothing can be minted a session from, so nothing is.
            await SignInEndpoints.ProviderNamedNoAccount().ExecuteAsync(ticket.HttpContext);
        }
        else
        {
            await SignInEndpoints.SignInAsync(
                ticket.HttpContext,
                AuthSettings.CreatePrincipal(
                    signInId,
                    principal?.FindFirst(AuthSettings.DisplayNameClaim)?.Value),
                settings);

            // Where the browser was heading before the provider interrupted, which the challenge remembered.
            // A flow started from anywhere but a form ends on the watch list.
            ticket.HttpContext.Response.Redirect(
                string.IsNullOrEmpty(ticket.ReturnUri) ? SignInGuard.ManagementRoute : ticket.ReturnUri);
        }

        // The response above is the whole answer: the scheme has nothing left to do for this request, and
        // in particular gets no chance to mint a session of its own from the provider's raw claims.
        ticket.HandleResponse();
    }

    /// A browser the provider refused: asked to sign in again, with no session minted for it. The half-finished
    /// flow is the scheme's own to clean up, and it does that on the way to the failure.
    private static async Task RefuseTheBrowser(RemoteFailureContext refusal)
    {
        await SignInEndpoints.ProviderDidNotIdentify().ExecuteAsync(refusal.HttpContext);

        // The same reason as above: a response has been written, so the scheme stops here rather than
        // rethrowing the failure it was asked about.
        refusal.HandleResponse();
    }
}
