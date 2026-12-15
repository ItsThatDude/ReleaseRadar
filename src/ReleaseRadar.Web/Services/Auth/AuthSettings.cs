using System.Security.Claims;

namespace ReleaseRadar.Web.Services.Auth;

/// Bound once from the <c>Auth</c> section of the configuration: who may sign in, how long a session
/// lives, and what the browser is sent to when it is not signed in. Both sign-in modes end in the same
/// session cookie, so everything else only has to know about that cookie.
public record AuthSettings(
    int SessionMinutes,
    bool CookieSecure,
    List<LocalAccount> Accounts,
    ExternalProvider External)
{
    // The scheme that owns the session cookie. The local accounts and an external provider both sign
    // into it, so the rest of the application has one cookie to think about.
    public const string SessionScheme = "ReleaseRadar.Session";
    public const string ExternalScheme = "ReleaseRadar.External";
    public const string SessionCookie = "ReleaseRadar.Session";

    // /signin is the form, /signin/password is where the form posts, /signin/signout drops the session
    // again, /signin/external starts the provider flow and its callback is where the provider sends the
    // browser back.
    public const string SignInPath = "/signin";
    public const string PasswordPath = "/signin/password";
    public const string SignOutPath = "/signin/signout";
    public const string ExternalPath = "/signin/external";
    public const string ExternalCallbackPath = "/signin/external/callback";

    // Claims the session is built from: who signed in, and what to call them.
    public const string SignInIdClaim = "radar.sign-in";
    public const string DisplayNameClaim = "radar.display-name";

    public bool HasLocalAccounts => Accounts.Any(account => !string.IsNullOrWhiteSpace(account.Password));
    public bool HasExternalProvider => !string.IsNullOrWhiteSpace(External.ClientId);
    public bool HasAnyProvider => HasLocalAccounts || HasExternalProvider;

    /// Reads the <c>Auth</c> section. Anything missing falls back to the value that works for a
    /// deployment that has not configured sign-in yet, which is an account list and a provider that
    /// are both switched off.
    public static AuthSettings From(IConfiguration configuration)
    {
        var auth = configuration.GetSection("Auth");

        return new AuthSettings(
            SessionMinutes: auth.GetValue("SessionMinutes", 480),
            CookieSecure: auth.GetValue("CookieSecure", true),
            Accounts: [
                .. auth.GetSection("Accounts").GetChildren().Select(configured => new LocalAccount(
                    SignIn: Text(configured, "SignIn", string.Empty),
                    DisplayName: Text(configured, "DisplayName", string.Empty),
                    Password: Text(configured, "Password", string.Empty)))
            ],
            External: new ExternalProvider(
                DisplayName: Text(auth, "External:DisplayName", "external provider"),
                ClientId: Text(auth, "External:ClientId", string.Empty),
                ClientSecret: Text(auth, "External:ClientSecret", string.Empty),
                AuthorizationEndpoint: Text(auth, "External:AuthorizationEndpoint", string.Empty),
                TokenEndpoint: Text(auth, "External:TokenEndpoint", string.Empty),
                UserInformationEndpoint: Text(auth, "External:UserInformationEndpoint", string.Empty),
                UsePkce: auth.GetValue("External:UsePkce", true),
                Scopes: auth.GetSection("External:Scopes").Get<List<string>>() ?? [],
                IdClaimPath: Text(auth, "External:IdClaimPath", "sub"),
                DisplayNameClaimPath: Text(auth, "External:DisplayNameClaimPath", "name")));
    }

    /// The claim set both sign-in modes end up with, so the session cookie means the same thing
    /// whichever provider was used.
    public static List<Claim> CreateClaims(string signInId, string? displayName)
    {
        return [
            new Claim(SignInIdClaim, signInId),
            new Claim(DisplayNameClaim, string.IsNullOrWhiteSpace(displayName) ? signInId : displayName),
        ];
    }

    /// The identity the session cookie is minted from, whichever sign-in mode produced it. Both modes end
    /// with this same pair of claims, so a session means the same thing however it was obtained.
    public static ClaimsPrincipal CreatePrincipal(string signInId, string? displayName)
    {
        return new ClaimsPrincipal(new ClaimsIdentity(CreateClaims(signInId, displayName), SessionScheme));
    }

    /// The account handle to show in the UI. Providers name their users differently, and not every
    /// one is asked for by name, so the claims are tried in order.
    public static string SignInIdOf(ClaimsPrincipal principal)
    {
        return principal.FindFirst(SignInIdClaim)?.Value
            ?? principal.FindFirst("login")?.Value
            ?? principal.FindFirst("preferred_username")?.Value
            ?? principal.FindFirst(ClaimTypes.Name)?.Value
            ?? principal.FindFirst(DisplayNameClaim)?.Value
            ?? string.Empty;
    }

    private static string Text(IConfigurationSection section, string key, string fallback)
    {
        var value = section.GetValue<string>(key);

        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }
}

/// An account that signs in with a password held in this application's configuration. An account
/// with an empty <c>Password</c> is ignored, which is how a deployment turns local sign-in off.
public record LocalAccount(string SignIn, string DisplayName, string Password);

/// The external provider to redirect to. Ignored while <c>ClientId</c> is empty, which is how a
/// deployment turns external sign-in off. Any authorization-code provider fits, since all three
/// endpoints come from the configuration.
public record ExternalProvider(
    string DisplayName,
    string ClientId,
    string ClientSecret,
    string AuthorizationEndpoint,
    string TokenEndpoint,
    string UserInformationEndpoint,
    bool UsePkce,
    List<string> Scopes,
    string IdClaimPath,
    string DisplayNameClaimPath);
