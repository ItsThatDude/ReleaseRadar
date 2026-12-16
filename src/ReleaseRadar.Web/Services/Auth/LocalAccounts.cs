using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ReleaseRadar.Web.Services.Auth;

/// The accounts that sign in with a password held in this application's configuration. A configured
/// password is hashed once, when the service is created, and only the hash is kept: a configuration
/// file holding a plain password is announced with the hash to put in its place.
public sealed class LocalAccounts
{
    private static readonly PasswordHasher<string> hasher = new(new HasherOptions());

    /// The account a browser signed in as: the handle to show, and the name to call them by. Deliberately
    /// not the stored entry, so the password hash never travels further than this service.
    public sealed class Account
    {
        public required string SignIn { get; init; }
        public required string DisplayName { get; init; }
    }

    private sealed record Known(string SignIn, string DisplayName, string PasswordHash);

    private readonly List<Known> known;

    public LocalAccounts(AuthSettings settings, ILogger<LocalAccounts> log)
    {
        known = [];

        foreach (var configured in settings.Accounts)
        {
            var signIn = configured.SignIn.Trim();

            if (string.IsNullOrEmpty(configured.Password) || string.IsNullOrEmpty(signIn))
            {
                continue;
            }

            var alreadyHashed = IsStoredHash(configured.Password, signIn);
            var entry = new Known(
                SignIn: signIn,
                DisplayName: string.IsNullOrWhiteSpace(configured.DisplayName) ? signIn : configured.DisplayName.Trim(),
                PasswordHash: alreadyHashed ? configured.Password : hasher.HashPassword(signIn, configured.Password));

            known.Add(entry);

            if (!alreadyHashed)
            {
                var suggestion = $"""
                    "SignIn": "{entry.SignIn}",
                    "Password": "{entry.PasswordHash}"
                    """;

                log.LogWarning("""
                    Account "{SignIn}" signs in with a plain password. Put this in the configuration instead:
                    {Suggestion}
                    """, entry.SignIn, suggestion);
            }
        }
    }

    /// Whether local sign-in is on at all. While it is off, the password endpoint answers 404.
    public bool Enabled => known.Count > 0;

    /// The account whose password matches, or nothing. The comparison is the hasher's, so it neither
    /// short-circuits on length nor on content, and the sign-in handle is matched without case.
    public Account? Match(string? signIn, string? password)
    {
        if (signIn is null || string.IsNullOrEmpty(password))
        {
            return null;
        }

        var entry = known.FirstOrDefault(candidate => candidate.SignIn.Equals(signIn.Trim(), StringComparison.OrdinalIgnoreCase));

        if (entry is null)
        {
            return null;
        }

        return hasher.VerifyHashedPassword(entry.SignIn, entry.PasswordHash, password) == PasswordVerificationResult.Failed
            ? null
            : new Account { SignIn = entry.SignIn, DisplayName = entry.DisplayName };
    }

    /// Whether a configured value is already the stored form. The hasher decides: it reads what it
    /// produced and refuses anything else, and what it refuses is a password to hash once. A typed password
    /// is not mistaken for a hash because of a character it happens to hold, and a hash taken from the
    /// startup log is put to work as it is.
    private static bool IsStoredHash(string configured, string signIn)
    {
        try
        {
            hasher.VerifyHashedPassword(signIn, configured, string.Empty);

            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// The identity the session cookie is minted from: an authenticated identity carrying the same
    /// claims an external provider produces.
    public ClaimsPrincipal CreatePrincipal(Account account)
    {
        return AuthSettings.CreatePrincipal(account.SignIn, account.DisplayName);
    }
}

/// The hasher takes its settings through the configuration system; the defaults are what is wanted here,
/// and nothing in this application changes them.
internal sealed class HasherOptions : IOptions<PasswordHasherOptions>
{
    private readonly PasswordHasherOptions value = new();

    public PasswordHasherOptions Value => value;
}
