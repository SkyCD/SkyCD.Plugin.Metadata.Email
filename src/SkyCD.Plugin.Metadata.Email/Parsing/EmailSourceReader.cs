using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.Email.Exceptions;
using SkyCD.SDK.Scanning.Metadata.Gathering;

namespace SkyCD.Plugin.Metadata.Email.Parsing;

/// <summary>Maps a mail source to its format name and reads it under the shared size bound.</summary>
internal static class EmailSourceReader
{
    internal const int MaxSourceBytes = 16 * 1024 * 1024;

    internal static string DetectFormat(string extension, string? contentType) =>
        extension is "eml" or "msg" or "pst" or "mbox" ? extension : contentType?.ToLowerInvariant() switch
        {
            "message/rfc822" => "eml",
            "application/vnd.ms-outlook" => "msg",
            "application/vnd.ms-outlook-pst" => "pst",
            "application/mbox" => "mbox",
            _ => throw new EmailDecodeException(extension)
        };

    internal static async Task<byte[]> ReadBytesAsync(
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