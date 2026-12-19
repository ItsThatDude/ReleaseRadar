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

    /// The same question asked of a watch's whole dictionary, for a flag that is on until a watch takes it
    /// off: `whenUnset` says what the absence of the key means, which is the spelling a watch written before
    /// the flag existed arrives with. A key that is there at all - even holding an empty value - is read the
    /// ordinary way, so turning such a flag off is a thing a watch can always say.
    public static bool IsEnabled(Dictionary<string, string> parameters, string key, bool whenUnset)
    {
        return parameters.TryGetValue(key, out var stored) ? IsEnabled(stored) : whenUnset;
    }

    /// The text to store for a flag, which is what a checkbox in a form answers with.
    public static string Of(bool enabled)
    {
        return enabled ? "true" : "false";
    }
}
