using Microsoft.Extensions.DependencyInjection;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Releases;
using System.Reflection;

namespace ReleaseRadar.Shared;

/// Registers every <see cref="IReleaseSource"/> / <see cref="IInventorySource"/> implementation
/// found in the loaded assemblies. This is what makes the plugin style architecture work: a new
/// source only has to implement the interface, and both the web app and the workers pick it up.
public static class SourceRegistration
{
    public static void AddReleaseSources(this IServiceCollection services)
    {
        foreach (var type in ImplementationsOf(typeof(IReleaseSource)))
        {
            services.AddSingleton(typeof(IReleaseSource), type);

            if (typeof(HttpReleaseSource).IsAssignableFrom(type))
            {
                // The sources ask for a client named after themselves, so the shared
                // user agent has to be configured under that same name.
                services.AddHttpClient(type.Name, (c) =>
                {
                    c.DefaultRequestHeaders.Add("User-Agent", "ReleaseRadar");
                });
            }
        }
    }

    public static void AddInventorySources(this IServiceCollection services)
    {
        foreach (var type in ImplementationsOf(typeof(IInventorySource)))
        {
            services.AddSingleton(typeof(IInventorySource), type);
        }
    }

    // The implementations live in ReleaseRadar.Core rather than the entry assembly, so searching the entry
    // assembly alone would register nothing.
    private static List<Type> ImplementationsOf(Type @interface)
    {
        var implementations = new List<Type>();

        foreach (var type in AllLoadedTypes())
        {
            if (@interface.IsAssignableFrom(type) && !type.IsInterface && !type.IsAbstract)
            {
                implementations.Add(type);
            }
        }

        return implementations;
    }

    // Every type of every loaded assembly, which is also what <see cref="SourceParameterSchema"/> reads
    // through: a type of an assembly that cannot be read contributes nothing instead of spoiling the search.
    internal static IEnumerable<Type> AllLoadedTypes()
    {
        return AppDomain.CurrentDomain
            .GetAssemblies()
            .Select(assembly => LoadedTypes(assembly))
            .SelectMany(type => type);
    }

    private static Type[] LoadedTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return [.. exception.Types.Where(t => t is not null).Select(t => t!)];
        }
    }
}
