using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ReleaseRadar.Core.Sources.Inventory;
using System.Text.Json;

namespace ReleaseRadar.InventorySources.Worker.Services;

public class InventoryConfigurationService : IInventoryConfigurationService
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<InventoryConfigurationService> _logger;

    public InventoryConfigurationService(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<InventoryConfigurationService> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<IEnumerable<InventoryWatchConfiguration>> GetConfigurationsAsync(CancellationToken cancellationToken)
    {
        var webApiUrl = _configuration.GetValue<string>("ReleaseRadar:WebApiUrl");

        if (string.IsNullOrEmpty(webApiUrl))
        {
            _logger.LogInformation("No ReleaseRadar:WebApiUrl configured, so there are no watches to load");
            return [];
        }

        try
        {
            var response = await _httpClient.GetAsync("api/sources/inventory", cancellationToken);
            response.EnsureSuccessStatusCode();

            var content = await response.Content.ReadAsStringAsync(cancellationToken);

            return JsonSerializer.Deserialize<List<InventoryWatchConfiguration>>(content, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? [];
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Error fetching watch configurations from {WebApiUrl}: {Message}", webApiUrl, ex.Message);
            return [];
        }
    }
}
