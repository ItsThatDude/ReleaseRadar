using ReleaseRadar.Web.Components;
using ReleaseRadar.Core.Sources.Watch;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;
using ReleaseRadar.Shared;
using System.Reflection;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddMvc();

// Add background services for release sources if running in web context
var assembly = Assembly.GetAssembly(typeof(IReleaseSource));

if (assembly != null)
{
    // Register release sources
    var releaseTypes = assembly.GetTypes().Where(t => typeof(IReleaseSource).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract);
    foreach (var type in releaseTypes)
    {
        builder.Services.AddSingleton(typeof(IReleaseSource), type);
        
        if (typeof(HttpReleaseSource).IsAssignableFrom(type)) {
            builder.Services.AddHttpClient(type.Name, (c) =>
            {
                c.DefaultRequestHeaders.Add("User-Agent", "ReleaseRadar");
            });
        }
    }
    
    // Register inventory sources
    var inventoryTypes = assembly.GetTypes().Where(t => typeof(IInventorySource).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract);
    foreach (var type in inventoryTypes)
    {
        builder.Services.AddSingleton(typeof(IInventorySource), type);
    }
}

// Register the repository for both worker services
builder.Services.AddScoped<IReleaseWatchRepository, InMemoryReleaseWatchConfigurationRepository>((_) =>
{
    return new InMemoryReleaseWatchConfigurationRepository(new List<ReleaseWatchConfiguration>([
        new ReleaseWatchConfiguration {
            Type = "oci",
            Name = "nginx",
            Parameters = new Dictionary<string, string>(new List<KeyValuePair<string, string>>([
                new KeyValuePair<string, string>("registry", "registry-1.docker.io"),
                new KeyValuePair<string, string>("image", "library/nginx"),
                new KeyValuePair<string, string>("version", "*.*"),
                new KeyValuePair<string, string>("includePrerelease", "false")
            ]))
        },
        new ReleaseWatchConfiguration {
            Type = "kubernetes",
            Name = "k8s-cluster-images",
            Parameters = new Dictionary<string, string>(new List<KeyValuePair<string, string>>([
                new KeyValuePair<string, string>("namespace", "default"),
                new KeyValuePair<string, string>("includePrerelease", "false")
            ]))
        }
    ]));
});

// Add the background services (they will be automatically started when the web app runs)
builder.Services.AddHostedService<ReleaseRadar.ReleaseSources.Worker.ReleaseWatchWorker>();
builder.Services.AddHostedService<ReleaseRadar.InventorySources.Worker.InventoryWatchWorker>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found");
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();