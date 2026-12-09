using Microsoft.Extensions.Configuration;
using ReleaseRadar.Core.Sources.Releases;
using System.Text.Json;

namespace ReleaseRadar.ReleaseSources.Worker.Services;

public class ReleaseConfigurationService : IReleaseConfigurationService
{
    private readonly HttpClient _httpClient;
    private readonly string? _webApiUrl;
    private readonly bool _useDatabaseDirectly;

    public ReleaseConfigurationService(HttpClient httpClient, IConfiguration configuration)
    {
        _httpClient = httpClient;
        // Check if we should use web API or database directly
        _webApiUrl = configuration["ReleaseRadar:WebApiUrl"];
        _useDatabaseDirectly = string.IsNullOrEmpty(_webApiUrl);
    }

    public async Task<IEnumerable<ReleaseWatchConfiguration>> GetConfigurationsAsync(CancellationToken cancellationToken)
    {
        if (_useDatabaseDirectly)
        {
            // In integrated mode, we'd access the database directly
            // For now, just return an empty list since we can't access the database directly
            return await Task.FromResult<IEnumerable<ReleaseWatchConfiguration>>(new List<ReleaseWatchConfiguration>());
        }
        else
        {
            // In standalone mode, fetch from web API
            try
            {
                var response = await _httpClient.GetAsync($"{_webApiUrl}/api/ReleaseWatchConfigurations/releases", cancellationToken);
                response.EnsureSuccessStatusCode();
                
                var content = await response.Content.ReadAsStringAsync(cancellationToken);
                var configurations = JsonSerializer.Deserialize<IEnumerable<ReleaseWatchConfiguration>>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                
                return configurations ?? new List<ReleaseWatchConfiguration>();
            }
            catch (Exception ex)
            {
                // Log error and return empty list or throw
                Console.WriteLine($"Error fetching configurations from web API: {ex.Message}");
                return await Task.FromResult<IEnumerable<ReleaseWatchConfiguration>>(new List<ReleaseWatchConfiguration>());
            }
        }
    }
}