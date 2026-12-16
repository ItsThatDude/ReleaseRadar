using ReleaseRadar.Core.Sources.Releases;
using Microsoft.AspNetCore.Http;
using ReleaseRadar.Web.Services.Auth;

namespace ReleaseRadar.Web.Tests;

public class ExternalSigninTests
{
    // The page the guard watches, and the page the provider flow is expected to end on.
    private const string WatchForms = SignInGuard.ManagementRoute;

    [Fact]
    public async Task The_flow_starts_by_sending_the_browser_to_the_provider()
    {
        using var idp = new FakeIdentityProvider();
        using var app = new SigninTestApp(AuthFixtures.ProviderOnly(idp.Url));

        var answer = await app.Get(AuthSettings.ExternalPath);

        Assert.Equal(StatusCodes.Status302Found, (int)answer.StatusCode);
        Assert.StartsWith(idp.Url, SigninTestApp.LocationOf(answer));
        Assert.Equal("fake-client", SigninTestApp.QueryIn(answer, "client_id"));
        Assert.NotNull(SigninTestApp.QueryIn(answer, "state"));

        // Where the provider is told to bring the browser back, which is the URL to register as this
        // application's callback.
        Assert.Equal($"{app.Root}{AuthSettings.ExternalCallbackPath}", SigninTestApp.QueryIn(answer, "redirect_uri"));
    }

    [Fact]
    public async Task A_browser_is_asked_for_the_verifier_the_challenge_carries()
    {
        using var idp = new FakeIdentityProvider();
        using var app = new SigninTestApp(AuthFixtures.ProviderOnly(idp.Url));

        var location = SigninTestApp.LocationOf(await app.Get(AuthSettings.ExternalPath));

        // An intercepted request cannot spend a code the browser is holding: it has to arrive with the
        // verifier that goes with the challenge.
        Assert.Contains("code_challenge_method=S256", location);
        Assert.Contains("code_challenge=", location);
    }

    [Fact]
    public async Task The_challenge_leaves_something_for_the_browser_to_carry_back()
    {
        using var idp = new FakeIdentityProvider();
        using var app = new SigninTestApp(AuthFixtures.ProviderOnly(idp.Url));

        var challenge = await app.Get(AuthSettings.ExternalPath);
        var cookies = SigninTestApp.CookiesIn(challenge);

        Assert.NotEqual(string.Empty, cookies);

        // The session cookie is not one of them: nothing has been decided about this browser yet.
        Assert.Null(SigninTestApp.SessionCookieIn(challenge));
    }

    [Fact]
    public async Task A_code_the_provider_exchanges_mints_the_session()
    {
        using var idp = new FakeIdentityProvider();
        using var app = new SigninTestApp(AuthFixtures.ProviderOnly(idp.Url));

        var (_, callback) = await app.ProviderFlow();

        Assert.Equal(StatusCodes.Status302Found, (int)callback.StatusCode);
        Assert.Equal(WatchForms, SigninTestApp.LocationOf(callback));
        Assert.NotNull(SigninTestApp.SessionCookieIn(callback));
    }

    [Fact]
    public async Task The_session_the_provider_mints_opens_the_watch_forms()
    {
        using var idp = new FakeIdentityProvider();
        using var app = new SigninTestApp(AuthFixtures.ProviderOnly(idp.Url));

        var session = await app.SessionCookieOfBrowserSignedInThroughProvider();

        Assert.Equal(StatusCodes.Status200OK, (int)(await app.Get(WatchForms, cookies: session)).StatusCode);
    }

    [Fact]
    public async Task A_state_this_application_never_issued_answers_a_problem()
    {
        using var idp = new FakeIdentityProvider();
        using var app = new SigninTestApp(AuthFixtures.ProviderOnly(idp.Url));

        var (_, callback) = await app.ProviderFlow(state: "a state this application never issued");

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)callback.StatusCode);
        Assert.Contains("Provider did not identify this browser", await SigninTestApp.BodyOfAsync(callback));
        Assert.Null(SigninTestApp.SessionCookieIn(callback));
    }

    [Fact]
    public async Task The_state_repeated_without_the_cookie_that_goes_with_it_answers_a_problem()
    {
        using var idp = new FakeIdentityProvider();
        using var app = new SigninTestApp(AuthFixtures.ProviderOnly(idp.Url));

        var challenge = await app.Get(AuthSettings.ExternalPath);

        // A browser that only repeats the URL it was handed gets nowhere: the state is checked against
        // what this application remembers issuing.
        var callback = await app.Get(
            $"{AuthSettings.ExternalCallbackPath}?state={Uri.EscapeDataString(SigninTestApp.QueryIn(challenge, "state") ?? string.Empty)}");

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)callback.StatusCode);
        Assert.Null(SigninTestApp.SessionCookieIn(callback));
    }

    [Fact]
    public async Task A_browser_carrying_another_browsers_state_answers_a_problem()
    {
        using var idp = new FakeIdentityProvider();
        using var app = new SigninTestApp(AuthFixtures.ProviderOnly(idp.Url));

        // Two browsers start the flow. The second comes back repeating the first one's state with its own
        // cookies, which is the shape of a request that has been replayed rather than followed.
        var first = await app.Get(AuthSettings.ExternalPath);
        var second = await app.Get(AuthSettings.ExternalPath);

        var callback = await app.Get(
            $"{AuthSettings.ExternalCallbackPath}?state={Uri.EscapeDataString(SigninTestApp.QueryIn(first, "state") ?? string.Empty)}",
            cookies: SigninTestApp.CookiesIn(second));

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)callback.StatusCode);
        Assert.Null(SigninTestApp.SessionCookieIn(callback));
    }

    [Fact]
    public async Task A_code_the_provider_will_not_exchange_answers_a_problem()
    {
        using var idp = new FakeIdentityProvider(refusesTheCode: true);
        using var app = new SigninTestApp(AuthFixtures.ProviderOnly(idp.Url));

        var (_, callback) = await app.ProviderFlow();

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)callback.StatusCode);
        Assert.Contains("Provider did not identify this browser", await SigninTestApp.BodyOfAsync(callback));
        Assert.Null(SigninTestApp.SessionCookieIn(callback));
    }

    [Fact]
    public async Task A_provider_that_names_no_account_mints_no_session()
    {
        using var idp = new FakeIdentityProvider(userInfo: """{"id":"ext-1","nickname":"Ada Lovelace"}""");

        // Both claim paths point at something this provider does not answer, and nothing in the answer is
        // one of the names the session is willing to fall back to. That is the configuration's problem to
        // fix, and the detail says which setting to look at.
        using var app = new SigninTestApp(
            AuthFixtures.ProviderNamedBy(idp.Url, idClaimPath: "sign_in", displayNameClaimPath: "display_name"));

        var (_, callback) = await app.ProviderFlow();

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)callback.StatusCode);
        Assert.Contains("Provider named no account", await SigninTestApp.BodyOfAsync(callback));
        Assert.Contains("IdClaimPath", await SigninTestApp.BodyOfAsync(callback));
        Assert.Null(SigninTestApp.SessionCookieIn(callback));
    }

    [Fact]
    public async Task An_account_without_a_display_name_is_still_an_account()
    {
        using var idp = new FakeIdentityProvider(userInfo: """{"sub":"ext-1"}""");
        using var app = new SigninTestApp(AuthFixtures.ProviderNamedBy(idp.Url, displayNameClaimPath: "nickname"));

        var (_, callback) = await app.ProviderFlow();

        // The handle came from a claim the provider does answer, so the session is minted and the
        // display name falls back to that handle.
        Assert.Equal(StatusCodes.Status302Found, (int)callback.StatusCode);
        Assert.NotNull(SigninTestApp.SessionCookieIn(callback));
    }

    [Fact]
    public async Task A_deployment_with_both_modes_offers_both_and_both_end_in_one_session()
    {
        using var idp = new FakeIdentityProvider();
        using var app = new SigninTestApp(AuthFixtures.LocalAndProvider(idp.Url));

        var password = await app.PostForm(
            AuthSettings.PasswordPath,
            $"signIn={AuthFixtures.SignIn}&password={AuthFixtures.RightPassword}");
        var challenge = await app.Get(AuthSettings.ExternalPath);

        Assert.NotNull(SigninTestApp.SessionCookieIn(password));
        Assert.Equal(StatusCodes.Status302Found, (int)challenge.StatusCode);
        Assert.StartsWith(idp.Url, SigninTestApp.LocationOf(challenge));

        // Either way in opens the same page, which is what "signed in" meaning one thing comes down to.
        var session = await app.SessionCookieOfBrowserSignedInThroughProvider();

        Assert.Equal(StatusCodes.Status200OK, (int)(await app.Get(WatchForms, cookies: session)).StatusCode);
    }

    [Fact]
    public async Task A_deployment_with_no_client_id_offers_no_provider_flow()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var answer = await app.Get(AuthSettings.ExternalPath);

        Assert.Equal(StatusCodes.Status404NotFound, (int)answer.StatusCode);
    }

    [Fact]
    public async Task The_gate_cannot_tell_the_two_ways_in_apart()
    {
        using var idp = new FakeIdentityProvider();
        using var app = new SigninTestApp(AuthFixtures.ProviderOnly(idp.Url), [new ReleaseWatchConfiguration
        {
            Id = Guid.NewGuid(),
            Name = "nginx watch",
            Type = "fake",
            Parameters = new Dictionary<string, string> { ["version"] = "9.4.0" },
        }]);

        // What decides whether a scan is allowed is the session, and nothing about how it was started.
        var session = await app.SessionCookieOfBrowserSignedInThroughProvider();

        var scan = await app.PostJson("/api/releases/scan", "{}", cookies: session);

        Assert.Equal(StatusCodes.Status200OK, (int)scan.StatusCode);
        Assert.Equal(1, SigninTestApp.Number(await SigninTestApp.JsonOfAsync(scan), "newEntries"));
    }
}
