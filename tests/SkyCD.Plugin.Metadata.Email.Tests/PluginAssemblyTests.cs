using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Lifecycle;
using Xunit;

namespace SkyCD.Plugin.Metadata.Email.Tests;

public sealed class PluginAssemblyTests
{
    [Fact]
    public void AssemblyExposesPluginCapabilities()
    {
        var capability = typeof(EmailMetadataPlugin);
        Assert.True(typeof(IMetadataGatherer).IsAssignableFrom(capability));
        Assert.Contains(capability.Assembly.GetCustomAttributesData(),
            attribute => attribute.AttributeType == typeof(PluginIdAttribute));
    }
}
