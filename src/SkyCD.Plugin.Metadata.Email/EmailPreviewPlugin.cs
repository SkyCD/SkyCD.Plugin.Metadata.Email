using SkyCD.SDK.Properties;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.Email.Export;
using SkyCD.Plugin.Metadata.Email.Models;
using SkyCD.Plugin.Metadata.Email.Parsing;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Metadata.Email;

/// <summary>
/// Renders the leading page of a single .eml or .msg message — subject as a heading, sender and date
/// lines, then a bounded plain-text body excerpt — as a PNG thumbnail. HTML bodies are converted to
/// text; nothing is executed, fetched or attached, and mailboxes stay metadata-only.
/// </summary>
public sealed class EmailPreviewPlugin : IMetadataGatherer
{
    public string SourceId => EmailSchema.PreviewSchemaId;
    public string DisplayName => "Email Preview";
    public bool IsSupported(MetadataGatheringInput input) =>
        input.MatchesFile(SupportedExtensions, SupportedContentTypes);

    Task<MetadataGatheringResult> IMetadataGatherer.GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, CancellationToken cancellationToken) =>
        Task.FromResult(MetadataGatheringResult.Skip(SourceId));

    private static IReadOnlyList<string> SupportedExtensions => EmailSchema.PreviewExtensions;
    private static IReadOnlyList<string> SupportedContentTypes => EmailSchema.PreviewContentTypes;
    public int GatheringPriority => 0;
    public bool IsOptIn => false;

    private readonly EmailPreviewOptions options;
    private readonly IEmailThumbnailRenderer renderer;

    public EmailPreviewPlugin()
        : this(EmailPreviewOptions.Default, new SkiaEmailThumbnailRenderer())
    {
    }

    public EmailPreviewPlugin(EmailPreviewOptions options)
        : this(options, new SkiaEmailThumbnailRenderer())
    {
    }

    /// <summary>Hosts and tests may supply their own renderer.</summary>
    public EmailPreviewPlugin(EmailPreviewOptions options, IEmailThumbnailRenderer renderer)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        this.renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
    }

    public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
    {
        if (!IsSupported(input))
            return MetadataGatheringResult.Skip(SourceId);

        cancellationToken.ThrowIfCancellationRequested();
        var extension = input.FileExtension ?? string.Empty;
        var contentType = (properties.TryGetValue("ContentType", out var value) ? value as string : null) ?? input.MimeType;
        var format = EmailSourceReader.DetectFormat(extension, contentType);

        var bytes = await EmailSourceReader.ReadBytesAsync(input, properties, format, cancellationToken).ConfigureAwait(false);
        input.Progress?.Report(new MediaProgress(0.5));
        using var stream = new MemoryStream(bytes, writable: false);
        var preview = EmailMetadataReader.ReadPreviewPage(stream, format, options, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        if (preview is null)
        {
            // A message with no subject, sender, date or body has no page to draw; absence is the honest state.
            input.Progress?.Report(new MediaProgress(1));
            return MetadataGatheringResult.Skip(SourceId);
        }

        var png = renderer.IsAvailable
            ? await renderer.RenderAsync(preview, options.MaxThumbnailDimension, cancellationToken).ConfigureAwait(false)
            : null;
        input.Progress?.Report(new MediaProgress(1));

        if (png is null || png.Length == 0)
            return MetadataGatheringResult.Skip(SourceId);

        properties[KnownPropertyKeys.Thumbnail] = png;
        return MetadataGatheringResult.Success(SourceId);
    }
}