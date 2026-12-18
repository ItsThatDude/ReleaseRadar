namespace ReleaseRadar.Core.Sources.Parameters;

/// One parameter of a source type, as the class that describes it wants it known. Everything that is
/// left unset is read off the property the attribute sits on: its name becomes the parameter key
/// (`Version` is `version`) and its words become the label (`IncludePrerelease` is "Include Prerelease"),
/// so a parameter that needs no special wording says only what kind of value it holds.
[AttributeUsage(AttributeTargets.Property)]
public sealed class SourceParameterAttribute : Attribute
{
    /// The key this parameter is stored under, defaulting to the camel-cased property name. Naming it
    /// is how a source keeps one spelling: the const a scan reads by and the attribute the form renders
    /// come from the same place.
    public string Key { get; set; } = string.Empty;

    /// The label above the control, defaulting to the property name split into words.
    public string Label { get; set; } = string.Empty;

    /// Which control the form shows, defaulting to plain text.
    public ParameterKind Kind { get; set; } = ParameterKind.Text;

    /// Whether saving a watch needs a value here. A filter that watches everything when it is empty
    /// (a version range) and a flag that is off by default are both not required.
    public bool Required { get; set; } = true;

    /// The value to start a new form, or a form missing this parameter, off with.
    public string Default { get; set; } = string.Empty;

    /// A short example, shown inside an empty box.
    public string Hint { get; set; } = string.Empty;

    /// A line under the control, for what a parameter means rather than what to type in it: a checkbox
    /// has no box to show an example in.
    public string Help { get; set; } = string.Empty;

    /// Where the parameter sits in the form. Explicit, because the order a type reports its properties
    /// in is not something to build a form on.
    public int Order { get; set; }
}
