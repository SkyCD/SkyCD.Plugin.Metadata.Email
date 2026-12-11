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
        Assert.Equal(1, (values.GetValueOrDefault("ToCount") as int?));
        Assert.Equal(1, (values.GetValueOrDefault("CcCount") as int?));
        Assert.Equal(0, (values.GetValueOrDefault("BccCount") as int?));
        Assert.Equal(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero), (values.GetValueOrDefault("SentAt") as DateTimeOffset?));
        Assert.Contains("parent@example.test", (values.GetValueOrDefault("InReplyTo") as string));
        Assert.Equal(html, (values.GetValueOrDefault("HasHtmlBody") as bool?));
        Assert.Equal(body.Length, (values.GetValueOrDefault("BodyLength") as int?));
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
        Assert.Equal(2, (values.GetValueOrDefault("AttachmentCount") as int?));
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
        Assert.True((values.GetValueOrDefault("FolderCount") as int?) >= 2);
        Assert.Equal(2, (values.GetValueOrDefault("MessageCount") as int?));
        Assert.False((values.GetValueOrDefault("ScanIncomplete") as bool?));
        Assert.True((values.GetValueOrDefault("HasAttachments") as bool?));
        Assert.Equal(new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero), (values.GetValueOrDefault("EarliestReceivedAt") as DateTimeOffset?));
        Assert.Equal(new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero), (values.GetValueOrDefault("LatestReceivedAt") as DateTimeOffset?));
        Assert.Null(values.GetValueOrDefault("Subject"));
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
        Assert.Equal(2048, (values.GetValueOrDefault("MessageCount") as int?));
        Assert.True((values.GetValueOrDefault("ScanIncomplete") as bool?));
        Assert.Equal("ItemScanLimit", (values.GetValueOrDefault("StoreDiagnosticCode") as string));
        Assert.Null(values.GetValueOrDefault("HasAttachments"));
    }

    private static EmailDocument CreateMessage(string subject) => new()
    {
        Subject = subject
    };

    private static async Task<Dictionary<string, object>> CaptureAsync(string extension, byte[] bytes)
    {
        var plugin = new EmailMetadataPlugin(new RecordingTranslationRegistry());
        using var source = new ByteArrayMetadataStream(bytes);
        var name = "fixture" + extension;
        using var input = new MetadataGatheringInput(name, source);
        var properties = new Dictionary<string, object>();
        await plugin.GatherAsync(MetadataTarget.FilePath(name), properties, input, default);
        return properties;
    }
}
