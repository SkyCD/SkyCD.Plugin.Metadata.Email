using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.Email.Models;

namespace SkyCD.Plugin.Metadata.Email.Export;

/// <summary>Renders the leading page of a single message to an encoded PNG thumbnail.</summary>
public interface IEmailThumbnailRenderer
{
    /// <summary>False when the host has no usable rasterizer, so no page image can be produced.</summary>
    bool IsAvailable { get; }

    /// <summary>Returns encoded PNG bytes, or null when no image can be produced.</summary>
    Task<byte[]?> RenderAsync(EmailPreviewPage page, int maxDimension, CancellationToken cancellationToken);
}