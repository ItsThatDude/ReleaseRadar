using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ReleaseRadar.ReleaseSources.Worker.Services;

namespace ReleaseRadar.ReleaseSources.Worker;

public class ReleaseWatchWorker : BackgroundService
{
    private readonly ReleaseScanService _scanService;
    private readonly ILogger<ReleaseWatchWorker> _logger;
    private readonly TimeSpan _interval;

    public ReleaseWatchWorker(
        ReleaseScanService scanService,
        ILogger<ReleaseWatchWorker> logger,
        IConfiguration configuration)
    {
        _scanService = scanService;
        _logger = logger;
        _interval = TimeSpan.FromMinutes(ReadIntervalMinutes(configuration));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Starting Release Watcher every {Interval}...", _interval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _scanService.ScanAllAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // A failed cycle must not take the worker down.
                _logger.LogError("Release scan failed: {Message}", ex.Message);
            }

            try
            {
                await Task.Delay(_interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private static int ReadIntervalMinutes(IConfiguration configuration)
    {
        var minutes = configuration.GetValue<int?>("ReleaseRadar:ScanIntervalMinutes");

        return minutes is null || minutes <= 0 ? 5 : minutes.Value;
    }
}
