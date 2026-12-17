using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using OfficeIMO.Email;
using OfficeIMO.Email.Store;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Metadata.Email.Tests;

public sealed class EmailMetadataPluginTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CapturesEmlMetadata(bool html)
    {
        using var remote = new TcpListener(IPAddress.Loopback, 0);
        remote.Start();
        var port = ((IPEndPoint)remote.LocalEndpoint).Port;
        var body = html ? $"<img src=\"http://127.0.0.1:{port}/remote.png\"><p>Hello world</p>" : "Hello";
        var bytes = Encoding.ASCII.GetBytes(
            "From: Example <sender@example.test>\r\nTo: to@example.test\r\n" +
            "Cc: copy@example.test\r\nSubject: Example\r\nMessage-ID: <sample@example.test>\r\n" +
            "Date: Tue, 10 Mar 2026 12:00:00 +0000\r\nIn-Reply-To: <parent@example.test>\r\n" +
            $"Content-Type: text/{(html ? "html" : "plain")}; charset=utf-8\r\n\r\n{body}");
        var values = await CaptureAsync(".eml", bytes);
        Assert.Equal("EML", (values.GetValueOrDefault("MessageFormat") as string));
        Assert.Equal("Example", (values.GetValueOrDefault("Subject") as string));
        Assert.Equal("sender@example.test", (values.GetValueOrDefault("From") as string));
        Assert.Equal(1L, (values.GetValueOrDefault("ToCount") as long?));
        Assert.Equal(1L, (values.GetValueOrDefault("CcCount") as long?));
        Assert.Equal(0L, (values.GetValueOrDefault("BccCount") as long?));
        Assert.Equal(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero), (values.GetValueOrDefault("SentAt") as DateTimeOffset?));
        Assert.Contains("parent@example.test", (values.GetValueOrDefault("InReplyTo") as string));
        Assert.Equal(html, (values.GetValueOrDefault("HasHtmlBody") as bool?));
        Assert.Equal((long)body.Length, (values.GetValueOrDefault("BodyLength") as long?));
        Assert.Null(values.GetValueOrDefault("AttachmentNames"));
        Assert.Null(values.GetValueOrDefault("ReceivedAt"));
        Assert.Null(values.GetValueOrDefault("StoreKind"));
        Assert.False(remote.Pending());
    }

    [Fact]
    public async Task CapturesMsgAttachmentNamesWithoutReadingReferencedFiles()
    {
        var document = CreateMessage("Outlook message");
        document.Attachments.Add(new EmailAttachment { FileName = "invoice.txt", Content = "data"u8.ToArray() });
        document.Attachments.Add(new EmailAttachment { FileName = "linked.txt", LinkedPath = @"Z:\unavailable\private.txt" });
        var values = await CaptureAsync(".msg", document.ToBytes(EmailFileFormat.OutlookMsg));

        Assert.Equal("MSG", (values.GetValueOrDefault("MessageFormat") as string));
        Assert.Equal("Outlook message", (values.GetValueOrDefault("Subject") as string));
        Assert.Equal(2L, (values.GetValueOrDefault("AttachmentCount") as long?));
        Assert.Equal("invoice.txt, linked.txt", (values.GetValueOrDefault("AttachmentNames") as string));
    }

    [Fact]
    public async Task MsgSentAtRequiresClientSubmissionTime()
    {
        var creation = new DateTimeOffset(2026, 11, 20, 8, 30, 0, TimeSpan.Zero);
        var delivery = creation.AddDays(1);
        var submission = creation.AddHours(1);
        var document = CreateMessage("Outlook fixture");
        document.MapiWritePatch.Set(MapiKnownProperties.PidTag.CreationTime, creation);

        var creationOnly = await CaptureAsync(".msg", document.ToBytes(EmailFileFormat.OutlookMsg));
        Assert.Equal("Outlook fixture", (creationOnly.GetValueOrDefault("Subject") as string));
        Assert.Null(creationOnly.GetValueOrDefault("SentAt"));

        document.ReceivedDate = delivery;

        var withoutSubmission = await CaptureAsync(".msg", document.ToBytes(EmailFileFormat.OutlookMsg));
        Assert.Null(withoutSubmission.GetValueOrDefault("SentAt"));
        Assert.Equal(delivery, (withoutSubmission.GetValueOrDefault("ReceivedAt") as DateTimeOffset?));

        document.Date = submission;
        var withSubmission = await CaptureAsync(".msg", document.ToBytes(EmailFileFormat.OutlookMsg));
        Assert.Equal(submission, (withSubmission.GetValueOrDefault("SentAt") as DateTimeOffset?));
        Assert.Equal(delivery, (withSubmission.GetValueOrDefault("ReceivedAt") as DateTimeOffset?));
    }

    [Fact]
    public async Task CapturesPstMailboxFacts()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("mailbox.pst");

        using (var writer = EmailStorePstWriter.Create(path))
        {
            var inbox = writer.AddFolder("Inbox");
            var archive = writer.AddFolder("Archive");
            var first = CreateMessage("First");
            first.ReceivedDate = new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero);
            first.Attachments.Add(new EmailAttachment { FileName = "data.txt", Content = "data"u8.ToArray() });
            var last = CreateMessage("Last");
            last.ReceivedDate = first.ReceivedDate.Value.AddDays(7);
            writer.AddItem(inbox, first);
            writer.AddItem(archive, last);
            writer.Complete();
        }

        var values = await CaptureAsync(".pst", await File.ReadAllBytesAsync(path));
        Assert.Equal("PST", (values.GetValueOrDefault("StoreKind") as string));
        Assert.True((values.GetValueOrDefault("FolderCount") as long?) >= 2);
        Assert.Equal(2L, (values.GetValueOrDefault("MessageCount") as long?));
        Assert.False((values.GetValueOrDefault("ScanIncomplete") as bool?));
        Assert.True((values.GetValueOrDefault("HasAttachments") as bool?));
        Assert.Equal(new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero), (values.GetValueOrDefault("EarliestReceivedAt") as DateTimeOffset?));
        Assert.Equal(new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero), (values.GetValueOrDefault("LatestReceivedAt") as DateTimeOffset?));
        Assert.Null(values.GetValueOrDefault("Subject"));
    }

    [Fact]
    public async Task PublishesOnlyPropertyTypesTheHostInfers()
    {
        var eml = Encoding.ASCII.GetBytes(
            "From: Example <sender@example.test>\r\nTo: to@example.test\r\n" +
            "Subject: Typed\r\nMessage-ID: <typed@example.test>\r\n" +
            "Date: Tue, 10 Mar 2026 12:00:00 +0000\r\n" +
            "Content-Type: text/plain; charset=utf-8\r\n\r\nBody");

        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("typed.pst");
        using (var writer = EmailStorePstWriter.Create(path))
        {
            var inbox = writer.AddFolder("Inbox");
            var stored = CreateMessage("Stored");
            stored.ReceivedDate = new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero);
            stored.Attachments.Add(new EmailAttachment { FileName = "data.txt", Content = "data"u8.ToArray() });
            writer.AddItem(inbox, stored);
            writer.Complete();
        }

        var published = new List<KeyValuePair<string, object>>(await CaptureAsync(".eml", eml));
        published.AddRange(await CaptureAsync(".pst", await File.ReadAllBytesAsync(path)));
        Assert.Contains(published, pair => pair.Key == "ToCount");
        Assert.Contains(published, pair => pair.Key == "MessageCount");
        Assert.All(published, pair => Assert.True(
            pair.Value is string or long or double or bool or DateTimeOffset or byte[],
            $"{pair.Key} published {pair.Value?.GetType().Name ?? "null"}, which the host cannot infer."));
    }

    [Fact]
    public async Task ProtectedPstReportsTheLibraryConditionWithoutPublishingMailboxFacts()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "protected.pst");
        var values = await CaptureAsync(".pst", await File.ReadAllBytesAsync(path));

        Assert.Equal("PST", (values.GetValueOrDefault("StoreKind") as string));
        Assert.True((values.GetValueOrDefault("Protected") as bool?));
        Assert.True((values.GetValueOrDefault("ScanIncomplete") as bool?));
        Assert.Equal(nameof(EmailStorePasswordException), (values.GetValueOrDefault("StoreDiagnosticCode") as string));
        Assert.Null(values.GetValueOrDefault("IsEncrypted"));
        Assert.Null(values.GetValueOrDefault("FolderCount"));
        Assert.Null(values.GetValueOrDefault("MessageCount"));
    }

    [Fact]
    public async Task UnsupportedPstEncryptionReportsProtectedState()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "protected.pst");
        var bytes = await File.ReadAllBytesAsync(path);
        // The Unicode PST header stores bCryptMethod at offset 513.
        bytes[513] = 3;
        var values = await CaptureAsync(".pst", bytes);

        Assert.True((values.GetValueOrDefault("IsEncrypted") as bool?));
        Assert.True((values.GetValueOrDefault("Protected") as bool?));
        Assert.True((values.GetValueOrDefault("ScanIncomplete") as bool?));
        Assert.Equal("UnsupportedPstEncryptionMethod", (values.GetValueOrDefault("StoreDiagnosticCode") as string));
        Assert.Null(values.GetValueOrDefault("MessageCount"));
    }

    [Fact]
    public async Task PstWithMoreThanTheScanLimitReportsPartialCounts()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("large.pst");

        using (var writer = EmailStorePstWriter.Create(path))
        {
            var inbox = writer.AddFolder("Inbox");
            var document = CreateMessage("Synthetic message");
            for (var index = 0; index < 2049; index++)
            {
                writer.AddItem(inbox, document);
            }

            writer.Complete();
        }

        var values = await CaptureAsync(".pst", await File.ReadAllBytesAsync(path));
        Assert.Equal(2048L, (values.GetValueOrDefault("MessageCount") as long?));
        Assert.True((values.GetValueOrDefault("ScanIncomplete") as bool?));
        Assert.Equal("ItemScanLimit", (values.GetValueOrDefault("StoreDiagnosticCode") as string));
        Assert.Null(values.GetValueOrDefault("HasAttachments"));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public async Task CapturesMboxMailboxFacts(string ending)
    {
        var first = MboxMessage("First", "Sat Jan 03 00:00:00 2026",
            "Received: from example.test; Sun, 04 Jan 2026 01:00:00 +0000\n" +
            "Content-Type: multipart/mixed; boundary=parts\n\n" +
            "--parts\nContent-Type: text/plain\n\nPrivate body\n>From escaped\n>>From nested\n" +
            "--parts\nContent-Type: application/octet-stream\n" +
            "Content-Disposition: attachment; filename=private.txt\n" +
            "Content-Transfer-Encoding: base64\n\nZGF0YQ==\n--parts--\n");
        var last = MboxMessage("Last", "Sat Jan 10 00:00:00 2026");
        var values = await CaptureAsync(".MBOX", Encoding.ASCII.GetBytes((first + last).Replace("\n", ending)));

        Assert.Equal("mbox", values.GetValueOrDefault("StoreKind"));
        Assert.Equal(1L, values.GetValueOrDefault("FolderCount"));
        Assert.Equal(2L, values.GetValueOrDefault("MessageCount"));
        Assert.Equal(false, values.GetValueOrDefault("ScanIncomplete"));
        Assert.Equal(true, values.GetValueOrDefault("HasAttachments"));
        Assert.Equal(new DateTimeOffset(2026, 1, 4, 1, 0, 0, TimeSpan.Zero), values.GetValueOrDefault("EarliestReceivedAt"));
        Assert.Equal(new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero), values.GetValueOrDefault("LatestReceivedAt"));
        Assert.Null(values.GetValueOrDefault("StoreDiagnosticCode"));
        Assert.All(values.Keys, key => Assert.Contains(key, new[]
        {
            "StoreKind", "FolderCount", "MessageCount", "ScanIncomplete", "HasAttachments",
            "EarliestReceivedAt", "LatestReceivedAt"
        }));
    }

    [Fact]
    public async Task RecognizesMboxContentType()
    {
        var values = await CaptureAsync(".data", Encoding.ASCII.GetBytes(MboxMessage("Typed", "not-a-date")), "application/mbox");
        Assert.Equal("mbox", values.GetValueOrDefault("StoreKind"));
        Assert.Equal(1L, values.GetValueOrDefault("MessageCount"));
        Assert.Equal(false, values.GetValueOrDefault("HasAttachments"));
        Assert.Equal(false, values.GetValueOrDefault("ScanIncomplete"));
        Assert.Null(values.GetValueOrDefault("EarliestReceivedAt"));
        Assert.Null(values.GetValueOrDefault("LatestReceivedAt"));
    }

    [Theory]
    [InlineData(2048, false)]
    [InlineData(2049, true)]
    public async Task MboxStopsAtMessageScanLimit(int messages, bool incomplete)
    {
        var mailbox = string.Concat(Enumerable.Repeat(MboxMessage("Synthetic", "Sat Jan 03 00:00:00 2026"), messages));
        var values = await CaptureAsync(".mbox", Encoding.ASCII.GetBytes(mailbox));
        Assert.Equal(2048L, values.GetValueOrDefault("MessageCount"));
        Assert.Equal(incomplete, values.GetValueOrDefault("ScanIncomplete"));
        Assert.Equal(incomplete ? "ItemScanLimit" : null, values.GetValueOrDefault("StoreDiagnosticCode"));
        Assert.Equal(incomplete ? null : (object)false, values.GetValueOrDefault("HasAttachments"));
    }

    [Fact]
    public async Task EmptyMboxIsAnEmptyMailbox()
    {
        var values = await CaptureAsync(".mbox", []);
        Assert.Equal("mbox", values.GetValueOrDefault("StoreKind"));
        Assert.Equal(0L, values.GetValueOrDefault("MessageCount"));
        Assert.Equal(1L, values.GetValueOrDefault("FolderCount"));
        Assert.Equal(false, values.GetValueOrDefault("ScanIncomplete"));
        Assert.Equal(false, values.GetValueOrDefault("HasAttachments"));
        Assert.Null(values.GetValueOrDefault("Protected"));
        Assert.Null(values.GetValueOrDefault("IsEncrypted"));
        Assert.Null(values.GetValueOrDefault("EarliestReceivedAt"));
    }

    [Theory]
    [InlineData("not a mailbox", 0L)]
    [InlineData("Subject: missing envelope\n\nBody", 0L)]
    [InlineData("\nFrom sender@example.test Sat Jan 03 00:00:00 2026\nSubject: misplaced\n\nBody", 0L)]
    [InlineData("From sender@example.test Sat Jan 03 00:00:00 2026\nHeaderless body", 1L)]
    [InlineData("From sender@example.test Sat Jan 03 00:00:00 2026\n", 1L)]
    public async Task MalformedMboxReportsPartialScan(string mailbox, long messages)
    {
        var values = await CaptureAsync(".mbox", Encoding.ASCII.GetBytes(mailbox));
        Assert.Equal(messages, values.GetValueOrDefault("MessageCount"));
        Assert.Equal(true, values.GetValueOrDefault("ScanIncomplete"));
        Assert.NotNull(values.GetValueOrDefault("StoreDiagnosticCode"));
        Assert.Null(values.GetValueOrDefault("HasAttachments"));
        Assert.Null(values.GetValueOrDefault("Protected"));
        Assert.Null(values.GetValueOrDefault("IsEncrypted"));
    }

    [Fact]
    public async Task TruncatedMboxRetainsEarlierMessageFacts()
    {
        var mailbox = MboxMessage("Complete", "Sat Jan 03 00:00:00 2026") +
            MboxMessage("Truncated", "Sat Jan 10 00:00:00 2026",
                "Content-Type: multipart/mixed; boundary=parts\n\n" +
                "--parts\nContent-Type: text/plain\n\nUnfinished body\n");
        var values = await CaptureAsync(".mbox", Encoding.ASCII.GetBytes(mailbox));
        Assert.Equal(2L, values.GetValueOrDefault("MessageCount"));
        Assert.Equal(true, values.GetValueOrDefault("ScanIncomplete"));
        Assert.NotNull(values.GetValueOrDefault("StoreDiagnosticCode"));
        Assert.Equal(new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero), values.GetValueOrDefault("EarliestReceivedAt"));
        Assert.Null(values.GetValueOrDefault("HasAttachments"));
    }

    [Fact]
    public async Task MboxDecodedPropertyLimitReportsPartialScan()
    {
        var mailbox = MboxMessage("Complete", "Sat Jan 03 00:00:00 2026") +
            MboxMessage("Large", "Sat Jan 10 00:00:00 2026", "\n" + new string('x', 1024 * 1024 + 1));
        var values = await CaptureAsync(".mbox", Encoding.ASCII.GetBytes(mailbox));
        Assert.Equal(true, values.GetValueOrDefault("ScanIncomplete"));
        Assert.NotNull(values.GetValueOrDefault("StoreDiagnosticCode"));
        Assert.True((long)values["MessageCount"] >= 1);
    }

    [Fact]
    public async Task PartialMboxStillReportsDetectedAttachments()
    {
        var mailbox = MboxMessage("Attachment", "Sat Jan 03 00:00:00 2026",
            "Content-Type: application/octet-stream\n" +
            "Content-Disposition: attachment; filename=private.txt\n\nPrivate content\n") +
            "From sender@example.test Sat Jan 10 00:00:00 2026\n";
        var values = await CaptureAsync(".mbox", Encoding.ASCII.GetBytes(mailbox));
        Assert.Equal(2L, values.GetValueOrDefault("MessageCount"));
        Assert.Equal(true, values.GetValueOrDefault("ScanIncomplete"));
        Assert.Equal(true, values.GetValueOrDefault("HasAttachments"));
        Assert.Null(values.GetValueOrDefault("AttachmentNames"));
        Assert.Null(values.GetValueOrDefault("BodyLength"));
    }

    [Theory]
    [InlineData(".eml")]
    [InlineData(".msg")]
    [InlineData(".pst")]
    public async Task EmptyExistingFormatsRemainUnreadable(string extension)
    {
        var exception = await Record.ExceptionAsync(() => CaptureAsync(extension, []));
        Assert.NotNull(exception);
        Assert.Equal("EmailDecodeException", exception.GetType().Name);
    }

    [Fact]
    public async Task MboxAboveSourceLimitIsRefused()
    {
        var exception = await Record.ExceptionAsync(() =>
            CaptureAsync(".mbox", new byte[16 * 1024 * 1024 + 1]));
        Assert.NotNull(exception);
        Assert.Equal("EmailSourceTooLargeException", exception.GetType().Name);
    }

    private static string MboxMessage(string subject, string envelopeDate, string content = "\nBody\n") =>
        $"From sender@example.test {envelopeDate}\nFrom: sender@example.test\nSubject: {subject}\n{content}";

    private static EmailDocument CreateMessage(string subject) => new()
    {
        Subject = subject
    };

    private static async Task<Dictionary<string, object>> CaptureAsync(string extension, byte[] bytes, string? contentType = null)
    {
        var plugin = new EmailMetadataPlugin(new RecordingTranslationService());
        using var source = new ByteArrayMetadataStream(bytes);
        var name = "fixture" + extension;
        using var input = new MetadataGatheringInput(name, source) { MimeType = contentType };
        var properties = new Dictionary<string, object>();
        Assert.True(plugin.IsSupported(input));
        await plugin.GatherAsync(MetadataTarget.FilePath(name), properties, input, default);
        return properties;
    }
}
