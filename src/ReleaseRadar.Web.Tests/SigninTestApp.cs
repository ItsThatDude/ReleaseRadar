using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;
using ReleaseRadar.InventorySources.Worker.Services;
using ReleaseRadar.ReleaseSources.Worker.Services;
using ReleaseRadar.Shared;
using ReleaseRadar.Web.Api.Endpoints;
using ReleaseRadar.Web.Services;
using ReleaseRadar.Web.Services.Auth;

namespace ReleaseRadar.Web.Tests;

/// The application's pipeline, mounted in memory: the same <see cref="SignInPipeline"/> calls Program.cs
/// makes, and the real API route groups. The watches and the recorded versions live in the shared in-memory
/// repositories, so no database is involved and what one endpoint stores the next one reads back.
///
/// Requests go through one <see cref="HttpClient"/> that stands in for a browser and never follows a
/// redirect on its own, since the redirect is usually the answer under test. Nothing carries cookies
/// automatically either: a test says which cookies the browser is carrying, which keeps "is this request
/// signed in?" a fact the test controls.
sealed class SigninTestApp : IDisposable
{
    private readonly TestServer server;
    private readonly HttpClient browser;

    public SigninTestApp(
        AuthSettings settings,
        List<ReleaseWatchConfiguration>? watches = null,
        List<InventoryWatchConfiguration>? inventories = null)
    {
        var watchRepository = new InMemoryReleaseWatchConfigurationRepository(watches ?? []);
        var inventoryRepository = new InMemoryInventoryWatchConfigurationRepository(inventories ?? []);

        // The host and the TestServer built from it are on the framework's deprecation list, which points at
        // building a service provider by hand. That would mean rebuilding the pipeline these tests exist to
        // exercise, so the deprecated pair stays: it still works, and the wiring it produces is the subject.
#pragma warning disable ASPDEPR004, ASPDEPR008
        var builder = new WebHostBuilder();

        builder.ConfigureServices(services =>
        {
            services.AddRouting();
            services.AddLogging();
            services.AddAntiforgery();

            services.AddSingleton<AuthSettings>(settings);
            services.AddSingleton<LocalAccounts>();
            SignInPipeline.ConfigureAuthentication(
                services.AddAuthentication(AuthSettings.SessionScheme),
                settings);

            // A source of the type the tests configure watches with, so a scan has something to answer
            // with and no network is touched.
            services.AddSingleton<IReleaseSource>(FakeReleaseSource.Instance);
            services.AddSingleton<IInventorySource>(FakeInventorySource.Instance);

            services.AddSingleton<InMemoryReleaseWatchConfigurationRepository>(watchRepository);
            services.AddSingleton<IReleaseWatchRepository>(watchRepository);
            services.AddSingleton<InMemoryInventoryWatchConfigurationRepository>(inventoryRepository);
            services.AddSingleton<IInventoryWatchRepository>(inventoryRepository);

            services.AddSingleton<ReleaseFeedService>();
            services.AddSingleton<InventoryVersionFeedService>();
            services.AddSingleton<ReleaseScanService>();
            services.AddSingleton<InventoryScanService>();
            services.AddSingleton<IConfigurationService, ConfigurationService>();
        });

        builder.Configure(app =>
        {
            app.UseRouting();
            SignInPipeline.UseSignIn(app);

            app.UseEndpoints(endpoints =>
            {
                SignInPipeline.MapSignInEndpoints(endpoints, settings);

                // Stands in for the Razor page behind /configurations. The page guard only ever looks at
                // the path, so what answers that path cannot change what the guard did.
                endpoints.MapGet(SignInGuard.ManagementRoute, () => TypedResults.Text("the watch forms"));

                var api = endpoints.MapGroup("/api");

                ReleaseApi.AddReleaseApi(api);
                InventoryApi.AddInventoryApi(api);
            });
        });

        server = new TestServer(builder);

        // Built now rather than at the first sign-in attempt, the way Program.cs builds it: a plain password
        // in the fixture is hashed while the application is coming together, which is what the startup
        // announcement this application makes assumes.
        server.Services.GetRequiredService<LocalAccounts>();
#pragma warning restore ASPDEPR004, ASPDEPR008

        var handler = server.CreateHandler();

        if (handler is HttpClientHandler navigation)
        {
            // A redirect and a problem document are the answers under test, so nothing may follow the one
            // away or swallow the other.
            navigation.AllowAutoRedirect = false;
        }

        browser = new HttpClient(handler);
        browser.BaseAddress = server.BaseAddress;
    }

    /// The store this application records its versions in. Mostly the tests get to the versions by scanning;
    /// a version whose watch is not there to answer a source type for is a state a scan cannot produce - it
    /// is what a watch taken out from under its versions leaves behind - so a test that needs one writes it.
    public InMemoryReleaseWatchConfigurationRepository ReleaseVersions =>
        server.Services.GetRequiredService<InMemoryReleaseWatchConfigurationRepository>();

    public void Dispose()
    {
        server.Dispose();
        browser.Dispose();
    }

    /// Where this application is, as far as the requests inside it are concerned. A provider's
    /// <c>redirect_uri</c> is spelled out from here.
    public string Root => server.BaseAddress.ToString().TrimEnd('/');

    /// Asks for a path the way a caller would, and says what the browser is carrying and what it sent
    /// along: a session cookie, or the <c>Origin</c> a browser puts on a form it is submitting.
    public Task<HttpResponseMessage> Ask(
        HttpMethod method,
        string path,
        string? body = null,
        string? contentType = null,
        string? cookies = null,
        Dictionary<string, string>? headers = null)
    {
        var request = new HttpRequestMessage(method, path);

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, contentType ?? "application/json");
        }

        if (cookies is not null)
        {
            request.Headers.Add("Cookie", cookies);
        }

        foreach (var (name, value) in headers ?? [])
        {
            request.Headers.Add(name, value);
        }

        return browser.SendAsync(request);
    }

    public Task<HttpResponseMessage> Get(string path, string? cookies = null)
    {
        return Ask(HttpMethod.Get, path, cookies: cookies);
    }

    public Task<HttpResponseMessage> PostJson(string path, string json, string? cookies = null)
    {
        return Ask(HttpMethod.Post, path, body: json, contentType: "application/json", cookies: cookies);
    }

    public Task<HttpResponseMessage> PutJson(string path, string json, string? cookies = null)
    {
        return Ask(HttpMethod.Put, path, body: json, contentType: "application/json", cookies: cookies);
    }

    public Task<HttpResponseMessage> Delete(string path, string? cookies = null)
    {
        return Ask(HttpMethod.Delete, path, cookies: cookies);
    }

    /// The way the sign-in form posts: a form body, not the JSON the watch endpoints take, and the
    /// <c>Origin</c> a browser puts on a form it is submitting. Antiforgery checks that header, and a request
    /// without it is a request from somewhere that is not this application's own page.
    public Task<HttpResponseMessage> PostForm(
        string path,
        string form,
        string? cookies = null,
        Dictionary<string, string>? headers = null)
    {
        var fromThePage = headers is null
            ? new Dictionary<string, string> { ["Origin"] = Root }
            : headers;

        return Ask(
            HttpMethod.Post,
            path,
            body: form,
            contentType: "application/x-www-form-urlencoded",
            cookies: cookies,
            headers: fromThePage);
    }

    /// Signs in with a password and hands back the session cookie that was set, which is what a test that
    /// starts from "a signed in browser" needs to say what that browser carries.
    public async Task<string> SessionCookieOfSignedInBrowser(string signIn, string password)
    {
        var answer = await PostForm(
            AuthSettings.PasswordPath,
            $"signIn={Uri.EscapeDataString(signIn)}&password={Uri.EscapeDataString(password)}");

        var session = SessionCookieIn(answer);

        Assert.NotNull(session);

        return session!;
    }

    /// The provider flow the way a browser follows it: the redirect out, then the callback coming back with
    /// whatever that redirect told it. The state cookie the redirect leaves behind goes along, since that is
    /// where this application keeps the state it expects back. Passing a state or a code of the test's own
    /// says what the browser is repeating, which is how the checks get broken on purpose.
    public async Task<(HttpResponseMessage, HttpResponseMessage)> ProviderFlow(
        string? state = null,
        string code = "code-from-the-browser")
    {
        var challenge = await Get(AuthSettings.ExternalPath);

        var callback = await Get(
            $"{AuthSettings.ExternalCallbackPath}?state={Uri.EscapeDataString(state ?? QueryIn(challenge, "state") ?? string.Empty)}"
            + $"&code={Uri.EscapeDataString(code)}",
            cookies: CookiesIn(challenge));

        return (challenge, callback);
    }

    /// Signs in through the provider and hands back the session cookie its callback set, for a test that
    /// wants to start from a browser that signed in that way.
    public async Task<string> SessionCookieOfBrowserSignedInThroughProvider()
    {
        var (_, callback) = await ProviderFlow();
        var session = SessionCookieIn(callback);

        Assert.NotNull(session);

        return session!;
    }

    /// The session cookie a response sets, if it sets one. A response that sets nothing is a browser that
    /// is still signed out.
    public static string? SessionCookieIn(HttpResponseMessage answer)
    {
        return CookiesSetBy(answer).FirstOrDefault(cookie => cookie.StartsWith($"{AuthSettings.SessionCookie}=", StringComparison.Ordinal));
    }

    /// Every cookie a chain of answers left in the jar, as one header to send back. The provider flow
    /// needs this: its callback is a second request, and the first one leaves a state cookie behind.
    public static string CookiesIn(params HttpResponseMessage[] answers)
    {
        return string.Join("; ", answers.SelectMany(answer => CookiesSetBy(answer)));
    }

    private static List<string> CookiesSetBy(HttpResponseMessage answer)
    {
        if (!answer.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return [];
        }

        // The attributes are kept, not just the name and value: whether the cookie was marked secure is
        // part of what is under test.
        return [.. values.Select(value => value.Split(';').First())];
    }

    public static bool SetsSessionCookie(HttpResponseMessage answer)
    {
        return SessionCookieIn(answer) is not null;
    }

    /// The full <c>Set-Cookie</c> lines, attributes and all. Whether a cookie was marked secure or http-only
    /// lives in the part after the value, which is where these tests look.
    public static string RawCookiesIn(HttpResponseMessage answer)
    {
        if (!answer.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return string.Empty;
        }

        return string.Join(Environment.NewLine, values);
    }

    public static string ContentTypeOf(HttpResponseMessage answer)
    {
        // The content type travels with the content: .NET keeps it off the response headers, where a
        // cookie or a location is, so this is where a test looks for it.
        if (!answer.Content.Headers.TryGetValues("Content-Type", out var values))
        {
            return string.Empty;
        }

        return values.First();
    }

    public static string LocationOf(HttpResponseMessage answer)
    {
        return answer.Headers.TryGetValues("Location", out var values) ? values.First() : string.Empty;
    }

    /// The <c>Link</c> header of an answer: the pages around the one being answered, spelled as addresses a
    /// client can ask again with. A page with nothing before or after it sends no such header at all.
    public static string LinkOf(HttpResponseMessage answer)
    {
        return answer.Headers.TryGetValues("Link", out var values) ? string.Join(", ", values) : string.Empty;
    }

    /// The query of a redirect, read by name. The provider's challenge carries a state and a code challenge
    /// the callback has to repeat, and neither is something a test should spell out of a URL by hand.
    public static string? QueryIn(HttpResponseMessage answer, string name)
    {
        var location = LocationOf(answer);
        var start = location.IndexOf('?');

        if (start < 0)
        {
            return null;
        }

        foreach (var pair in location.Substring(start + 1).Split('&'))
        {
            var key = pair.Split('=').First();

            if (key == name)
            {
                return Uri.UnescapeDataString(pair.Substring(key.Length + 1));
            }
        }

        return null;
    }

    /// The answer read as JSON, so a renamed field is a failing test rather than text that still matches.
    public static async Task<JsonNode?> JsonOfAsync(HttpResponseMessage answer)
    {
        return JsonNode.Parse(await answer.Content.ReadAsStringAsync());
    }

    /// A list of strings, which is what the source types answer with.
    public static async Task<List<string>> StringsOfAsync(HttpResponseMessage answer)
    {
        var values = new List<string>();

        if (await JsonOfAsync(answer) is not JsonArray array)
        {
            return values;
        }

        foreach (var entry in array)
        {
            if (entry is JsonValue)
            {
                values.Add(entry.GetValue<string>());
            }
        }

        return values;
    }

    /// The rows an answer carries. A paged feed endpoint answers with a page rather than a bare list - the
    /// same answer has to say where in the feed it sits, which a bare list cannot - so the rows live under
    /// `items`; an answer that is already a list is the one page holding all of them.
    public static async Task<JsonArray> RowsOfAsync(HttpResponseMessage answer)
    {
        var json = await JsonOfAsync(answer);

        if (json is JsonObject page && page["items"] is JsonArray rows)
        {
            return rows;
        }

        if (json is JsonArray list)
        {
            return list;
        }

        return new JsonArray();
    }

    /// A list - or a page of one - answers with the values of one field of each entry.
    public static async Task<List<string>> ValuesOfAsync(HttpResponseMessage answer, string field)
    {
        var values = new List<string>();

        foreach (var entry in await RowsOfAsync(answer))
        {
            if (entry is JsonObject item && item[field] is JsonValue value)
            {
                values.Add(value.GetValue<string>());
            }
        }

        return values;
    }

    /// One field of an answer that is a single object.
    public static async Task<string> FieldOfAsync(HttpResponseMessage answer, string field)
    {
        var json = await JsonOfAsync(answer);

        return json is JsonObject item && item[field] is JsonValue value ? value.GetValue<string>() : string.Empty;
    }

    public static async Task<string> BodyOfAsync(HttpResponseMessage answer)
    {
        return await answer.Content.ReadAsStringAsync();
    }

    /// A number out of a JSON answer, which is how a scan summary is read.
    public static int? Number(JsonNode? json, string field)
    {
        return json is JsonObject item && item[field] is JsonValue value ? value.GetValue<int>() : null;
    }

    /// A flag out of a JSON answer, which is how a page says whether the feed goes on past it.
    public static bool? Flag(JsonNode? json, string field)
    {
        return json is JsonObject item && item[field] is JsonValue value ? value.GetValue<bool>() : null;
    }
}
