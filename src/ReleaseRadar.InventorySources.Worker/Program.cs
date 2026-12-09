using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using ReleaseRadar.InventorySources.Worker;
using ReleaseRadar.InventorySources.Worker.Services;

namespace ReleaseRadar.InventorySources.Worker;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);

        builder.Services.AddHostedService<InventoryWatchWorker>();
        builder.Services.AddHttpClient<IInventoryConfigurationService, InventoryConfigurationService>();
        builder.Services.AddSingleton<IInventoryConfigurationService, InventoryConfigurationService>();

        var host = builder.Build();
        host.Run();
    }
}