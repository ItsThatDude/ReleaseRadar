using ReleaseRadar.Core.Sources.Releases;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Shared;

namespace ReleaseRadar.Web.Components;

/// Which fields each source type asks for, and how they are labelled in the forms. The
/// pages all need the same table, so it lives here instead of in a per-page switch.
public static class SourceParameters
{
    public static Dictionary<string, string> ForReleaseSource(string type)
    {
        return type.ToLowerInvariant() switch
        {
            "http" => new Dictionary<string, string>
            {
                ["url"] = "URL",
                ["version"] = "Version",
                ["includePrerelease"] = "Include Pre-releases",
            },
            "github" => new Dictionary<string, string>
            {
                ["owner"] = "Owner",
                ["repo"] = "Repository",
                ["version"] = "Version",
                ["includePrerelease"] = "Include Pre-releases",
            },
            "oci" => new Dictionary<string, string>
            {
                ["registry"] = "Registry",
                ["image"] = "Image",
                ["version"] = "Version",
                ["includePrerelease"] = "Include Pre-releases",
            },
            _ => new Dictionary<string, string>(),
        };
    }

    public static Dictionary<string, string> ForInventorySource(string type)
    {
        return type.ToLowerInvariant() switch
        {
            "kubernetes" => new Dictionary<string, string>
            {
                ["namespace"] = "Namespace",
                ["kubeconfig"] = "Kubeconfig",
                ["context"] = "Context",
                ["includePrerelease"] = "Include Pre-releases",
                // Every observed image becomes an oci release watch. The name of the parameter is
                // the scan's own constant, so the form cannot drift away from what it reads.
                [OciReleaseWatches.CreateParameter] = "Create Release Watches",
            },
            _ => new Dictionary<string, string>(),
        };
    }
}
