using Microsoft.Extensions.DependencyInjection;
using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Parameters;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Shared.Tests;

public class SourceParameterSchemaTests
{
    [Fact]
    public void ForType_answers_in_the_order_the_parameters_are_declared()
    {
        var parameters = SourceParameterSchema.ForType("github");

        Assert.Equal(
            new[] { "owner", "repo", "version", "includePrerelease" },
            parameters.Select(parameter => parameter.Key).ToArray());

        // The form spells out what a watch calls short, and only owner and repo are required: an empty
        // range means "accept every version", which is a watch someone may want.
        Assert.Equal("Owner", parameters[0].Label);
        Assert.Equal("Repository", parameters[1].Label);
        Assert.True(parameters[0].Required);
        Assert.True(parameters[1].Required);
        Assert.False(parameters[2].Required);
        Assert.Equal("9.*.*", parameters[2].Hint);
        Assert.False(parameters[3].Required);
    }

    [Fact]
    public void ForType_says_which_control_each_value_deserves()
    {
        var oci = SourceParameterSchema.ForType("oci");

        Assert.Equal(
            new[] { "registry", "image", "version", "includePrerelease", "dateVersions" },
            oci.Select(parameter => parameter.Key).ToArray());

        Assert.Equal(
            new[] { ParameterKind.Url, ParameterKind.Text, ParameterKind.Text, ParameterKind.Boolean, ParameterKind.Boolean },
            oci.Select(parameter => parameter.Kind).ToArray());

        // A flag starts off answered "false" rather than left blank, so the box reads as unticked instead
        // of waiting for something to type in.
        Assert.Equal("false", Described(oci, OciReleaseParameters.IncludePrereleaseKey).Default);

        // Dating a version costs a registry a manifest per version, so the field a form draws for it starts
        // unticked: a watch someone made is asked for its tag list and nothing else until the box is ticked.
        var dating = Described(oci, OciReleaseParameters.DateVersionsKey);

        Assert.Equal("Date versions", dating.Label);
        Assert.False(dating.Required);
        Assert.Equal("false", dating.Default);
        Assert.NotEmpty(dating.Help);

        var kubernetes = SourceParameterSchema.ForType("kubernetes");

        Assert.Equal(
            new[]
            {
                KubernetesInventoryParameters.IncludePrereleaseKey,
                KubernetesInventoryParameters.CreateReleaseWatchesKey,
                KubernetesInventoryParameters.KeepReleaseWatchesKey,
            },
            kubernetes.Where(parameter => parameter.Kind == ParameterKind.Boolean).Select(parameter => parameter.Key).ToArray());
    }

    [Fact]
    public void ForType_says_which_parameter_names_several_values()
    {
        // A parameter declared by a list of strings is what tells a form to draw its value as one badge per
        // value, each removable on its own, instead of one string to retype - the watch still carries them
        // as the one comma-separated value. The namespaces of a `kubernetes` watch are the only such
        // parameter today, and neither a flag nor a box to fetch is ever one.
        var kubernetes = SourceParameterSchema.ForType("kubernetes");

        Assert.Equal(
            new[] { KubernetesInventoryParameters.NamespaceKey },
            kubernetes.Where(parameter => parameter.IsMultiValue).Select(parameter => parameter.Key).ToArray());

        Assert.Equal(
            new[]
            {
                KubernetesInventoryParameters.KubeconfigKey,
                KubernetesInventoryParameters.ContextKey,
            },
            kubernetes
                .Where(parameter => !parameter.IsMultiValue && parameter.Kind != ParameterKind.Boolean)
                .Select(parameter => parameter.Key)
                .ToArray());

        Assert.DoesNotContain(SourceParameterSchema.ForType("github"), parameter => parameter.IsMultiValue);
        Assert.DoesNotContain(SourceParameterSchema.ForType("oci"), parameter => parameter.IsMultiValue);

        // A key nothing describes falls back to a plain box, which is what lets an unknown key of a known
        // type be edited without becoming something it was never declared to be.
        Assert.False(SourceParameterDescriptor.Empty.IsMultiValue);
    }

    [Fact]
    public void ForType_offers_a_watch_a_value_to_start_with()
    {
        var kubernetes = SourceParameterSchema.ForType("kubernetes");

        // The namespace is the one Kubernetes itself calls "default"; a kubeconfig left empty means
        // "read the cluster this application runs in", which is why its own default is emptiness.
        Assert.Equal("default", kubernetes.Single(parameter => parameter.Key == KubernetesInventoryParameters.NamespaceKey).Default);
        Assert.Equal(string.Empty, kubernetes.Single(parameter => parameter.Key == KubernetesInventoryParameters.KubeconfigKey).Default);
        Assert.Equal(
            new[] { "false", "false", "false" },
            kubernetes
                .Where(parameter => parameter.Kind == ParameterKind.Boolean)
                .Select(parameter => parameter.Default)
                .ToArray());

        // Naming no namespace at all is an answer rather than an omission - empty asks for every namespace
        // in the cluster - so the box is not required, and one box carries several names when the person
        // configuring a watch separates them with commas.
        var namespaces = kubernetes.Single(parameter => parameter.Key == KubernetesInventoryParameters.NamespaceKey);

        Assert.Equal("Namespaces", namespaces.Label);
        Assert.False(namespaces.Required);
        Assert.Contains("every namespace", namespaces.Help);

        // The flag about the release watches this watch made comes after the one that asks for them,
        // and starts unticked: a watch that unticks nothing loses the watch of an image it stops seeing.
        var flags = kubernetes.Where(parameter => parameter.Kind == ParameterKind.Boolean).ToArray();

        Assert.Equal(KubernetesInventoryParameters.KeepReleaseWatchesKey, flags[^1].Key);
        Assert.Equal(KubernetesInventoryParameters.CreateReleaseWatchesKey, flags[^2].Key);
    }

    [Fact]
    public void ForType_answers_nothing_about_a_type_nothing_describes()
    {
        // A source that takes nothing is a form with a name and a type, and a type this application has
        // never heard of looks the same from here. Both are answered with no fields rather than with a
        // complaint, because the source is what decides whether that is workable.
        Assert.Empty(SourceParameterSchema.ForType("test"));
        Assert.Empty(SourceParameterSchema.ForType(string.Empty));
        Assert.Empty(SourceParameterSchema.ForType("  "));
        Assert.Empty(SourceParameterSchema.ForType(null!));

        // The type is matched the way a source's type is, case-insensitively, so a hand-typed "GITHUB"
        // still gets the form it needs.
        Assert.Equal(4, SourceParameterSchema.ForType("GITHUB").Count);
    }

    [Fact]
    public void ForType_hands_out_its_own_copy_of_the_schema()
    {
        var parameters = SourceParameterSchema.ForType("github");

        parameters.Clear();

        // A page keeping the list and editing it must not be able to empty the schema the next page reads.
        Assert.Equal(4, SourceParameterSchema.ForType("github").Count);
    }

    [Fact]
    public void MissingRequired_names_the_parameters_a_watch_left_out()
    {
        var missing = SourceParameterSchema.MissingRequired("github", new Dictionary<string, string>
        {
            ["owner"] = "microsoft",
            ["version"] = "9.*.*",
        });

        // The repository is the only thing missing; the range is missing too, but this type does not ask
        // for it. The key is named rather than the label, since this answers an API request.
        Assert.Equal(new[] { "repo is required" }, missing.ToArray());

        // A key that is present with nothing in it has not been answered either, which is what a box left
        // blank answers with.
        Assert.Equal(
            new[] { "repo is required" },
            SourceParameterSchema.MissingRequired("github", new Dictionary<string, string>
            {
                ["owner"] = "microsoft",
                ["repo"] = "   ",
            }).ToArray());

        // Answer everything the type asks for and the answer is nothing.
        Assert.Empty(SourceParameterSchema.MissingRequired("github", new Dictionary<string, string>
        {
            ["owner"] = "microsoft",
            ["repo"] = "vscode",
            ["version"] = string.Empty,
            ["includePrerelease"] = "false",
        }));
    }

    [Fact]
    public void MissingRequired_lets_a_kubernetes_watch_name_no_namespace()
    {
        // The one box a watch has for its namespaces carries several names, and an empty one asks the
        // cluster for all of them, so a watch that answers nothing here is a watch someone meant: it saves
        // as a cluster-wide watch instead of being told a parameter is missing.
        Assert.Empty(SourceParameterSchema.MissingRequired("kubernetes", new Dictionary<string, string>
        {
            ["namespace"] = string.Empty,
        }));

        Assert.Empty(SourceParameterSchema.MissingRequired("kubernetes", []));

        Assert.Empty(SourceParameterSchema.MissingRequired("kubernetes", new Dictionary<string, string>
        {
            ["namespace"] = "production, staging",
        }));
    }

    [Fact]
    public void MissingRequired_leaves_a_type_it_knows_nothing_about_alone()
    {
        // A watch of an unfamiliar type is the sources' business, not the schema's: there is nothing here
        // to say is missing. A key a known type says nothing about is left alone for the same reason - a
        // source is free to read a parameter this application has never heard of.
        Assert.Empty(SourceParameterSchema.MissingRequired("test", []));

        Assert.Empty(SourceParameterSchema.MissingRequired(
            "github",
            new Dictionary<string, string> { ["unknown"] = "value", ["owner"] = "microsoft", ["repo"] = "vscode" }));
    }

    [Fact]
    public void Every_source_this_application_can_register_declares_its_parameters()
    {
        // The one thing that keeps a source and its form from drifting apart: registering a source is what
        // puts a type in the picker, and a type with no parameters class would be offered as a form with
        // no fields at all.
        var services = new ServiceCollection();

        services.AddReleaseSources();
        services.AddInventorySources();

        using var provider = services.BuildServiceProvider();

        foreach (var source in provider.GetServices<IReleaseSource>())
        {
            Assert.NotEmpty(SourceParameterSchema.ForType(source.Type));
        }

        foreach (var source in provider.GetServices<IInventorySource>())
        {
            Assert.NotEmpty(SourceParameterSchema.ForType(source.Type));
        }

        // And the keys the schema offers are the keys the scan reads by, so neither can drift into a
        // spelling the other does not use.
        Assert.Equal(
            GitHubReleaseParameterKeys(),
            SourceParameterSchema.ForType(GitHubReleaseSource.TypeName).Select(parameter => parameter.Key).ToArray().ToList());
    }

    private static List<string> GitHubReleaseParameterKeys()
    {
        return
        [
            GitHubReleaseParameters.OwnerKey,
            GitHubReleaseParameters.RepositoryKey,
            GitHubReleaseParameters.VersionKey,
            GitHubReleaseParameters.IncludePrereleaseKey,
        ];
    }

    private static SourceParameterDescriptor Described(List<SourceParameterDescriptor> parameters, string key)
    {
        return parameters.Single(parameter => parameter.Key == key);
    }
}
