using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using ReleaseRadar.Web.Services.Auth;

namespace ReleaseRadar.Web.Tests;

public class LocalAccountsTests
{
    /// Builds the accounts the way the application does, keeping the log it writes so a test can read what
    /// a startup announcement did and did not say.
    private static (LocalAccounts Accounts, RecordingLogger Log) Configured(AuthSettings settings)
    {
        var log = new RecordingLogger();

        return (new LocalAccounts(settings, log), log);
    }

    [Fact]
    public void The_account_whose_password_matches_answers_with_itself()
    {
        var (accounts, _) = Configured(AuthFixtures.WithAccounts(new LocalAccount("demo", "Demo user", "right-in-the-config")));

        var account = accounts.Match("demo", "right-in-the-config");

        Assert.NotNull(account);
        Assert.Equal("demo", account!.SignIn);
        Assert.Equal("Demo user", account!.DisplayName);
    }

    [Fact]
    public void A_wrong_password_answers_nothing()
    {
        var (accounts, _) = Configured(AuthFixtures.WithAccounts(new LocalAccount("demo", "Demo user", "right-in-the-config")));

        Assert.Null(accounts.Match("demo", "not-the-configured-one"));
    }

    [Fact]
    public void An_unknown_account_gets_the_same_answer_as_a_wrong_password()
    {
        var (accounts, _) = Configured(AuthFixtures.WithAccounts(new LocalAccount("demo", "Demo user", "right-in-the-config")));

        // Nothing here tells a caller which half of the pair it got wrong, so it cannot be used to find out
        // which accounts exist.
        Assert.Null(accounts.Match("nobody", "right-in-the-config"));
        Assert.Null(accounts.Match("demo", "not-the-configured-one"));
    }

    [Fact]
    public void The_handle_is_matched_without_case_or_surrounding_space()
    {
        var (accounts, _) = Configured(AuthFixtures.WithAccounts(new LocalAccount("  demo ", "Demo user", "right-in-the-config")));

        Assert.NotNull(accounts.Match("DEMO", "right-in-the-config"));
        Assert.NotNull(accounts.Match(" demo", "right-in-the-config"));
    }

    [Fact]
    public void An_account_with_no_password_is_not_offered_at_all()
    {
        var (accounts, _) = Configured(AuthFixtures.WithAccounts(new LocalAccount("demo", "Demo user", string.Empty)));

        Assert.False(accounts.Enabled);
        Assert.Null(accounts.Match("demo", string.Empty));
        Assert.Null(accounts.Match(null, "right-in-the-config"));
    }

    [Fact]
    public void The_answer_carries_no_more_than_the_name_of_the_account()
    {
        var (accounts, _) = Configured(AuthFixtures.WithAccounts(new LocalAccount("demo", "Demo user", "right-in-the-config")));

        var account = accounts.Match("demo", "right-in-the-config");

        // The stored entry, hash and all, stays inside this service: what comes out is only ever a name to
        // show and a name to call the person by.
        Assert.Equal("demo", account!.SignIn);
        Assert.Equal("Demo user", account!.DisplayName);
    }

    [Fact]
    public void The_display_name_falls_back_to_the_handle()
    {
        var (accounts, _) = Configured(AuthFixtures.WithAccounts(new LocalAccount("ops", string.Empty, "ops-password")));

        var account = accounts.Match("ops", "ops-password");

        Assert.NotNull(account);
        Assert.Equal("ops", account!.DisplayName);
    }

    [Fact]
    public void A_plain_password_is_hashed_at_startup_and_the_hash_is_offered_up()
    {
        var (accounts, log) = Configured(AuthFixtures.WithAccounts(new LocalAccount("demo", "Demo user", "right-in-the-config")));

        var hash = HashMentionedIn(log.Lines);

        // The point of the log line is that it can be pasted back into the configuration, so the hash is
        // in it. The hash is what the first round announced, which is what the second round needs.
        Assert.NotNull(hash);
        Assert.True(accounts.Match("demo", "right-in-the-config") is not null);
    }

    [Fact]
    public void A_hash_already_in_the_configuration_is_used_as_stored()
    {
        var (firstRound, firstLog) = Configured(AuthFixtures.WithAccounts(new LocalAccount("demo", "Demo user", "right-in-the-config")));

        var hash = HashMentionedIn(firstLog.Lines);

        var (secondRound, secondLog) = Configured(AuthFixtures.WithAccounts(new LocalAccount("demo", "Demo user", hash!)));

        Assert.True(secondRound.Enabled);
        Assert.NotNull(secondRound.Match("demo", "right-in-the-config"));
        Assert.Null(secondRound.Match("demo", "not-the-configured-one"));

        // Nothing to announce this time: the configuration already holds the pasteable value.
        Assert.Equal(string.Empty, string.Join(string.Empty, secondLog.Lines));
    }

    [Fact]
    public void The_configured_password_itself_never_reaches_the_log()
    {
        var (_, log) = Configured(AuthFixtures.WithAccounts(new LocalAccount("demo", "Demo user", "right-in-the-config")));

        Assert.NotEmpty(log.Lines);
        Assert.True(log.Lines.All(line => !line.Contains("right-in-the-config", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_plain_password_holding_a_dollar_sign_is_still_a_password()
    {
        // The stored form says what it is by being readable to the hasher, not by one character it
        // happens to hold, so a typed password with that character in it is hashed like any other.
        var (accounts, log) = Configured(AuthFixtures.WithAccounts(new LocalAccount("demo", "Demo user", "pa$$word")));

        Assert.NotNull(accounts.Match("demo", "pa$$word"));
        Assert.Null(accounts.Match("demo", "anything-else"));
        Assert.NotEmpty(log.Lines);
    }

    [Fact]
    public void What_the_log_offers_is_never_the_value_it_was_given()
    {
        var (accounts, log) = Configured(AuthFixtures.WithAccounts(new LocalAccount("demo", "Demo user", "pa$$word")));

        var suggested = HashMentionedIn(log.Lines);

        // Something is offered, and it is not the configured value: this one needed hashing, so the hash
        // is what the configuration should hold.
        Assert.NotNull(suggested);
        Assert.NotEqual("pa$$word", suggested);
        Assert.True(accounts.Match("demo", "pa$$word") is not null);
    }

    /// The hash this application announced for itself, out of its own startup warning. A test that needs the
    /// stored value takes it from there rather than hashing anything on its own.
    private static string? HashMentionedIn(List<string> lines)
    {
        var match = Regex.Match(string.Join(Environment.NewLine, lines), "\"Password\": \"([^\"]+)\"");

        return match.Success ? match.Groups[1].Value : null;
    }
}

/// A logger that keeps what was written, so a test can say what a startup announcement did and did not
/// put on the record.
sealed class RecordingLogger : ILogger<LocalAccounts>
{
    public readonly List<string> Lines = [];

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        Lines.Add($"{logLevel} {formatter(state, exception)}");
    }

    public IDisposable BeginScope<TState>(TState state)
        where TState : notnull
    {
        // Nothing here scopes a log line: the recorder only cares what was written, which is what <see
        // cref="Log"/> keeps. The scope is a handle a caller may dispose of, so one is handed back.
        return new Logged();
    }

    public bool IsEnabled(LogLevel logLevel) => true;
}

sealed class Logged : IDisposable
{
    public void Dispose() { }
}
