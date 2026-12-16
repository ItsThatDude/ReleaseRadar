using System.Security.Claims;
using Microsoft.Extensions.Configuration;
using ReleaseRadar.Web.Services.Auth;

namespace ReleaseRadar.Web.Tests;

public class AuthSettingsTests
{
    /// The same reading of the <c>Auth</c> section the application does, from keys spelled out here so each
    /// test says which configuration it means.
    private static AuthSettings Configured(params (string Key, string Value)[] entries)
    {
        return AuthSettings.From(
            new ConfigurationBuilder()
                .AddInMemoryCollection(entries.ToDictionary(entry => entry.Key, entry => (string?)entry.Value))
                .Build());
    }

    [Fact]
    public void Unconfigured_leaves_both_sign_in_modes_off()
    {
        var settings = Configured();

        Assert.Equal(480, settings.SessionMinutes);
        Assert.True(settings.CookieSecure);
        Assert.Empty(settings.Accounts);
        Assert.False(settings.HasLocalAccounts);
        Assert.False(settings.HasExternalProvider);
        Assert.False(settings.HasAnyProvider);
    }

    [Fact]
    public void The_session_length_and_the_cookie_choice_are_the_ones_configured()
    {
        var settings = Configured(
            ("Auth:SessionMinutes", "30"),
            ("Auth:CookieSecure", "false"));

        Assert.Equal(30, settings.SessionMinutes);
        Assert.False(settings.CookieSecure);
    }

    [Fact]
    public void The_accounts_are_read_in_order_and_without_their_surrounding_space()
    {
        var settings = Configured(
            ("Auth:Accounts:0:SignIn", " demo "),
            ("Auth:Accounts:0:DisplayName", " Demo user "),
            ("Auth:Accounts:0:Password", " demo-password "),
            ("Auth:Accounts:1:SignIn", "ops"),
            ("Auth:Accounts:1:Password", "ops-password"));

        Assert.Equal(2, settings.Accounts.Count);
        Assert.Equal("demo", settings.Accounts[0].SignIn);
        Assert.Equal("Demo user", settings.Accounts[0].DisplayName);
        Assert.Equal("demo-password", settings.Accounts[0].Password);
        Assert.True(settings.HasLocalAccounts);
    }

    [Fact]
    public void An_account_listed_without_a_password_is_not_an_account()
    {
        var settings = Configured(
            ("Auth:Accounts:0:SignIn", "demo"),
            ("Auth:Accounts:0:DisplayName", "Demo user"));

        Assert.Single(settings.Accounts);
        Assert.Equal(string.Empty, settings.Accounts[0].Password);
        Assert.False(settings.HasLocalAccounts);
    }

    [Fact]
    public void The_provider_stays_off_without_a_client_id()
    {
        var settings = Configured(
            ("Auth:External:DisplayName", "github"),
            ("Auth:External:AuthorizationEndpoint", "https://github.com/login/oauth/authorize"));

        Assert.False(settings.HasExternalProvider);
        Assert.False(settings.HasAnyProvider);
    }

    [Fact]
    public void The_provider_is_read_from_its_own_section()
    {
        var settings = Configured(
            ("Auth:External:DisplayName", "github"),
            ("Auth:External:ClientId", "client"),
            ("Auth:External:ClientSecret", "secret"),
            ("Auth:External:AuthorizationEndpoint", "https://github.com/login/oauth/authorize"),
            ("Auth:External:TokenEndpoint", "https://github.com/login/oauth/access_token"),
            ("Auth:External:UserInformationEndpoint", "https://api.github.com/user"),
            ("Auth:External:UsePkce", "false"),
            ("Auth:External:Scopes:0", "openid"),
            ("Auth:External:Scopes:1", "read:user"),
            ("Auth:External:IdClaimPath", "login"),
            ("Auth:External:DisplayNameClaimPath", "name"));

        Assert.True(settings.HasExternalProvider);
        Assert.Equal("client", settings.External.ClientId);
        Assert.Equal("https://api.github.com/user", settings.External.UserInformationEndpoint);
        Assert.False(settings.External.UsePkce);
        Assert.Equal(["openid", "read:user"], settings.External.Scopes);
        Assert.Equal("login", settings.External.IdClaimPath);
    }

    [Fact]
    public void A_session_is_the_same_pair_of_claims_whichever_way_it_was_started()
    {
        var claims = AuthSettings.CreateClaims("demo", "Demo user");

        Assert.Equal(
            "demo",
            claims.First(claim => claim.Type == AuthSettings.SignInIdClaim).Value);
        Assert.Equal(
            "Demo user",
            claims.First(claim => claim.Type == AuthSettings.DisplayNameClaim).Value);
    }

    [Fact]
    public void An_account_the_provider_has_no_display_name_for_is_still_named()
    {
        var claims = AuthSettings.CreateClaims("ext-1", null);

        Assert.Equal(
            "ext-1",
            claims.First(claim => claim.Type == AuthSettings.DisplayNameClaim).Value);
    }

    [Fact]
    public void The_cookie_is_minted_from_an_authenticated_identity()
    {
        var principal = AuthSettings.CreatePrincipal("demo", "Demo user");

        Assert.True(SignInGuard.IsSignedIn(principal));
        Assert.Equal(AuthSettings.SessionScheme, ((ClaimsIdentity)principal.Identity!).AuthenticationType);
    }

    [Fact]
    public void A_request_with_no_identity_of_its_own_is_not_signed_in()
    {
        Assert.False(SignInGuard.IsSignedIn((ClaimsPrincipal?)null));
        Assert.False(SignInGuard.IsSignedIn(new ClaimsPrincipal()));
        Assert.False(SignInGuard.IsSignedIn(new ClaimsPrincipal(new ClaimsIdentity([new Claim("name", "someone")]))));
    }

    [Fact]
    public void The_handle_to_show_is_whatever_this_provider_calls_its_users()
    {
        Assert.Equal(
            "demo",
            AuthSettings.SignInIdOf(AuthSettings.CreatePrincipal("demo", "Demo user")));

        // Providers name their users differently, so the claims are tried in order, and a provider that
        // named nothing leaves a session that cannot be called anything.
        Assert.Equal(
            "octocat",
            AuthSettings.SignInIdOf(
                new ClaimsPrincipal(new ClaimsIdentity([new Claim("preferred_username", "octocat")], "external"))));
        Assert.Equal(string.Empty, AuthSettings.SignInIdOf(new ClaimsPrincipal()));
    }
}
