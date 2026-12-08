using System.Reflection;
using ReleaseRadar.Core.Sources;
using ReleaseRadar.Worker;

var builder = Host.CreateApplicationBuilder(args);

var assembly = Assembly.GetAssembly(typeof(IWatchSource));

if (assembly != null) {
    var types = assembly.GetTypes().Where(t => typeof(IWatchSource).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract);

    foreach (var type in types)
    {
        builder.Services.AddSingleton(typeof(IWatchSource), type);

        if (typeof(HttpWatchSource).IsAssignableFrom(type)) {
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

builder.Services.AddScoped<IWatchRepository, InMemoryWatchConfigurationRepository>((_) =>
{
    return new InMemoryWatchConfigurationRepository(new List<WatchConfiguration>([
        // new WatchConfiguration {
        //     Type = "github",
        //     Name = "dotnet-runtime",
        //     Parameters = new Dictionary<string, string>(new List<KeyValuePair<string, string>>([
        //         new KeyValuePair<string, string>("owner", "dotnet"),
        //         new KeyValuePair<string, string>("repo", "runtime"),
        //         new KeyValuePair<string, string>("version", "9.*.*"),
        //         new KeyValuePair<string, string>("includePrerelease", "false")
        //     ]))
        // },
        new WatchConfiguration {
            Type = "oci",
            Name = "nginx",
            Parameters = new Dictionary<string, string>(new List<KeyValuePair<string, string>>([
                new KeyValuePair<string, string>("registry", "registry-1.docker.io"),
                new KeyValuePair<string, string>("image", "library/nginx"),
                new KeyValuePair<string, string>("version", "*.*"),
                new KeyValuePair<string, string>("includePrerelease", "false")
            ]))
        },
        new WatchConfiguration {
            Type = "kubernetes",
            Name = "k8s-cluster-images",
            Parameters = new Dictionary<string, string>(new List<KeyValuePair<string, string>>([
                new KeyValuePair<string, string>("namespace", "default"),
                new KeyValuePair<string, string>("includePrerelease", "false")
            ]))
        }
    ]));
});

builder.Services.AddHostedService<WatchWorker>();

var host = builder.Build();
host.Run();