namespace ReleaseRadar.Core.Sources.Parameters;

/// Marks this class as the parameters of the source type it names, so a new source only has to implement
/// its interface and declare the fields it reads: the forms get their labels, their defaults and their
/// controls from here, and the source itself reads the same keys through the class.
///
/// The class is found by this attribute rather than by a registration - the same way `SourceRegistration`
/// finds the sources themselves - so nothing has to be kept in a list that could fall behind.
[AttributeUsage(AttributeTargets.Class)]
public sealed class SourceParametersAttribute : Attribute
{
    public SourceParametersAttribute(string type)
    {
        Type = type;
    }

    /// The source type these parameters belong to, as its `Type` answer spells it.
    public string Type { get; }
}
