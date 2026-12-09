using Microsoft.Extensions.Configuration;
using ReleaseRadar.Core.Sources.Inventory;
using System.Text.Json;

namespace ReleaseRadar.InventorySources.Worker.Services;

public class InventoryConfigurationService : IInventoryConfigurationService
{
    private readonly HttpClient _httpClient;
    private readonly string? _webApiUrl;
    private readonly bool _useDatabaseDirectly;

    public InventoryConfigurationService(HttpClient httpClient, IConfiguration configuration)
    {
        _httpClient = httpClient;
        // Check if we should use web API or database directly
        _webApiUrl = configuration["ReleaseRadar:WebApiUrl"];
        _useDatabaseDirectly = string.IsNullOrEmpty(_webApiUrl);
    }

    public async Task<IEnumerable<InventoryWatchConfiguration>> GetConfigurationsAsync(CancellationToken cancellationToken)
    {
        if (_useDatabaseDirectly)
        {
            // In integrated mode, we'd access the database directly
            // For now, just return an empty list since we can't access the database directly
            return await Task.FromResult<IEnumerable<InventoryWatchConfiguration>>(new List<InventoryWatchConfiguration>());
        }
        else
        {
            // In standalone mode, fetch from web API
            try
            {
                var response = await _httpClient.GetAsync($"{_webApiUrl}/api/ReleaseWatchConfigurations/inventory", cancellationToken);
                response.EnsureSuccessStatusCode();
                
                var content = await response.Content.ReadAsStringAsync(cancellationToken);
                var configurations = JsonSerializer.Deserialize<IEnumerable<InventoryWatchConfiguration>>(content, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                
                return configurations ?? new List<InventoryWatchConfiguration>();
            }
            catch (Exception ex)
            {
                // Log error and return empty list or throw
                Console.WriteLine($"Error fetching configurations from web API: {ex.Message}");
                return await Task.FromResult<IEnumerable<InventoryWatchConfiguration>>(new List<InventoryWatchConfiguration>());
            }
        }
    }
}