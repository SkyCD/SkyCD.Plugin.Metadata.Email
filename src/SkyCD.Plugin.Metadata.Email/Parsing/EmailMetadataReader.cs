using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using OfficeIMO.Email;
using OfficeIMO.Email.Store;
using SkyCD.Plugin.Metadata.Email.Exceptions;
using SkyCD.Plugin.Metadata.Email.Models;
using SkyCD.SDK.Capabilities.Media;
using static SkyCD.Plugin.Metadata.Email.Models.EmailSchema;

namespace SkyCD.Plugin.Metadata.Email.Parsing;

internal static class EmailMetadataReader
{
    private const int MaxScannedItems = 2048;
    private const int MaxTextLength = 1024;

    private static readonly EmailDocumentReader MessageReader = new(new EmailReaderOptions(
        maxInputBytes: EmailSourceReader.MaxSourceBytes, includeAttachmentContent: false,
        includeEmbeddedMessages: false, preserveRawSource: false, maxDecodedPropertyBytes: 8 * 1024 * 1024));

    private static readonly EmailStoreReaderOptions StoreOptions = new(
        maxInputBytes: EmailSourceReader.MaxSourceBytes, retainAttachmentContent: false,
        maxFolderCount: 4096, maxDecodedPropertyBytesPerItem: 1024 * 1024,
        maxDecodedTableBytes: 16 * 1024 * 1024);

    public static IReadOnlyDictionary<string, object> ReadMessage(Stream stream, string format, CancellationToken token)
    {
        using var result = MessageReader.ReadDocument(stream, "message." + format, token);
        var message = result.Document;
        ValidateMessage(result, format);
        var expected = format == "msg" ? EmailFileFormat.OutlookMsg : EmailFileFormat.Eml;

        var values = new Dictionary<string, object>
        {
            [MessageFormat] = format.ToUpperInvariant(),
            // The host infers a value type only from string, long, double, bool, DateTimeOffset and byte[],
            // so counts are published as Int64 instead of the Int32 that the sources return.
            [ToCount] = (long)message.Recipients.Count(r => r.Kind == EmailRecipientKind.To),
            [CcCount] = (long)message.Recipients.Count(r => r.Kind == EmailRecipientKind.Cc),
            [BccCount] = (long)message.Recipients.Count(r => r.Kind == EmailRecipientKind.Bcc),
            [AttachmentCount] = (long)message.Attachments.Count,
            [HasHtmlBody] = !string.IsNullOrEmpty(message.Body.Html)
        };
        AddText(values, Subject, message.Subject);
        AddText(values, From, message.From?.Address ?? message.From?.DisplayName);
        AddText(values, MessageId, message.MessageId);
        AddText(values, InReplyTo, message.MessageMetadata?.InReplyToId);
        AddText(values, ConversationTopic, message.MessageMetadata?.ConversationTopic);
        AddText(values, AttachmentNames, string.Join(", ", message.Attachments.Select(a => a.FileName ?? string.Empty)
            .Where(name => !string.IsNullOrWhiteSpace(name)).Take(16)
            .Select(name => name[..Math.Min(name.Length, 128)])));
        // OfficeIMO falls back to the MSG creation time when projecting Date.
        AddTimestamp(values, SentAt, expected == EmailFileFormat.OutlookMsg
            ? message.Mapi.GetNullableValue(MapiKnownProperties.PidTag.ClientSubmitTime)
            : message.Date);
        AddTimestamp(values, ReceivedAt, message.ReceivedDate);

        if ((message.Body.Text ?? message.Body.Html ?? message.Body.Rtf) is { } body)
        {
            values[BodyLength] = (long)body.Length;
        }

        return values;
    }

    /// <summary>
    /// Reads a single message and builds the bounded leading page for the preview render, or null when the
    /// message carries nothing to draw. Applies the same decode validation as <see cref="ReadMessage"/>.
    /// </summary>
    public static EmailPreviewPage? ReadPreviewPage(Stream stream, string format, EmailPreviewOptions options, CancellationToken token)
    {
        using var result = MessageReader.ReadDocument(stream, "message." + format, token);
        ValidateMessage(result, format);
        return EmailPreviewContentBuilder.Build(result.Document, options);
    }

    private static void ValidateMessage(EmailReadResult result, string format)
    {
        var message = result.Document;
        var expected = format == "msg" ? EmailFileFormat.OutlookMsg : EmailFileFormat.Eml;
        if (result.HasErrors || message.Format != expected ||
            (expected == EmailFileFormat.Eml && message.Headers.Count == 0))
        {
            throw new EmailDecodeException(format);
        }
    }

    public static IReadOnlyDictionary<string, object> ReadMbox(Stream stream, CancellationToken token)
    {
        var reader = new EmailMailboxReader(new EmailMailboxReaderOptions(
            maxMailboxBytes: EmailSourceReader.MaxSourceBytes,
            messageOptions: new EmailReaderOptions(maxInputBytes: EmailSourceReader.MaxSourceBytes,
                includeAttachmentContent: false, includeEmbeddedMessages: false, preserveRawSource: false,
                maxDecodedPropertyBytes: 1024 * 1024),
            maxMessageCount: MaxScannedItems));
        var values = new Dictionary<string, object> { [StoreKind] = "mbox", [FolderCount] = 1L };
        var count = 0;
        var hasAttachments = false;
        DateTimeOffset? earliest = null;
        DateTimeOffset? latest = null;
        string? diagnostic = null;
        try
        {
            foreach (var result in reader.ReadEntries(stream, token))
            {
                token.ThrowIfCancellationRequested();
                count++;
                var message = result.Entry.Document;
                var warning = result.Diagnostics.FirstOrDefault(d => d.Severity != EmailDiagnosticSeverity.Information);
                diagnostic ??= warning?.Code;
                if (message.Headers.Count == 0)
                {
                    diagnostic ??= "EMAIL_MBOX_MESSAGE_HEADERS_MISSING";
                }

                hasAttachments |= message.Attachments.Count > 0;
                if ((message.ReceivedDate ?? result.Entry.EnvelopeDate) is { } received)
                {
                    earliest = earliest is null || received < earliest ? received : earliest;
                    latest = latest is null || received > latest ? received : latest;
                }
            }
        }
        catch (EmailLimitExceededException exception)
        {
            diagnostic = exception.LimitName == nameof(EmailMailboxReaderOptions.MaxMessageCount)
                ? "ItemScanLimit" : exception.LimitName;
        }
        catch (InvalidDataException exception)
        {
            diagnostic ??= exception.Message.StartsWith("EMAIL_MBOX_ENVELOPE_MISSING:", StringComparison.Ordinal)
                ? "EMAIL_MBOX_ENVELOPE_MISSING" : nameof(InvalidDataException);
        }

        values[MessageCount] = (long)count;
        values[ScanIncomplete] = diagnostic is not null;
        AddText(values, StoreDiagnosticCode, diagnostic);
        if (hasAttachments || diagnostic is null)
        {
            values[HasAttachments] = hasAttachments;
        }

        AddTimestamp(values, EarliestReceivedAt, earliest);
        AddTimestamp(values, LatestReceivedAt, latest);
        return values;
    }

    public static IReadOnlyDictionary<string, object> ReadStore(Stream stream, CancellationToken token)
    {
        var values = new Dictionary<string, object> { [StoreKind] = "PST" };
        EmailStoreSession session;
        try
        {
            session = EmailStoreSession.Open(stream, "mailbox.pst", StoreOptions, leaveOpen: true, cancellationToken: token);
        }
        catch (EmailStorePasswordException exception)
        {
            values[Protected] = true;
            values[ScanIncomplete] = true;
            AddText(values, StoreDiagnosticCode, exception.GetType().Name);
            return values;
        }
        catch (NotSupportedException exception) when (
            exception.Message.StartsWith("Unsupported PST/OST encryption method ", StringComparison.Ordinal))
        {
            // OfficeIMO 3.6.2 exposes this condition as a NotSupportedException without a diagnostic code.
            values[IsEncrypted] = true;
            values[Protected] = true;
            values[ScanIncomplete] = true;
            AddText(values, StoreDiagnosticCode, "UnsupportedPstEncryptionMethod");
            return values;
        }

        using (session)
        {
            if (session.Format != EmailStoreFormat.Pst)
            {
                throw new EmailDecodeException("pst");
            }

            values[Protected] = false;
            values[FolderCount] = (long)session.Folders.Count;
            AddStoreSummary(session, values, token);
        }

        return values;
    }

    private static void AddStoreSummary(EmailStoreSession session, IDictionary<string, object> values, CancellationToken token)
    {
        var count = 0;
        var incomplete = false;
        var hasAttachments = false;
        var attachmentStateKnown = true;
        DateTimeOffset? earliest = null;
        DateTimeOffset? latest = null;
        string? diagnostic = null;
        try
        {
            foreach (var item in session.EnumerateItems(new EmailStoreEnumerationOptions(maxItems: MaxScannedItems + 1), token))
            {
                token.ThrowIfCancellationRequested();
                if (count == MaxScannedItems)
                {
                    incomplete = true;
                    diagnostic = "ItemScanLimit";
                    break;
                }

                var summary = session.ReadSummary(item, token);
                count++;
                hasAttachments |= summary.HasAttachments == true;
                attachmentStateKnown &= summary.HasAttachments.HasValue;

                if (summary.ReceivedAt is { } received)
                {
                    earliest = earliest is null || received < earliest ? received : earliest;
                    latest = latest is null || received > latest ? received : latest;
                }
            }
        }
        catch (EmailStoreLimitExceededException exception)
        {
            incomplete = true;
            diagnostic = exception.LimitName;
        }

        var warning = session.Diagnostics.FirstOrDefault(d => d.Severity != EmailStoreDiagnosticSeverity.Information);
        incomplete |= warning is not null;
        AddText(values, StoreDiagnosticCode, warning?.Code ?? diagnostic);
        values[MessageCount] = (long)count;
        values[ScanIncomplete] = incomplete;
        if (hasAttachments || (!incomplete && attachmentStateKnown))
        {
            values[HasAttachments] = hasAttachments;
        }

        AddTimestamp(values, EarliestReceivedAt, earliest);
        AddTimestamp(values, LatestReceivedAt, latest);
    }

    private static void AddText(IDictionary<string, object> values, string key, string? text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            text = text.Trim();
            values[key] = text[..Math.Min(text.Length, MaxTextLength)];
        }
    }

    private static void AddTimestamp(IDictionary<string, object> values, string key, DateTimeOffset? date)
    {
        if (date is { } timestamp)
        {
            values[key] = timestamp;
        }
    }
}
