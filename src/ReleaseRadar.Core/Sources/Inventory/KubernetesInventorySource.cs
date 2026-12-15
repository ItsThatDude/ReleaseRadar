using k8s;
using k8s.Models;

namespace ReleaseRadar.Core.Sources.Inventory;

public class KubernetesInventorySource : IInventorySource
{
    public string Type => "kubernetes";

    public KubernetesInventorySource()
    {
    }

    public async Task<IReadOnlyList<InventoryVersion>> GetInventoryAsync(InventoryWatchConfiguration config, CancellationToken token)
    {
        // Get configuration parameters
        var kubeconfigPath = config.Parameters.GetValueOrDefault("kubeconfig", "");
        var context = config.Parameters.GetValueOrDefault("context", "");
        var namespaceName = config.Parameters.GetValueOrDefault("namespace", "");
        var includePrerelease = config.Parameters.GetValueOrDefault("includePrerelease", "false");

        // Get image information from the cluster
        var imageList = new List<string>();
        
        try
        {
            // Initialize Kubernetes client
            var client = await GetKubernetesClient(kubeconfigPath, context);
            
            // Get pods in the specified namespace
            var pods = await client.ListNamespacedPodAsync(namespaceName, cancellationToken: token);
            
            // Extract image names from pods
            foreach (var pod in pods.Items)
            {
                foreach (var container in pod.Spec.Containers)
                {
                    if (!string.IsNullOrEmpty(container.Image))
                    {
                        imageList.Add(container.Image);
                    }
                }
                
                // Also check init containers
                if (pod.Spec.InitContainers != null)
                {
                    foreach (var container in pod.Spec.InitContainers)
                    {
                        if (!string.IsNullOrEmpty(container.Image))
                        {
                            imageList.Add(container.Image);
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // Log error or handle appropriately
            // For now, return empty list if there's an error
            Console.WriteLine($"Error accessing Kubernetes cluster: {ex.Message}");
            return [];
        }

        // Convert images to release events (inventory items)
        var versions = new List<InventoryVersion>();
        
        foreach (var image in imageList.Distinct())
        {
            var (name, version) = SplitImageReference(image);

            versions.Add(new InventoryVersion
            {
                Name = name,
                Version = version,
                SourceId = config.Id
            });
        }

        return versions;
    }

    // A reference may have no tag ("nginx"), and the registry part may carry a port
    // ("registry:5000/redis:7"), so only a tag after the last separator counts. Untagged
    // images are what the registry calls "latest".
    private static (string Name, string Version) SplitImageReference(string image)
    {
        var tag = image.LastIndexOf(':');

        if (tag < 0 || tag < image.LastIndexOf('/'))
        {
            return (image, "latest");
        }

        return (image[..tag], image[(tag + 1)..]);
    }

    private async Task<k8s.Kubernetes> GetKubernetesClient(string kubeconfigPath, string context)
    {
        // If kubeconfig is not specified, use default in-cluster config
        if (string.IsNullOrEmpty(kubeconfigPath))
        {
            var config = KubernetesClientConfiguration.InClusterConfig();
            return new k8s.Kubernetes(config);
        }
        else
        {
            // Use specified kubeconfig file
            var config = KubernetesClientConfiguration.BuildConfigFromConfigFile(kubeconfigPath, context);
            return new k8s.Kubernetes(config);
        }
    }
}