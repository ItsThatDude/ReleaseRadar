using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.ReleaseSources.Worker.Services;

public interface IReleaseConfigurationService
{
    Task<IEnumerable<ReleaseWatchConfiguration>> GetConfigurationsAsync(CancellationToken cancellationToken);
}