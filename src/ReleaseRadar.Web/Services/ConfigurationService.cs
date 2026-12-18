using Microsoft.Extensions.DependencyInjection;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Web.Services;

public class ConfigurationService : IConfigurationService
{
    private readonly IServiceScopeFactory _serviceScopeFactory;

    // The repositories are scoped (one Entity Framework context per scope), so every
    // operation opens its own.
    public ConfigurationService(IServiceScopeFactory serviceScopeFactory)
    {
        _serviceScopeFactory = serviceScopeFactory;
    }

    public async Task<List<ReleaseWatchConfiguration>> GetReleaseWatchesAsync(CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();

        return await scope.ServiceProvider
            .GetRequiredService<IReleaseWatchRepository>()
            .GetAllAsync(stoppingToken);
    }

    public async Task<ReleaseWatchConfiguration?> GetReleaseWatchAsync(Guid id, CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();

        return await scope.ServiceProvider
            .GetRequiredService<IReleaseWatchRepository>()
            .GetAsync(id, stoppingToken);
    }

    public async Task<ReleaseWatchConfiguration> CreateReleaseWatchAsync(
        ReleaseWatchConfiguration config,
        CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();

        return await scope.ServiceProvider
            .GetRequiredService<IReleaseWatchRepository>()
            .CreateAsync(config, stoppingToken);
    }

    public async Task<ReleaseWatchConfiguration?> UpdateReleaseWatchAsync(
        Guid id,
        ReleaseWatchConfiguration config,
        CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();

        var repository = scope.ServiceProvider.GetRequiredService<IReleaseWatchRepository>();

        // Update the tracked instance: it is the record the database already knows about.
        var existing = await repository.GetAsync(id, stoppingToken);
        if (existing == null)
        {
            return null;
        }

        existing.Name = config.Name;
        existing.Type = config.Type;
        existing.Parameters = config.Parameters;
        // The link to the inventory watch that created this one is deliberately not taken from the
        // request body: an edit is free to change what a watch looks for, but it cannot decide which
        // inventory watch is allowed to remove it, and a body has no way to ask for that.

        await repository.UpdateAsync(existing, stoppingToken);

        return existing;
    }

    public async Task<bool> DeleteReleaseWatchAsync(Guid id, CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();

        var repository = scope.ServiceProvider.GetRequiredService<IReleaseWatchRepository>();

        var existing = await repository.GetAsync(id, stoppingToken);
        if (existing == null)
        {
            return false;
        }

        // There is no FK relationship, so the recorded versions go with the watch.
        await repository.DeleteEventsAsync(id, stoppingToken);
        await repository.DeleteAsync(existing, stoppingToken);

        return true;
    }

    public async Task<List<InventoryWatchConfiguration>> GetInventoryWatchesAsync(CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();

        return await scope.ServiceProvider
            .GetRequiredService<IInventoryWatchRepository>()
            .GetAllAsync(stoppingToken);
    }

    public async Task<InventoryWatchConfiguration?> GetInventoryWatchAsync(Guid id, CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();

        return await scope.ServiceProvider
            .GetRequiredService<IInventoryWatchRepository>()
            .GetAsync(id, stoppingToken);
    }

    public async Task<InventoryWatchConfiguration> CreateInventoryWatchAsync(
        InventoryWatchConfiguration config,
        CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();

        return await scope.ServiceProvider
            .GetRequiredService<IInventoryWatchRepository>()
            .CreateAsync(config, stoppingToken);
    }

    public async Task<InventoryWatchConfiguration?> UpdateInventoryWatchAsync(
        Guid id,
        InventoryWatchConfiguration config,
        CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();

        var repository = scope.ServiceProvider.GetRequiredService<IInventoryWatchRepository>();

        var existing = await repository.GetAsync(id, stoppingToken);
        if (existing == null)
        {
            return null;
        }

        existing.Name = config.Name;
        existing.Type = config.Type;
        existing.Parameters = config.Parameters;

        await repository.UpdateAsync(existing, stoppingToken);

        return existing;
    }

    public async Task<bool> DeleteInventoryWatchAsync(Guid id, CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();

        var repository = scope.ServiceProvider.GetRequiredService<IInventoryWatchRepository>();

        var existing = await repository.GetAsync(id, stoppingToken);
        if (existing == null)
        {
            return false;
        }

        await repository.DeleteEventsAsync(id, stoppingToken);
        await repository.DeleteAsync(existing, stoppingToken);

        return true;
    }

    public async Task<List<string>> GetReleaseSourceTypesAsync(CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();

        return scope.ServiceProvider
            .GetServices<IReleaseSource>()
            .Select(s => s.Type)
            .OrderBy(type => type)
            .ToList();
    }

    public async Task<List<string>> GetInventorySourceTypesAsync(CancellationToken stoppingToken)
    {
        using IServiceScope scope = _serviceScopeFactory.CreateScope();

        return scope.ServiceProvider
            .GetServices<IInventorySource>()
            .Select(s => s.Type)
            .OrderBy(type => type)
            .ToList();
    }
}
