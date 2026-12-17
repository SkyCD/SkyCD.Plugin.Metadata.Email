using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Media.Imaging;
using SkyCD.Plugin.Metadata.Email.Models;

namespace SkyCD.Plugin.Metadata.Email.Export;

/// <summary>
/// Lays out the message's leading page — subject as a heading, sender and date lines, then the body
/// excerpt — and encodes it to PNG with SkiaSharp.
/// </summary>
/// <remarks>
/// Every rasterizer failure degrades to "no page image": a missing native library, an unavailable font or a
/// surface that cannot be allocated all return null, and the metadata result is unaffected.
/// </remarks>
public sealed class SkiaEmailThumbnailRenderer : IEmailThumbnailRenderer
{
    private const float HeadingScale = 1.3f;
    private const float LineHeightScale = 1.35f;

    public bool IsAvailable => true;

    public Task<byte[]?> RenderAsync(EmailPreviewPage preview, int maxDimension, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDimension);

        try
        {
            return Task.FromResult(RenderCore(preview, maxDimension, cancellationToken));
        }
        catch (Exception exception) when (exception is DllNotFoundException
            or TypeInitializationException
            or EntryPointNotFoundException
            or InvalidOperationException
            or ArgumentException
            or NotSupportedException)
        {
            return Task.FromResult<byte[]?>(null);
        }
    }

    private static byte[]? RenderCore(EmailPreviewPage preview, int maxDimension, CancellationToken cancellationToken)
    {
        using var page = DocumentThumbnailRenderer.TryCreate(maxDimension, beginAtMargin: true);
        if (page is null)
        {
            return null;
        }

        var headingSize = page.FontSize * HeadingScale;
        var headingLineHeight = headingSize * LineHeightScale;
        var bodyLineHeight = page.FontSize * LineHeightScale;

        if (!string.IsNullOrWhiteSpace(preview.Subject))
        {
            page.AdvanceLine(headingLineHeight);
            if (page.IsFinished)
                return page.EncodePng();

            page.TryDrawText(preview.Subject, DocumentTextStyle.Bold, headingSize,
                wrapLineHeight: headingLineHeight, cancellationToken: cancellationToken);
            if (page.IsFinished)
                return page.EncodePng();

            page.AdvanceLine(bodyLineHeight);
        }

        var details = new StringBuilder();
        AppendLine(details, "From: ", preview.From);
        AppendLine(details, "Date: ", preview.Date);
        if (!string.IsNullOrWhiteSpace(preview.BodyExcerpt))
        {
            if (details.Length > 0)
                details.Append('\n');
            details.Append('\n').Append(preview.BodyExcerpt);
        }

        if (details.Length > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            page.TryDrawText(details.ToString(), cancellationToken: cancellationToken);
        }

        return page.EncodePng();
    }

    private static void AppendLine(StringBuilder details, string prefix, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return;

        if (details.Length > 0)
            details.Append('\n');

        details.Append(prefix).Append(value);
    }
}