using k8s;
using k8s.Models;

namespace ReleaseRadar.Core.Sources.Inventory;

public class KubernetesInventorySource : IInventorySource
{
    // The type name a watch uses to pick this source. Its parameters are declared in
    // KubernetesInventoryParameters, which is marked with this name, so the form and the scan read the
    // same keys.
    public const string TypeName = "kubernetes";

    public string Type => TypeName;

    public KubernetesInventorySource()
    {
    }

    public async Task<IReadOnlyList<InventoryVersion>> GetInventoryAsync(
        InventoryWatchConfiguration config,
        CancellationToken token)
    {
        var parameters = KubernetesInventoryParameters.ReadFrom(config.Parameters);

        // What to ask the cluster for: one request per namespace the watch names, or one request for
        // every namespace in it when the box was left empty. Several namespaces are several requests, and
        // one of them failing stops the whole read rather than answering with the namespaces that did
        // work: a half inventory would read as the images of the rest having stopped running, which for a
        // watch that creates a release watch per image it observes means throwing away watches for images
        // that are still running. A failure travels out of here for the same reason - the scan treats a
        // source that could not answer as a watch to skip, and an empty answer as a cluster with nothing
        // running in it.
        var client = CreateClient(parameters.Kubeconfig, parameters.Context);
        var pods = new List<V1Pod>();

        if (parameters.Namespaces.Count == 0)
        {
            pods.AddRange((await client.ListPodForAllNamespacesAsync(cancellationToken: token)).Items);
        }
        else
        {
            foreach (var nameSpace in parameters.Namespaces)
            {
                pods.AddRange((await client.ListNamespacedPodAsync(nameSpace, cancellationToken: token)).Items);
            }
        }

        // The images those pods run, and one entry per image however many pods or namespaces run it: what
        // this watch observes is an image and the version it is on, not the namespace it sits in.
        var versions = new List<InventoryVersion>();

        foreach (var image in pods.SelectMany(pod => ImagesOf(pod)).Distinct())
        {
            var (name, version) = SplitImageReference(image);

            versions.Add(new InventoryVersion
            {
                Name = name,
                Version = version,
                SourceId = config.Id,
            });
        }

        return versions;
    }

    // The images a pod runs: the containers it starts with and the ones that run before it, and nothing
    // where a container carries no image to speak of.
    private static List<string> ImagesOf(V1Pod pod)
    {
        var images = new List<string>();

        foreach (var container in pod.Spec.Containers)
        {
            if (!string.IsNullOrEmpty(container.Image))
            {
                images.Add(container.Image);
            }
        }

        if (pod.Spec.InitContainers != null)
        {
            foreach (var container in pod.Spec.InitContainers)
            {
                if (!string.IsNullOrEmpty(container.Image))
                {
                    images.Add(container.Image);
                }
            }
        }

        return images;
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

    // A kubeconfig path is what a watch that runs somewhere other than the cluster supplies; with none,
    // this application reads the cluster it runs in, the same answer the parameter's help gives.
    private static Kubernetes CreateClient(string kubeconfigPath, string context)
    {
        var configuration = string.IsNullOrEmpty(kubeconfigPath)
            ? KubernetesClientConfiguration.InClusterConfig()
            : KubernetesClientConfiguration.BuildConfigFromConfigFile(kubeconfigPath, context);

        return new Kubernetes(configuration);
    }
}
