using Microsoft.AspNetCore.Http;
using ReleaseRadar.Web.Services.Auth;

namespace ReleaseRadar.Web.Tests;

public class SigninPageTests
{
    // The page the guard watches. A sign-in is expected to end here, which is where the browser was looking
    // when it was sent to the sign-in page.
    private const string WatchForms = SignInGuard.ManagementRoute;

    private static async Task<HttpResponseMessage> SignedInBrowserAnswer(
        SigninTestApp app,
        string path,
        string signIn = AuthFixtures.SignIn,
        string password = AuthFixtures.RightPassword)
    {
        var session = await app.SessionCookieOfSignedInBrowser(signIn, password);

        return await app.Get(path, cookies: session);
    }

    [Fact]
    public async Task A_password_that_matches_mints_the_session_cookie()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var answer = await app.PostForm(
            AuthSettings.PasswordPath,
            $"signIn={AuthFixtures.SignIn}&password={AuthFixtures.RightPassword}&return={Uri.EscapeDataString(WatchForms)}");

        Assert.Equal(StatusCodes.Status302Found, (int)answer.StatusCode);
        Assert.Equal(WatchForms, SigninTestApp.LocationOf(answer));
        Assert.NotNull(SigninTestApp.SessionCookieIn(answer));
    }

    [Fact]
    public async Task A_return_this_application_would_not_send_the_browser_to_is_dropped()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        // The sign-in link carries the page the browser came from, and that page is this application's own.
        // A return pointing somewhere else is not followed: the browser is signed in and left at the
        // application, which is the one thing a crafted sign-in link cannot be allowed to change.
        foreach (var returnTo in new[] { "https://elsewhere.example/configurations", "//elsewhere.example/configurations" })
        {
            var answer = await app.PostForm(
                AuthSettings.PasswordPath,
                $"signIn={AuthFixtures.SignIn}&password={AuthFixtures.RightPassword}&return={Uri.EscapeDataString(returnTo)}");

            Assert.Equal(StatusCodes.Status302Found, (int)answer.StatusCode);
            Assert.Equal("/", SigninTestApp.LocationOf(answer));
            Assert.NotNull(SigninTestApp.SessionCookieIn(answer));
        }
    }

    [Fact]
    public async Task The_session_cookie_is_an_http_only_one_for_the_whole_application()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var cookies = SigninTestApp.RawCookiesIn(
            await app.PostForm(
                AuthSettings.PasswordPath,
                $"signIn={AuthFixtures.SignIn}&password={AuthFixtures.RightPassword}"));

        // The attributes travel with the cookie and are part of what is under test: a session cookie a script
        // can read, or one that only reaches the page that minted it, is not a session.
        Assert.Contains(AuthSettings.SessionCookie, cookies);
        Assert.Contains("path=/", cookies);
        Assert.Contains("httponly", cookies);
        Assert.Contains("samesite=lax", cookies);
    }

    [Fact]
    public async Task The_session_cookie_needs_https_only_when_the_configuration_says_so()
    {
        using var open = new SigninTestApp(AuthFixtures.LocalOnly());

        var plain = SigninTestApp.RawCookiesIn(
            await open.PostForm(
                AuthSettings.PasswordPath,
                $"signIn={AuthFixtures.SignIn}&password={AuthFixtures.RightPassword}"));

        // A secure cookie is one a plain http application never gets back, which is why the development
        // configuration turns this off.
        Assert.False(plain.Contains("secure", StringComparison.Ordinal));

        using var closed = new SigninTestApp(AuthFixtures.LocalOnlyWithSecureCookie());

        var secure = SigninTestApp.RawCookiesIn(
            await closed.PostForm(
                AuthSettings.PasswordPath,
                $"signIn={AuthFixtures.SignIn}&password={AuthFixtures.RightPassword}"));

        Assert.True(secure.Contains("secure", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_password_that_does_not_match_answers_a_problem()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var answer = await app.PostForm(
            AuthSettings.PasswordPath,
            $"signIn={AuthFixtures.SignIn}&password={AuthFixtures.WrongPassword}");

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)answer.StatusCode);
        Assert.Contains("application/problem+json", SigninTestApp.ContentTypeOf(answer));
        Assert.Contains("Still signed out", await SigninTestApp.BodyOfAsync(answer));
        Assert.Null(SigninTestApp.SessionCookieIn(answer));
    }

    [Fact]
    public async Task An_unknown_account_is_answered_exactly_like_a_wrong_password()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var wrongAccount = await app.PostForm(
            AuthSettings.PasswordPath,
            $"signIn=nobody&password={AuthFixtures.RightPassword}");
        var wrongPassword = await app.PostForm(
            AuthSettings.PasswordPath,
            $"signIn={AuthFixtures.SignIn}&password={AuthFixtures.WrongPassword}");

        Assert.Equal(StatusCodes.Status401Unauthorized, (int)wrongAccount.StatusCode);
        Assert.Equal(StatusCodes.Status401Unauthorized, (int)wrongPassword.StatusCode);

        // One answer for both, so the endpoint cannot be used to find out which accounts exist.
        Assert.Equal(await SigninTestApp.BodyOfAsync(wrongAccount), await SigninTestApp.BodyOfAsync(wrongPassword));
    }

    [Fact]
    public async Task The_password_form_is_closed_when_only_a_provider_is_configured()
    {
        using var idp = new FakeIdentityProvider();
        using var app = new SigninTestApp(AuthFixtures.ProviderOnly(idp.Url));

        var answer = await app.PostForm(
            AuthSettings.PasswordPath,
            $"signIn={AuthFixtures.SignIn}&password={AuthFixtures.RightPassword}");

        Assert.Equal(StatusCodes.Status404NotFound, (int)answer.StatusCode);
        Assert.Contains("No local accounts", await SigninTestApp.BodyOfAsync(answer));
    }

    [Fact]
    public async Task An_unsigned_browser_that_asks_for_the_watch_forms_goes_to_the_sign_in_page()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var answer = await app.Get(WatchForms);

        Assert.Equal(StatusCodes.Status302Found, (int)answer.StatusCode);
        Assert.Equal($"{AuthSettings.SignInPath}?return=%2Fconfigurations", SigninTestApp.LocationOf(answer));
        Assert.Null(SigninTestApp.SessionCookieIn(answer));
    }

    [Fact]
    public async Task The_session_this_application_mints_opens_the_watch_forms()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var answer = await SignedInBrowserAnswer(app, WatchForms);

        Assert.Equal(StatusCodes.Status200OK, (int)answer.StatusCode);
        Assert.Equal("the watch forms", await SigninTestApp.BodyOfAsync(answer));
    }

    [Fact]
    public async Task Signing_out_asks_the_browser_for_the_sign_in_page_again()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var session = await app.SessionCookieOfSignedInBrowser(AuthFixtures.SignIn, AuthFixtures.RightPassword);
        var signedOut = await app.Get(AuthSettings.SignOutPath, cookies: session);

        Assert.Equal(StatusCodes.Status302Found, (int)signedOut.StatusCode);
        Assert.Equal(AuthSettings.SignInPath, SigninTestApp.LocationOf(signedOut));

        // The cookie a sign-out hands back is an empty one: sent along, it is no session at all.
        Assert.Equal($"{AuthSettings.SessionCookie}=", SigninTestApp.SessionCookieIn(signedOut));

        var forms = await app.Get(WatchForms, cookies: SigninTestApp.SessionCookieIn(signedOut));

        Assert.Equal(StatusCodes.Status302Found, (int)forms.StatusCode);
    }

    [Fact]
    public async Task A_cookie_this_application_did_not_mint_does_not_open_the_watch_forms()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var session = await app.SessionCookieOfSignedInBrowser(AuthFixtures.SignIn, AuthFixtures.RightPassword);

        // The same name and the same length, one character off: the session was signed by this application,
        // so a copy that was not is worth nothing.
        var forms = await app.Get(WatchForms, cookies: Tamper(session));

        Assert.Equal(StatusCodes.Status302Found, (int)forms.StatusCode);
        Assert.Equal($"{AuthSettings.SignInPath}?return=%2Fconfigurations", SigninTestApp.LocationOf(forms));
    }

    [Fact]
    public async Task A_sign_in_ends_on_the_page_the_browser_asked_for()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var answer = await app.PostForm(
            AuthSettings.PasswordPath,
            $"signIn={AuthFixtures.SignIn}&password={AuthFixtures.RightPassword}&return=%2Finventory%2Fversions");

        Assert.Equal("/inventory/versions", SigninTestApp.LocationOf(answer));
    }

    [Fact]
    public async Task A_return_path_outside_this_application_ends_on_the_root()
    {
        using var app = new SigninTestApp(AuthFixtures.LocalOnly());

        var answer = await app.PostForm(
            AuthSettings.PasswordPath,
            $"signIn={AuthFixtures.SignIn}&password={AuthFixtures.RightPassword}&return={Uri.EscapeDataString("https://elsewhere.example/")}");

        Assert.Equal("/", SigninTestApp.LocationOf(answer));
    }

    [Fact]
    public async Task Nothing_is_signed_in_when_no_sign_in_mode_is_configured()
    {
        using var app = new SigninTestApp(AuthFixtures.NoSignin());

        var password = await app.PostForm(AuthSettings.PasswordPath, $"signIn={AuthFixtures.SignIn}&password=x");
        var forms = await app.Get(WatchForms);
        var versions = await app.Get("/api/releases");

        Assert.Equal(StatusCodes.Status404NotFound, (int)password.StatusCode);
        Assert.Equal(StatusCodes.Status302Found, (int)forms.StatusCode);
        Assert.Equal(StatusCodes.Status200OK, (int)versions.StatusCode);
    }

    /// The session cookie with one character of its value changed, which is what a forged or mis-copied
    /// session looks like to this application.
    private static string Tamper(string session)
    {
        var last = session.Length - 1;

        return $"{session.Substring(0, last)}{(session[last] == 'a' ? 'b' : 'a')}";
    }
}
