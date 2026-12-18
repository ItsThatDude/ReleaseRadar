using ReleaseRadar.Core.Sources.Parameters;

namespace ReleaseRadar.Core.Sources.Inventory;

/// The parameters a `kubernetes` watch carries: where to find a cluster, which part of it to look in,
/// and what to do with the images it sees. A kubeconfig path is not required because a watch with none
/// reads the cluster it runs in, and a flag is a bool here while it travels as the text "true" in a
/// watch's parameters.
[SourceParameters(KubernetesInventorySource.TypeName)]
public sealed class KubernetesInventoryParameters
{
    public const string KubeconfigKey = "kubeconfig";
    public const string ContextKey = "context";
    public const string NamespaceKey = "namespace";
    public const string IncludePrereleaseKey = "includePrerelease";
    public const string CreateReleaseWatchesKey = "createReleaseWatches";
    public const string KeepReleaseWatchesKey = "keepReleaseWatches";

    /// The file to read a cluster connection from. Left empty to use the configuration of the cluster
    /// this application runs in, which is why it is not required.
    [SourceParameter(
        Key = KubeconfigKey,
        Required = false,
        Hint = "/etc/k8s/kubeconfig.yaml",
        Help = "Leave empty to use the cluster this application runs in.",
        Order = 1)]
    public string Kubeconfig { get; set; } = string.Empty;

    /// Which of that file's contexts to use. Empty takes the file's own choice.
    [SourceParameter(
        Key = ContextKey,
        Required = false,
        Help = "Leave empty for the kubeconfig's own default.",
        Order = 2)]
    public string Context { get; set; } = string.Empty;

    /// The namespace whose pods to look at. The default is the one Kubernetes itself calls "default";
    /// the source sends what the watch says, so the form filling in the default is what makes it visible.
    [SourceParameter(Key = NamespaceKey, Default = "default", Hint = "default", Order = 3)]
    public string Namespace { get; set; } = string.Empty;

    /// Whether pre-releases count as versions.
    [SourceParameter(
        Key = IncludePrereleaseKey,
        Kind = ParameterKind.Boolean,
        Required = false,
        Default = "false",
        Help = "A pre-release is a tag like 1.2.3-beta.1.",
        Order = 4)]
    public bool IncludePrerelease { get; set; }

    /// Whether every image this watch observes also becomes an `oci` release watch, so the release feed
    /// covers what the cluster runs. See `OciReleaseWatches`.
    [SourceParameter(
        Key = CreateReleaseWatchesKey,
        Kind = ParameterKind.Boolean,
        Required = false,
        Default = "false",
        Help = "Each image observed gets its own release watch.",
        Order = 5)]
    public bool CreateReleaseWatches { get; set; }

    /// Whether the release watches this watch created stay when the image they were made for is no longer
    /// observed. Left off, a watch created for an image that goes away goes with it; see `OciReleaseWatches`.
    [SourceParameter(
        Key = KeepReleaseWatchesKey,
        Kind = ParameterKind.Boolean,
        Required = false,
        Default = "false",
        Help = "Ticked keeps the release watch of an image the cluster stops running.",
        Order = 6)]
    public bool KeepReleaseWatches { get; set; }

    /// The values a watch carries, as this class reads them.
    public static KubernetesInventoryParameters ReadFrom(Dictionary<string, string> parameters)
    {
        return new KubernetesInventoryParameters
        {
            Kubeconfig = parameters.GetValueOrDefault(KubeconfigKey, string.Empty),
            Context = parameters.GetValueOrDefault(ContextKey, string.Empty),
            Namespace = parameters.GetValueOrDefault(NamespaceKey, string.Empty),
            IncludePrerelease = ParameterText.IsEnabled(parameters.GetValueOrDefault(IncludePrereleaseKey)),
            CreateReleaseWatches = ParameterText.IsEnabled(parameters.GetValueOrDefault(CreateReleaseWatchesKey)),
            KeepReleaseWatches = ParameterText.IsEnabled(parameters.GetValueOrDefault(KeepReleaseWatchesKey)),
        };
    }
}
