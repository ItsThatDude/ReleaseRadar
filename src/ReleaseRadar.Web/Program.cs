using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;
using ReleaseRadar.Data.EntityFramework;
using ReleaseRadar.InventorySources.Worker;
using ReleaseRadar.InventorySources.Worker.Services;
using ReleaseRadar.ReleaseSources.Worker;
using ReleaseRadar.ReleaseSources.Worker.Services;
using ReleaseRadar.Shared;
using ReleaseRadar.Web.Api.Endpoints;
using ReleaseRadar.Web.Components;
using ReleaseRadar.Web.Services;
using ReleaseRadar.Web.Services.Auth;
using System.Net;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddMvc();

// Serves /openapi.json describing the endpoints below.
builder.Services.AddOpenApi();

// Sign-in. One session cookie, minted either by the local accounts or by an external provider, and
// everything that needs a user looks only at that cookie. Auth.Accounts and Auth.External decide
// which of the two are offered.
var authSettings = AuthSettings.From(builder.Configuration);

builder.Services.AddSingleton<AuthSettings>(authSettings);
builder.Services.AddSingleton<LocalAccounts>();

var auth = builder.Services.AddAuthentication(AuthSettings.SessionScheme);

auth.AddCookie(AuthSettings.SessionScheme, options =>
{
    options.Cookie.Name = AuthSettings.SessionCookie;
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = authSettings.CookieSecure
        ? CookieSecurePolicy.Always
        : CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromMinutes(authSettings.SessionMinutes);
    options.SlidingExpiration = true;
});

ExternalSignin.Configure(auth, authSettings);

builder.Services.AddReleaseSources();
builder.Services.AddInventorySources();

// Repositories. The Entity Framework ones are scoped: one database context per request (and per
// manual scan), which keeps concurrent writes from sharing state.
builder.Services.AddScoped<ReleaseRadarDbContext>(services =>
{
    var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured");

    var options = new DbContextOptionsBuilder<ReleaseRadarDbContext>().UseNpgsql(connectionString).Options;

    return new ReleaseRadarDbContext(options);
});
builder.Services.AddScoped<IReleaseWatchRepository, ReleaseWatchConfigurationRepository>();
builder.Services.AddScoped<IInventoryWatchRepository, InventoryWatchConfigurationRepository>();

// Reads that turn the stored events into what the API and the pages display.
builder.Services.AddSingleton<ReleaseFeedService>();
builder.Services.AddSingleton<InventoryVersionFeedService>();

// One implementation of "check every watch now", shared by the periodic worker and the scan
// endpoints.
builder.Services.AddSingleton<ReleaseScanService>();
builder.Services.AddSingleton<InventoryScanService>();

// Watch configuration CRUD used by the API endpoints and the pages.
builder.Services.AddSingleton<IConfigurationService, ConfigurationService>();

// The background services (they are started when the web app runs)
builder.Services.AddHostedService<ReleaseWatchWorker>();
builder.Services.AddHostedService<InventoryWatchWorker>();

var app = builder.Build();

// What was picked up from the configuration, so a deployment whose sign-in page looks closed says
// why, and a plain password in a configuration file is announced with the hash to use instead.
if (authSettings.HasLocalAccounts)
{
    app.Logger.LogInformation("Sign-in: {Count} account(s) with a password", authSettings.Accounts.Count);
}

if (authSettings.HasExternalProvider)
{
    app.Logger.LogInformation("Sign-in: external provider {DisplayName}", authSettings.External.DisplayName);
}

if (!authSettings.HasAnyProvider)
{
    app.Logger.LogWarning("""
        No sign-in method is configured: neither Auth.Accounts nor Auth.External is set, so the watch
        forms stay closed and only reading the recorded versions works.
        """);
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found");
app.UseHttpsRedirection();

// Turns the session cookie into a user, and answers the external provider's callback.
app.UseAuthentication();

// The watch forms are the only pages that need a signed-in browser: an unsigned browser that asks
// for one is sent to the sign-in page. The recorded versions, the feeds and the read endpoints stay
// open.
app.Use(SignInGuard.RequireSignIn);

app.UseAntiforgery();

app.MapStaticAssets();

// The sign-in form posts here, /signin/signout drops the session again, and the provider pair only
// exists when a provider is configured.
//
// The password endpoint skips antiforgery validation: the form on /signin is plain HTML and carries no
// token, and all a successful post does is mint a session for the browser that posted the credentials,
// so a cross-site version of that form could only ask for a sign-in with credentials the attacker already
// has. The endpoints that change a watch keep their antiforgery validation.
app.MapPost(AuthSettings.PasswordPath, SignInEndpoints.SignInPassword).DisableAntiforgery();
app.MapGet(AuthSettings.SignOutPath, SignInEndpoints.SignOut);

if (authSettings.HasExternalProvider)
{
    // /signin/external starts the provider flow, and its callback finishes it. The callback path is the
    // URL to register with the provider, along with the client id and secret.
    app.MapGet(AuthSettings.ExternalPath, SignInEndpoints.ExternalFlow);
    app.MapGet(AuthSettings.ExternalCallbackPath, SignInEndpoints.ExternalCallback);
}

var api = app.MapGroup("/api");

ReleaseApi.AddReleaseApi(api);
InventoryApi.AddInventoryApi(api);

app.MapOpenApi();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
