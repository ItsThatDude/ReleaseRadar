using Microsoft.Extensions.DependencyInjection;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Shared.Tests;

public class SourceRegistrationTests
{
    // The implementations live in ReleaseRadar.Core while the registration helper is
    // shared by the web app and the workers, so a lookup limited to the entry assembly
    // silently registers nothing.
    [Fact]
    public void AddReleaseSources_registers_every_release_source()
    {
        var services = new ServiceCollection();

        services.AddReleaseSources();

        using var provider = services.BuildServiceProvider();
        var types = provider.GetServices<IReleaseSource>().Select(source => source.Type);

        Assert.Contains("github", types);
        Assert.Contains("oci", types);
    }

    [Fact]
    public void AddInventorySources_registers_every_inventory_source()
    {
        var services = new ServiceCollection();

        services.AddInventorySources();

        using var provider = services.BuildServiceProvider();
        var types = provider.GetServices<IInventorySource>().Select(source => source.Type);

        Assert.Contains("kubernetes", types);
    }
}
