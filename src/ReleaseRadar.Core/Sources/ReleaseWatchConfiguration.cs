namespace ReleaseRadar.Core.Sources;

public class ReleaseWatchConfiguration : Entity
{
    public string Name { get; set; } = default!;

    public string Type { get; set; } = default!;

    public Dictionary<string, string> Parameters { get; set; } = new();
}