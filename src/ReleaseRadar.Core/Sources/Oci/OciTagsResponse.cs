namespace ReleaseRadar.Core.Sources;

public class OciTagsResponse
{
    public string Name { get; set; } = default!;
    public List<string> Tags { get; set; } = new();
}