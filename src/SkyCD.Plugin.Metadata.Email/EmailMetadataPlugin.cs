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
    public string SourceId => OutputSchemaId;
    public string DisplayName => "Email Metadata";
    public MetadataGatheringScope Scopes => MetadataGatheringScope.File;
    public bool IsSupported(MetadataTarget target, MetadataGatheringInput input,
        IDictionary<string, object> properties) => input.FileName is not null;

    Task<MetadataGatheringResult> IMetadataGatherer.GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, CancellationToken cancellationToken) =>
        Task.FromResult(MetadataGatheringResult.Skip(SourceId));

    internal const int MaxSourceBytes = 16 * 1024 * 1024;

    public string OutputSchemaId => "skycd.email.metadata";
    public int OutputSchemaVersion => 1;
    public IReadOnlyList<string> OutputPropertyKeys => EmailSchema.DescriptorPropertyKeys;
    public IReadOnlyDictionary<string, string>? OutputUnits => null;
    public IReadOnlyList<string> SupportedExtensions => EmailSchema.DescriptorExtensions;
    public IReadOnlyList<string> SupportedContentTypes => EmailSchema.DescriptorContentTypes;
    public int GatheringPriority => 0;
    public bool IsOptIn => false;

    public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
    {
        if (!IsSupported(target, input, properties))
            return MetadataGatheringResult.Skip(SourceId);

        cancellationToken.ThrowIfCancellationRequested();
        var extension = input.FileExtension ?? string.Empty;
        var contentType = properties.TryGetValue("ContentType", out var value) ? value as string : null;
        var format = extension is "eml" or "msg" or "pst" ? extension : contentType?.ToLowerInvariant() switch
        {
            "message/rfc822" => "eml",
            "application/vnd.ms-outlook" => "msg",
            "application/vnd.ms-outlook-pst" => "pst",
            _ => throw new EmailDecodeException(extension)
        };

        var bytes = await ReadBytesAsync(input, properties, format, cancellationToken).ConfigureAwait(false);
        input.Progress?.Report(new MediaProgress(0.5));
        using var stream = new MemoryStream(bytes, writable: false);
        var values = format == "pst"
            ? EmailMetadataReader.ReadStore(stream, cancellationToken)
            : EmailMetadataReader.ReadMessage(stream, format, cancellationToken);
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

        if (bytes.Length == 0)
            throw new EmailDecodeException(format);

        return bytes;
    }
}
