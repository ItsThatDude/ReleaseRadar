using ReleaseRadar.Core.Sources;

namespace ReleaseRadar.Core.Tests;

public class WatchConfigurationTests
{
    [Fact]
    public void WatchConfiguration_CreatesCorrectly()
    {
        // Arrange
        var name = "Test Watch";
        var type = "github";
        var parameters = new Dictionary<string, string>
        {
            ["owner"] = "testowner",
            ["repo"] = "testrepo"
        };

        // Act
        var config = new WatchConfiguration
        {
            Name = name,
            Type = type,
            Parameters = parameters
        };

        // Assert
        Assert.Equal(name, config.Name);
        Assert.Equal(type, config.Type);
        Assert.Equal(parameters, config.Parameters);
    }
}