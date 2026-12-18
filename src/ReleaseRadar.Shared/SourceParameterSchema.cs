using System.Collections.Concurrent;
using System.Reflection;
using ReleaseRadar.Core.Sources.Parameters;

namespace ReleaseRadar.Shared;

/// What a source type asks of the person configuring a watch: its keys, their labels, their defaults and
/// the control each value deserves. That is read off the class describing the parameters of the type (see
/// <see cref="SourceParameterAttribute"/>), found the same way <see cref="SourceRegistration"/> finds the
/// sources themselves - by looking through the loaded assemblies - so a new source declares its parameters
/// once and both the forms and the API follow.
public static class SourceParameterSchema
{
    // A page asks on every render and a scan asks once per watch, so a type is read once. An assembly
    // loaded after the first question about its type is as invisible here as it is to
    // <see cref="SourceRegistration"/>.
    private static readonly ConcurrentDictionary<string, List<SourceParameterDescriptor>> Cache = new();

    /// The parameters of a source type, in the order a form should offer them. A type nothing describes
    /// has none, so a source that takes nothing can be configured with nothing.
    public static List<SourceParameterDescriptor> ForType(string type)
    {
        if (string.IsNullOrWhiteSpace(type))
        {
            return [];
        }

        // The copy is so a caller cannot edit the cached list, which is what the forms read again later.
        return [.. Cache.GetOrAdd(type.Trim().ToLowerInvariant(), Read)];
    }

    /// Which required parameters the watch leaves without a value. The keys are named rather than the
    /// labels, because this answers an API request, where a label the form shows is a second language
    /// to speak.
    public static List<string> MissingRequired(string type, Dictionary<string, string> provided)
    {
        return ForType(type)
            .Where(parameter => parameter.Required &&
                                string.IsNullOrWhiteSpace(provided.GetValueOrDefault(parameter.Key)))
            .Select(parameter => $"{parameter.Key} is required")
            .ToList();
    }

    private static List<SourceParameterDescriptor> Read(string type)
    {
        var parameters = new List<SourceParameterDescriptor>();

        foreach (var declaringClass in DescribingClasses())
        {
            var marker = MarkerOf(declaringClass);

            if (marker is null || !string.Equals(marker.Type, type, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var property in declaringClass.GetProperties())
            {
                var declared = DeclaredParameter(property);

                if (declared is null)
                {
                    continue;
                }

                parameters.Add(Describe(property, declared));
            }
        }

        // The order a class declares is what a form follows. Explicit, because the order the properties of
        // a type are reported in is not something to build a form on: one that says nothing about its
        // place sorts first, and then by key, which is at least the same answer every time.
        return [.. parameters
            .OrderBy(parameter => parameter.Order)
            .ThenBy(parameter => parameter.Key)];
    }

    private static IEnumerable<Type> DescribingClasses()
    {
        return SourceRegistration.AllLoadedTypes()
            .Where(type => !type.IsInterface && Attribute.IsDefined(type, typeof(SourceParametersAttribute)));
    }

    private static SourceParametersAttribute? MarkerOf(Type declaringClass)
    {
        return declaringClass
            .GetCustomAttributes(typeof(SourceParametersAttribute), false)
            .OfType<SourceParametersAttribute>()
            .FirstOrDefault();
    }

    private static SourceParameterAttribute? DeclaredParameter(PropertyInfo property)
    {
        return property
            .GetCustomAttributes(typeof(SourceParameterAttribute), false)
            .OfType<SourceParameterAttribute>()
            .FirstOrDefault();
    }

    private static SourceParameterDescriptor Describe(PropertyInfo property, SourceParameterAttribute declared)
    {
        // What an attribute leaves unset comes from the property it sits on: the key is its camel-cased
        // name, the label that name read as words, and whether the parameter names several values at once
        // by that property being a list of strings. So a parameter needing no special wording says only
        // what kind of value it holds, and the const the scan reads by stays the one thing spelled out.
        return new SourceParameterDescriptor(
            Key: string.IsNullOrEmpty(declared.Key) ? KeyOf(property.Name) : declared.Key,
            Label: string.IsNullOrEmpty(declared.Label) ? LabelOf(property.Name) : declared.Label,
            Kind: declared.Kind,
            Required: declared.Required,
            Default: declared.Default,
            Hint: declared.Hint,
            Help: declared.Help,
            Order: declared.Order,
            IsMultiValue: CarriesSeveralValues(property, declared.Kind));
    }

    // A parameter whose declared property is a list of strings names several values, which a form shows
    // as one badge per value. A plain string stays one value however it is worded, and a flag is never a
    // list: `string` implements IEnumerable<char>, so only a sequence of strings answers here.
    private static bool CarriesSeveralValues(PropertyInfo property, ParameterKind kind)
    {
        return kind == ParameterKind.Boolean
            ? false
            : typeof(IEnumerable<string>).IsAssignableFrom(property.PropertyType);
    }

    private static string KeyOf(string propertyName)
    {
        return string.IsNullOrEmpty(propertyName)
            ? string.Empty
            : $"{propertyName[..1].ToLowerInvariant()}{propertyName[1..]}";
    }

    // `IncludePrerelease` is "Include Prerelease" in a form. A capital starts a word after a lower-case
    // letter or a digit, or when it closes a run of capitals that has a word of its own ("APIKey").
    private static string LabelOf(string propertyName)
    {
        var label = new System.Text.StringBuilder();

        for (var position = 0; position < propertyName.Length; position++)
        {
            var character = propertyName[position];

            if (position > 0 && char.IsUpper(character) && StartsWord(propertyName, position))
            {
                label.Append(' ');
            }

            label.Append(character);
        }

        return label.ToString();
    }

    private static bool StartsWord(string propertyName, int position)
    {
        var previous = propertyName[position - 1];

        // The end of one word, or the last capital of a run that is followed by lower-case letters.
        return char.IsLower(previous) || char.IsDigit(previous) ||
               (position + 1 < propertyName.Length && char.IsLower(propertyName[position + 1]));
    }
}
