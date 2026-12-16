using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;
using ReleaseRadar.Web.Services.Auth;

namespace ReleaseRadar.Web.Tests;

/// The shapes the <c>Auth</c> section can take, spelled out here so each test says which one it means rather
/// than rebuilding a configuration to get there.
static class AuthFixtures
{
    public const string SignIn = "demo";
    public const string RightPassword = "right-in-the-config";
    public const string WrongPassword = "not-the-configured-one";

    /// The provider pair switched off, which is what an unset <c>Auth.External</c> binds to.
    public static ExternalProvider NoProvider => new(
        DisplayName: "external provider",
        ClientId: string.Empty,
        ClientSecret: string.Empty,
        AuthorizationEndpoint: string.Empty,
        TokenEndpoint: string.Empty,
        UserInformationEndpoint: string.Empty,
        UsePkce: true,
        Scopes: [],
        IdClaimPath: "sub",
        DisplayNameClaimPath: "name");

    /// A provider pointed at a <see cref="FakeIdentityProvider"/>. The endpoints are the only thing that
    /// differs between deployments, which is why all three of them come from the configuration.
    public static ExternalProvider ProviderAt(string baseUrl)
    {
        return new ExternalProvider(
            DisplayName: "Test IdP",
            ClientId: "fake-client",
            ClientSecret: "fake-secret",
            AuthorizationEndpoint: $"{baseUrl}/authorize",
            TokenEndpoint: $"{baseUrl}/token",
            UserInformationEndpoint: $"{baseUrl}/userinfo",
            UsePkce: true,
            Scopes: ["openid"],
            IdClaimPath: "sub",
            DisplayNameClaimPath: "name");
    }

    /// Local accounts only.
    public static AuthSettings LocalOnly(string password = RightPassword)
    {
        return new AuthSettings(
            SessionMinutes: 30,
            CookieSecure: false,
            Accounts: [new LocalAccount(SignIn, "Demo user", password)],
            External: NoProvider);
    }

    /// An external provider only: the password form has nothing to check against.
    public static AuthSettings ProviderOnly(string baseUrl)
    {
        return new AuthSettings(
            SessionMinutes: 30,
            CookieSecure: false,
            Accounts: [],
            External: ProviderAt(baseUrl));
    }

    /// Both at once, which is what a deployment that tolerates a lost provider looks like.
    public static AuthSettings LocalAndProvider(string baseUrl)
    {
        return new AuthSettings(
            SessionMinutes: 30,
            CookieSecure: false,
            Accounts: [new LocalAccount(SignIn, "Demo user", RightPassword)],
            External: ProviderAt(baseUrl));
    }

    /// Neither, which leaves the watch forms closed and the recorded versions open.
    public static AuthSettings NoSignin()
    {
        return new AuthSettings(
            SessionMinutes: 30,
            CookieSecure: false,
            Accounts: [],
            External: NoProvider);
    }

    /// Local accounts with a session cookie that needs https to reach the application.
    public static AuthSettings LocalOnlyWithSecureCookie()
    {
        return new AuthSettings(
            SessionMinutes: 30,
            CookieSecure: true,
            Accounts: [new LocalAccount(SignIn, "Demo user", RightPassword)],
            External: NoProvider);
    }

    /// Accounts exactly as a test names them, for the tests that are only about matching a password.
    public static AuthSettings WithAccounts(params LocalAccount[] accounts)
    {
        return new AuthSettings(
            SessionMinutes: 30,
            CookieSecure: false,
            Accounts: [.. accounts],
            External: NoProvider);
    }

    /// A provider whose answers are read through particular claim paths, which is the one thing that makes
    /// a provider name an account at all.
    public static AuthSettings ProviderNamedBy(
        string baseUrl,
        string idClaimPath = "sub",
        string displayNameClaimPath = "name")
    {
        var provider = ProviderAt(baseUrl);

        return new AuthSettings(
            SessionMinutes: 30,
            CookieSecure: false,
            Accounts: [],
            External: new ExternalProvider(
                DisplayName: provider.DisplayName,
                ClientId: provider.ClientId,
                ClientSecret: provider.ClientSecret,
                AuthorizationEndpoint: provider.AuthorizationEndpoint,
                TokenEndpoint: provider.TokenEndpoint,
                UserInformationEndpoint: provider.UserInformationEndpoint,
                UsePkce: provider.UsePkce,
                Scopes: provider.Scopes,
                IdClaimPath: idClaimPath,
                DisplayNameClaimPath: displayNameClaimPath));
    }
}

/// A source of the type the tests configure watches with, so a scan has something it can answer with and
/// no network is touched. The version it hands over is the one the watch asks for.
sealed class FakeReleaseSource : IReleaseSource
{
    public static FakeReleaseSource Instance => new();

    public string Type => "fake";

    public Task<IReadOnlyList<Release>> CheckAsync(ReleaseWatchConfiguration config, CancellationToken token)
    {
        return Task.FromResult<IReadOnlyList<Release>>([
            new Release
            {
                Version = config.Parameters.TryGetValue("version", out var version) ? version : "1.0.0",
                PublishedAt = DateTimeOffset.UtcNow,
                Url = "http://localhost/fake/releases",
            },
        ]);
    }
}

/// The inventory counterpart of <see cref="FakeReleaseSource"/>.
sealed class FakeInventorySource : IInventorySource
{
    public static FakeInventorySource Instance => new();

    public string Type => "fake";

    public Task<IReadOnlyList<InventoryVersion>> GetInventoryAsync(InventoryWatchConfiguration config, CancellationToken token)
    {
        return Task.FromResult<IReadOnlyList<InventoryVersion>>([
            new InventoryVersion
            {
                Name = config.Parameters.TryGetValue("name", out var name) ? name : "nginx",
                Version = config.Parameters.TryGetValue("version", out var version) ? version : "1.2.3",
            },
        ]);
    }
}
