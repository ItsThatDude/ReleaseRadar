namespace ReleaseRadar.Core.Sources.Parameters;

/// How a flag travels in a watch's parameters. A watch is a name, a type and a dictionary of strings,
/// so "on" is the text "true" everywhere: in the configuration files, in the API bodies, and in what
/// <see cref="ParameterKind.Boolean"/> forms store.
public static class ParameterText
{
    /// Whether the text a watch stores for a flag asks for it. Anything that is not "true" - an empty
    /// value, or a parameter the watch never set at all - is off, which is why a watch created before
    /// a flag existed keeps behaving the same way.
    public static bool IsEnabled(string? stored)
    {
        return stored?.Trim().ToLowerInvariant() == "true";
    }

    /// The text to store for a flag, which is what a checkbox in a form answers with.
    public static string Of(bool enabled)
    {
        return enabled ? "true" : "false";
    }
}
