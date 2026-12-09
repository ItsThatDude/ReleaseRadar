using System.Reflection;
using ReleaseRadar.Core.Sources.Watch;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;
using ReleaseRadar.Worker;

var builder = Host.CreateApplicationBuilder(args);

var assembly = Assembly.GetAssembly(typeof(IReleaseSource));

if (assembly != null) {
    var types = assembly.GetTypes().Where(t => typeof(IReleaseSource).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract);

    foreach (var type in types)
    {
        builder.Services.AddSingleton(typeof(IReleaseSource), type);

        if (typeof(HttpReleaseSource).IsAssignableFrom(type)) {
            builder.Services.AddHttpClient(type.Name, (c) =>
            {
                c.DefaultRequestHeaders.Add("User-Agent", "ReleaseRadar");
            });
        }
    }
}

// Register inventory sources
var inventoryTypes = assembly?.GetTypes().Where(t => typeof(IInventorySource).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract);
if (inventoryTypes != null)
{
    foreach (var type in inventoryTypes)
    {
        builder.Services.AddSingleton(typeof(IInventorySource), type);
    }
}

builder.Services.AddScoped<IReleaseWatchRepository, InMemoryReleaseWatchConfigurationRepository>((_) =>
{
    return new InMemoryReleaseWatchConfigurationRepository(new List<ReleaseWatchConfiguration>([
        // new ReleaseWatchConfiguration {
        //     Type = "github",
        //     Name = "dotnet-runtime",
        //     Parameters = new Dictionary<string, string>(new List<KeyValuePair<string, string>>([
        //         new KeyValuePair<string, string>("owner", "dotnet"),
        //         new KeyValuePair<string, string>("repo", "runtime"),
        //         new KeyValuePair<string, string>("version", "9.*.*"),
        //         new KeyValuePair<string, string>("includePrerelease", "false")
        //     ]))
        // },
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

builder.Services.AddHostedService<ReleaseWatchWorker>();

var host = builder.Build();
host.Run();