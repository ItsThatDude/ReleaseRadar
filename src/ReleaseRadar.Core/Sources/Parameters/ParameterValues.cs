namespace ReleaseRadar.Core.Sources.Parameters;

/// How several values travel in one parameter of a watch's parameters. A watch is a name, a type and a
/// dictionary of strings, so a parameter naming more than one value - the namespaces of a `kubernetes`
/// watch, say - is one delimited string everywhere: in the configuration files, in the API bodies, and in
/// what a parameter class declares as a list of strings. These are the rules both read by, so the form that
/// draws one badge per value and the source that asks for each namespace in turn cannot drift apart.
public static class ParameterValues
{
    /// The separator that holds the values apart.
    private const string Separator = ",";

    /// The values one parameter carries, read out of the string a watch stores them in: split on the
    /// separator, each value trimmed of the spaces a typed list tends to leave after its commas, and a
    /// value that is nothing at all - the gap in `"production,,staging"`, or the whole box left empty -
    /// drops out instead of naming an empty value. A parameter carrying no value at all is an answer of its
    /// own, which is what makes it a not-required one rather than an unfilled form.
    public static List<string> Parse(string? stored)
    {
        return [.. (stored ?? string.Empty)
            .Split(Separator)
            .Select(value => value.Trim())
            .Where(value => !string.IsNullOrEmpty(value))];
    }

    /// The one string to store those values in, which is the shape a watch keeps them in and a scan reads
    /// them back from.
    public static string Join(List<string> values)
    {
        return string.Join(Separator, values);
    }

    /// The same values with one of them taken out, which is what removing a badge from a form asks for:
    /// matched on the trimmed text, and every copy of it gone.
    public static List<string> Without(List<string> values, string value)
    {
        var removed = value.Trim();

        return [.. values.Where(held => !string.Equals(held, removed, StringComparison.Ordinal))];
    }

    /// The same values with the ones typed into a box added to them, which is what typing a value into a
    /// form asks for. Several names may be typed at once, so the text is read by the same rules as a stored
    /// value, a value already in the list is not written twice, and a box that holds nothing adds nothing.
    public static List<string> With(List<string> values, string typed)
    {
        List<string> named = [.. Parse(typed).Distinct(StringComparer.Ordinal)];

        return [.. values, .. named.Where(value => !values.Contains(value, StringComparer.Ordinal))];
    }
}
