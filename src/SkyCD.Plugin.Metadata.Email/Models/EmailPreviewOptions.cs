using System;

namespace SkyCD.Plugin.Metadata.Email.Models;

/// <summary>
/// Bounds the preview render applies on top of the shared mail source limits.
/// </summary>
public sealed record EmailPreviewOptions
{
    public EmailPreviewOptions(int maxThumbnailDimension = 768, int maxBodyExcerptCharacters = 4096)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxThumbnailDimension);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBodyExcerptCharacters);

        MaxThumbnailDimension = maxThumbnailDimension;
        MaxBodyExcerptCharacters = maxBodyExcerptCharacters;
    }

    /// <summary>Longest edge of the rendered page thumbnail, in pixels.</summary>
    public int MaxThumbnailDimension { get; }

    /// <summary>Upper bound of the body excerpt drawn on the page, in characters.</summary>
    public int MaxBodyExcerptCharacters { get; }

    public static EmailPreviewOptions Default { get; } = new();
}