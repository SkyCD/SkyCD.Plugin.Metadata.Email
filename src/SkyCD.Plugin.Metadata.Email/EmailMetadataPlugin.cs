using SkyCD.SDK.Localization;
using SkyCD.SDK.Services;
using System.Collections.Generic;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.Plugin.Metadata.Email.Models;
using SkyCD.Plugin.Metadata.Email.Parsing;

namespace SkyCD.Plugin.Metadata.Email;

public sealed class EmailMetadataPlugin : IMetadataGatherer
{
    public EmailMetadataPlugin(ITranslationService translations)
    {
        ArgumentNullException.ThrowIfNull(translations);
        translations.RegisterCatalog(new EmbeddedTranslationCatalog(typeof(EmailMetadataPlugin).Assembly,
            "SkyCD.Plugin.Metadata.Email.Translations."));
    }

    public string SourceId => "skycd.email.metadata";
    public string DisplayName => "Email Metadata";
    public bool IsSupported(MetadataGatheringInput input) =>
        input.MatchesFile(Extensions, ContentTypes);

    Task<MetadataGatheringResult> IMetadataGatherer.GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, CancellationToken cancellationToken) =>
        Task.FromResult(MetadataGatheringResult.Skip(SourceId));

    private static IReadOnlyList<string> Extensions => EmailSchema.DescriptorExtensions;
    private static IReadOnlyList<string> ContentTypes => EmailSchema.DescriptorContentTypes;
    public int GatheringPriority => 0;
    public bool IsOptIn => false;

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
        var values = format switch
        {
            "pst" => EmailMetadataReader.ReadStore(stream, cancellationToken),
            "mbox" => EmailMetadataReader.ReadMbox(stream, cancellationToken),
            _ => EmailMetadataReader.ReadMessage(stream, format, cancellationToken)
        };
        cancellationToken.ThrowIfCancellationRequested();
        input.Progress?.Report(new MediaProgress(1));
        foreach (var (key, fact) in values)
            properties[key] = fact;

        return MetadataGatheringResult.Success(SourceId);
    }
}
