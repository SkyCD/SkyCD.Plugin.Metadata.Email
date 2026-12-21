using SkyCD.SDK.Scanning.Metadata.Gathering;
using SkyCD.SDK.Attributes;
using Xunit;

namespace SkyCD.Plugin.Metadata.Email.Tests;

public sealed class PluginAssemblyTests
{
    [Fact]
    public void AssemblyExposesPluginCapabilities()
    {
        var capability = typeof(EmailMetadataPlugin);
        Assert.True(typeof(IMetadataGathererCapability).IsAssignableFrom(capability));
        Assert.Contains(capability.Assembly.GetCustomAttributesData(),
            attribute => attribute.AttributeType == typeof(PluginIdAttribute));
    }

    [Fact]
    public void AssemblyExposesThePreviewCapability()
    {
        var capability = typeof(EmailPreviewPlugin);
        Assert.True(typeof(IMetadataGathererCapability).IsAssignableFrom(capability));
        Assert.Equal("skycd.email.preview", new EmailPreviewPlugin().SourceId);
    }
}
