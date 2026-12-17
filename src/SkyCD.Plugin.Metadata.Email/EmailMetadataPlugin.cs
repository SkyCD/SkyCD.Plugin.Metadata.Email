using SkyCD.SDK.Localization;
using SkyCD.SDK.Services;
using System.Collections.Generic;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.Email.Exceptions;
using SkyCD.Plugin.Metadata.Email.Models;
using SkyCD.Plugin.Metadata.Email.Parsing;
using SkyCD.SDK.Capabilities.Media;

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

    internal const int MaxSourceBytes = 16 * 1024 * 1024;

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
        var format = extension is "eml" or "msg" or "pst" or "mbox" ? extension : contentType?.ToLowerInvariant() switch
        {
            "message/rfc822" => "eml",
            "application/vnd.ms-outlook" => "msg",
            "application/vnd.ms-outlook-pst" => "pst",
            "application/mbox" => "mbox",
            _ => throw new EmailDecodeException(extension)
        };

        var bytes = await ReadBytesAsync(input, properties, format, cancellationToken).ConfigureAwait(false);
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

    private static async Task<byte[]> ReadBytesAsync(
        MetadataGatheringInput input,
        IDictionary<string, object> properties,
        string format,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var source = input.Stream;
        var length = source.CanSeek ? source.Length :
            properties.TryGetValue("Length", out var value) && value is long knownLength ? knownLength : (long?)null;
        const int limit = MaxSourceBytes;
        if (length > limit)
            throw new EmailSourceTooLargeException(length.Value, limit);

        byte[] bytes;
        if (length is >= 0)
        {
            bytes = new byte[length.Value];
            try
            {
                await source.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
            }
            catch (EndOfStreamException)
            {
                throw new EmailDecodeException(format);
            }
        }
        else
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[(int)Math.Min(256 * 1024, limit + 1)];
            while (true)
            {
                var count = (int)Math.Min(chunk.Length, limit - buffer.Length + 1);
                var read = await source.ReadAsync(chunk.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    break;
                if (read > limit - buffer.Length)
                    throw new EmailSourceTooLargeException(buffer.Length + read, limit);

                buffer.Write(chunk, 0, read);
            }

            bytes = buffer.ToArray();
        }

        if (bytes.Length == 0 && format != "mbox")
            throw new EmailDecodeException(format);

        return bytes;
    }
}
