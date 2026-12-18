namespace ReleaseRadar.Core.Sources.Parameters;

/// One parameter of a source type, read off its attributes and ready for a form: the key it is stored
/// under, the label to show above it, the control it deserves, and what to fill in when a watch has no
/// value for it. The wire shape of a watch stays a dictionary of strings - this says nothing about what
/// is stored, only about what is asked for.
public record SourceParameterDescriptor(
    string Key,
    string Label,
    ParameterKind Kind,
    bool Required,
    string Default,
    string Hint,
    string Help,
    int Order,
    /// Whether the parameter names more than one value, which the property it is declared by answers by
    /// being a list of strings: the watch still carries them as the one delimited string, and a form draws
    /// that string as one badge per value. See <see cref="ParameterValues"/>.
    bool IsMultiValue = false)
{
    /// The parameter to render when nothing was handed over: a plain text box with no label and nothing in
    /// it. A page offers a field only for a parameter the type declares - a key it knows nothing about stays
    /// in the watch's parameters untouched rather than becoming one - so this is the component's own starting
    /// point, not a stand-in for an unknown key.
    public static SourceParameterDescriptor Empty
    {
        get => new(
            Key: string.Empty,
            Label: string.Empty,
            Kind: ParameterKind.Text,
            Required: false,
            Default: string.Empty,
            Hint: string.Empty,
            Help: string.Empty,
            Order: 0);
    }
}
