using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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

// The session scheme and, when one is configured, the external provider that can mint its cookie.
SignInPipeline.ConfigureAuthentication(builder.Services.AddAuthentication(AuthSettings.SessionScheme), authSettings);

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
    // Read the accounts and hash what they were given here, at startup: the hint about replacing a plain
    // password with its hash is worth making before anyone has tried to sign in with the configured value.
    app.Services.GetRequiredService<LocalAccounts>();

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

// Turns the session cookie into a user, sends an unsigned browser that asks for a watch form to the
// sign-in page, and puts antiforgery in front of the handlers. The recorded versions, the feeds and the
// read endpoints stay open. The order is the pipeline's own, see SignInPipeline.UseSignIn.
SignInPipeline.UseSignIn(app);

app.MapStaticAssets();

// The sign-in form posts to /signin/password, /signin/signout drops the session again, and the provider
// pair only exists when a provider is configured.
SignInPipeline.MapSignInEndpoints(app, authSettings);

var api = app.MapGroup("/api");

ReleaseApi.AddReleaseApi(api);
InventoryApi.AddInventoryApi(api);

app.MapOpenApi();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
