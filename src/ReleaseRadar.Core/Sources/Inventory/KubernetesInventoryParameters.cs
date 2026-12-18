using ReleaseRadar.Core.Sources.Parameters;

namespace ReleaseRadar.Core.Sources.Inventory;

/// The parameters a `kubernetes` watch carries: where to find a cluster, which parts of it to look in,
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

    /// The namespaces whose pods to look at. A watch's parameters are a dictionary of strings, so one box
    /// carries them: the names separated by commas, and the source asks for each of them in turn. A box
    /// left empty asks for every namespace in the cluster, which is what makes it not required, and the
    /// key stays the singular `namespace` a watch has always kept its answer under. Being a list of strings
    /// is also what tells the form to draw the value as one badge per name, each removable on its own.
    [SourceParameter(
        Key = NamespaceKey,
        Required = false,
        Default = "default",
        Hint = "production, staging",
        Help = "Type the names separated by commas; each one becomes a badge to remove. Leave empty to watch every namespace in the cluster.",
        Order = 3)]
    public List<string> Namespaces { get; set; } = [];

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

    /// The values a watch carries, as this class reads them. The namespaces come back as a list because that
    /// is what the source asks for - one read per name, or the whole cluster when the list is empty - while
    /// the watch keeps them as the one value <see cref="ParameterValues"/> splits.
    public static KubernetesInventoryParameters ReadFrom(Dictionary<string, string> parameters)
    {
        return new KubernetesInventoryParameters
        {
            Kubeconfig = parameters.GetValueOrDefault(KubeconfigKey, string.Empty),
            Context = parameters.GetValueOrDefault(ContextKey, string.Empty),
            Namespaces = ParameterValues.Parse(parameters.GetValueOrDefault(NamespaceKey)),
            IncludePrerelease = ParameterText.IsEnabled(parameters.GetValueOrDefault(IncludePrereleaseKey)),
            CreateReleaseWatches = ParameterText.IsEnabled(parameters.GetValueOrDefault(CreateReleaseWatchesKey)),
            KeepReleaseWatches = ParameterText.IsEnabled(parameters.GetValueOrDefault(KeepReleaseWatchesKey)),
        };
    }
}
