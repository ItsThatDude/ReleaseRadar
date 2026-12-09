using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using ReleaseRadar.ReleaseSources.Worker;
using ReleaseRadar.ReleaseSources.Worker.Services;

namespace ReleaseRadar.ReleaseSources.Worker;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);

        builder.Services.AddHostedService<ReleaseWatchWorker>();
        builder.Services.AddHttpClient<IReleaseConfigurationService, ReleaseConfigurationService>();
        builder.Services.AddSingleton<IReleaseConfigurationService, ReleaseConfigurationService>();

        var host = builder.Build();
        host.Run();
    }
}