using ReleaseRadar.Core.Sources.Inventory;
using ReleaseRadar.Core.Sources.Parameters;
using ReleaseRadar.Core.Sources.Releases;

namespace ReleaseRadar.Core.Tests;

public class SourceParameterTests
{
    [Fact]
    public void A_parameter_left_unspecified_is_answered_from_the_property_it_sits_on()
    {
        // One attribute that says nothing beyond "this is a parameter": the key is meant to come out as
        // the camel-cased property name and the label as that name read as words, which is what
        // SourceParameterSchema answers an unset attribute with.
        var parameter = DeclaredProperty(typeof(ProbeParameters), nameof(ProbeParameters.IncludePrerelease));

        Assert.Equal(string.Empty, parameter.Key);
        Assert.Equal(string.Empty, parameter.Label);
        Assert.Equal(ParameterKind.Text, parameter.Kind);
        Assert.True(parameter.Required);
    }

    [Fact]
    public void A_parameter_class_names_the_type_whose_parameters_it_describes()
    {
        // The name has to be the one a watch uses to pick the source, which is why these classes point at
        // the source's own TypeName rather than repeating the word.
        Assert.Equal(GitHubReleaseSource.TypeName, MarkerOf(typeof(GitHubReleaseParameters)).Type);
        Assert.Equal(OciReleaseSource.TypeName, MarkerOf(typeof(OciReleaseParameters)).Type);
        Assert.Equal(KubernetesInventorySource.TypeName, MarkerOf(typeof(KubernetesInventoryParameters)).Type);
    }

    [Fact]
    public void The_flags_are_declared_as_flags_and_the_urls_as_urls()
    {
        // What a form would draw: a tick box for the two flags, a URL box for the registry, plain boxes
        // for everything else. A flag being a bool here is what makes it travel as the text "true".
        Assert.Equal(ParameterKind.Boolean, KindOf<GitHubReleaseParameters>(nameof(GitHubReleaseParameters.IncludePrerelease)));
        Assert.Equal(ParameterKind.Boolean, KindOf<OciReleaseParameters>(nameof(OciReleaseParameters.IncludePrerelease)));
        Assert.Equal(ParameterKind.Boolean, KindOf<KubernetesInventoryParameters>(nameof(KubernetesInventoryParameters.CreateReleaseWatches)));
        Assert.Equal(ParameterKind.Url, KindOf<OciReleaseParameters>(nameof(OciReleaseParameters.Registry)));
        Assert.Equal(ParameterKind.Text, KindOf<OciReleaseParameters>(nameof(OciReleaseParameters.Image)));
    }

    [Fact]
    public void GitHubReleaseParameters_reads_the_keys_a_github_watch_stores()
    {
        var parameters = GitHubReleaseParameters.ReadFrom(new Dictionary<string, string>
        {
            ["owner"] = "microsoft",
            ["repo"] = "vscode",
            ["version"] = "9.*.*",
            ["includePrerelease"] = "true",
        });

        Assert.Equal("microsoft", parameters.Owner);
        Assert.Equal("vscode", parameters.Repository);
        Assert.Equal("9.*.*", parameters.Version);
        Assert.True(parameters.IncludePrerelease);

        // And a watch that says nothing about a parameter gets an empty value, not a missing one, which is
        // what lets a source keep building a URL out of it.
        var empty = GitHubReleaseParameters.ReadFrom([]);

        Assert.Equal(string.Empty, empty.Owner);
        Assert.False(empty.IncludePrerelease);
    }

    [Fact]
    public void OciReleaseParameters_reads_the_keys_an_oci_watch_stores()
    {
        var parameters = OciReleaseParameters.ReadFrom(new Dictionary<string, string>
        {
            ["registry"] = "registry-1.docker.io",
            ["image"] = "library/nginx",
            ["version"] = "*.*",
            ["includePrerelease"] = "false",
        });

        Assert.Equal("registry-1.docker.io", parameters.Registry);
        Assert.Equal("library/nginx", parameters.Image);
        Assert.Equal("*.*", parameters.Version);
        Assert.False(parameters.IncludePrerelease);
    }

    [Fact]
    public void KubernetesInventoryParameters_reads_the_keys_an_inventory_watch_stores()
    {
        var parameters = KubernetesInventoryParameters.ReadFrom(new Dictionary<string, string>
        {
            ["namespace"] = "production",
            ["includePrerelease"] = "true",
            ["createReleaseWatches"] = "true",
            ["keepReleaseWatches"] = "true",
        });

        Assert.Equal(new[] { "production" }, parameters.Namespaces);
        Assert.Equal(string.Empty, parameters.Kubeconfig);
        Assert.True(parameters.IncludePrerelease);
        Assert.True(parameters.CreateReleaseWatches);
        Assert.True(parameters.KeepReleaseWatches);

        // A watch written before this flag existed leaves it out, and a flag left out answers false, which
        // is what keeps such a watch behaving the way a linked one does: it loses the release watch of an
        // image the cluster stops running.
        var older = KubernetesInventoryParameters.ReadFrom(new Dictionary<string, string>
        {
            ["namespace"] = "production",
            ["createReleaseWatches"] = "true",
        });

        Assert.False(older.KeepReleaseWatches);
    }

    [Fact]
    public void One_namespace_box_carries_several_namespaces_and_an_empty_box_carries_none()
    {
        // A watch's parameters are a dictionary of strings, so the namespaces a watch looks in travel as
        // one value: the names split on the commas, each trimmed of the spaces a typed list leaves after
        // them, and a name that is nothing at all dropping out instead of naming an empty namespace.
        Assert.Equal(
            new[] { "production", "staging" },
            KubernetesInventoryParameters.ReadFrom(new Dictionary<string, string>
            {
                ["namespace"] = " production ,staging, ",
            }).Namespaces);

        Assert.Equal(
            new[] { "production", "staging" },
            KubernetesInventoryParameters.ReadFrom(new Dictionary<string, string>
            {
                ["namespace"] = "production,,staging",
            }).Namespaces);

        // A box left empty, and a key a watch never set, are one answer: no namespace to ask for by name,
        // which is what tells the source to read every namespace the cluster has.
        Assert.Empty(KubernetesInventoryParameters.ReadFrom(new Dictionary<string, string>
        {
            ["namespace"] = "   ",
        }).Namespaces);

        Assert.Empty(KubernetesInventoryParameters.ReadFrom([]).Namespaces);
    }

    [Fact]
    public void A_flag_answers_true_only_for_the_text_true()
    {
        Assert.True(ParameterText.IsEnabled("true"));
        Assert.True(ParameterText.IsEnabled("  TRUE "));
        Assert.False(ParameterText.IsEnabled("false"));
        Assert.False(ParameterText.IsEnabled("yes"));
        Assert.False(ParameterText.IsEnabled(null));
        Assert.Equal("true", ParameterText.Of(true));
        Assert.Equal("false", ParameterText.Of(false));
    }

    [Fact]
    public void Several_values_travel_as_one_string_that_gains_and_loses_one_at_a_time()
    {
        // The form draws these as one badge per value, and the two things a person does to that row - taking
        // a badge off, typing another value in - are answered on the one string the watch keeps them in.
        Assert.Equal(new[] { "production", "staging" }, ParameterValues.Parse("production,staging"));
        Assert.Equal("production,staging", ParameterValues.Join([ "production", "staging" ]));

        // A name clicked off is gone whichever way it was spelled in the row, and a name typed in lands
        // trimmed: the value is the name, not the spaces around it.
        Assert.Equal(
            "production",
            ParameterValues.Join(ParameterValues.Without([ "production", "staging" ], " staging ")));
        Assert.Equal(
            "production,staging",
            ParameterValues.Join(ParameterValues.With([ "production" ], " staging ")));

        // Typing is read by the same rules as a stored value: several names at once, and the spaces around
        // them and the duplicates among them, are still the names they spell.
        Assert.Equal(
            "production,staging",
            ParameterValues.Join(ParameterValues.With([ "production" ], " staging, staging ")));

        // A value already in the list is not written twice, and a box holding nothing is not a value to add,
        // which is what makes taking every badge off and typing nothing leave the same empty answer.
        Assert.Equal("production", ParameterValues.Join(ParameterValues.With([ "production" ], "production")));
        Assert.Equal("production", ParameterValues.Join(ParameterValues.With([ "production" ], "  ")));
        Assert.Equal(string.Empty, ParameterValues.Join(ParameterValues.Without([ "production" ], "production")));
    }

    private static SourceParametersAttribute MarkerOf(Type declaringClass)
    {
        return Assert.IsType<SourceParametersAttribute>(
            declaringClass.GetCustomAttributes(typeof(SourceParametersAttribute), false).Single());
    }

    private static ParameterKind KindOf<T>(string propertyName)
    {
        return DeclaredProperty(typeof(T), propertyName).Kind;
    }

    private static SourceParameterAttribute DeclaredProperty(Type declaringClass, string propertyName)
    {
        return Assert.IsType<SourceParameterAttribute>(
            declaringClass.GetProperty(propertyName)!.GetCustomAttributes(typeof(SourceParameterAttribute), false).Single());
    }

    sealed class ProbeParameters
    {
        [SourceParameter]
        public string IncludePrerelease { get; set; } = string.Empty;
    }
}
