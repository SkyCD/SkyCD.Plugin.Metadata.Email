using System.Collections.Generic;
using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OfficeIMO.Email;
using SkiaSharp;
using SkyCD.SDK.Capabilities.Media;
using SkyCD.SDK.Properties;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.Plugin.Metadata.Email.Export;
using SkyCD.Plugin.Metadata.Email.Models;

namespace SkyCD.Plugin.Metadata.Email.Tests;

public sealed class EmailPreviewPluginTests
{
    private static readonly byte[] PngMarker = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Fact]
    public async Task PlainMessage_RendersABoundedPngThumbnail()
    {
        var bytes = Eml("Weekly report", "sender@example.test", "Tue, 10 Mar 2026 12:00:00 +0000",
            "text/plain", "Hello world");
        var plugin = new EmailPreviewPlugin(new EmailPreviewOptions(maxThumbnailDimension: 320));

        var properties = await CaptureAsync(".eml", bytes, plugin);

        var png = Assert.IsType<byte[]>(properties.GetValueOrDefault(KnownPropertyKeys.Thumbnail));
        Assert.Equal(PngMarker, png[..8]);
        using var bitmap = SKBitmap.Decode(png);
        Assert.NotNull(bitmap);
        Assert.Equal(320, bitmap.Width);
        Assert.InRange(bitmap.Height, 321, 640);

        // The render is the only published value; the body text itself is never stored.
        Assert.Single(properties);
    }

    [Fact]
    public async Task SubjectSenderAndDateReachTheRenderer()
    {
        var bytes = Eml("Weekly report", "sender@example.test", "Tue, 10 Mar 2026 12:00:00 +0000",
            "text/plain", "Hello world");
        var renderer = new StubRenderer(available: true, image: PngMarker);

        await CaptureAsync(".eml", bytes, new EmailPreviewPlugin(EmailPreviewOptions.Default, renderer));

        var page = renderer.Page;
        Assert.NotNull(page);
        Assert.Equal("Weekly report", page.Subject);
        Assert.Equal("sender@example.test", page.From);
        Assert.Equal("2026-03-10 12:00", page.Date);
        Assert.Equal("Hello world", page.BodyExcerpt);
        Assert.Equal(EmailPreviewOptions.Default.MaxThumbnailDimension, renderer.MaxDimension);
    }

    [Fact]
    public async Task HtmlMessage_BecomesInertTextWithoutFetchingRemoteResources()
    {
        using var remote = new TcpListener(IPAddress.Loopback, 0);
        remote.Start();
        var port = ((IPEndPoint)remote.LocalEndpoint).Port;
        var body = "<html><body><script>alert('x')</script><p>Hello world</p>" +
                   $"<img src=\"http://127.0.0.1:{port}/remote.png\"></body></html>";
        var bytes = Eml("Html", "sender@example.test", "Tue, 10 Mar 2026 12:00:00 +0000", "text/html", body);
        var renderer = new StubRenderer(available: true, image: PngMarker);

        var properties = await CaptureAsync(".eml", bytes,
            new EmailPreviewPlugin(EmailPreviewOptions.Default, renderer));

        Assert.IsType<byte[]>(properties.GetValueOrDefault(KnownPropertyKeys.Thumbnail));
        var excerpt = renderer.Page!.BodyExcerpt ?? string.Empty;
        Assert.Contains("Hello world", excerpt, StringComparison.Ordinal);
        Assert.DoesNotContain("alert", excerpt, StringComparison.Ordinal);
        Assert.DoesNotContain('<', excerpt);
        Assert.DoesNotContain("127.0.0.1", excerpt, StringComparison.Ordinal);
        Assert.False(remote.Pending());
    }

    [Fact]
    public async Task MalformedHtmlBody_DegradesToATextPreview()
    {
        var bytes = Eml("Broken", "sender@example.test", "Tue, 10 Mar 2026 12:00:00 +0000",
            "text/html", "<p>unclosed <div>text &amp; more <b>bold");
        var renderer = new StubRenderer(available: true, image: PngMarker);

        var properties = await CaptureAsync(".eml", bytes,
            new EmailPreviewPlugin(EmailPreviewOptions.Default, renderer));

        Assert.IsType<byte[]>(properties.GetValueOrDefault(KnownPropertyKeys.Thumbnail));
        Assert.Contains("text", renderer.Page!.BodyExcerpt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MsgMessage_RendersAPreview()
    {
        var document = new EmailDocument
        {
            Subject = "Outlook message",
            From = new EmailAddress("sender@example.test", "Sender", null),
            Date = new DateTimeOffset(2026, 11, 20, 8, 30, 0, TimeSpan.Zero)
        };
        document.Body.Text = "Plain outlook body";

        var properties = await CaptureAsync(".msg", document.ToBytes(EmailFileFormat.OutlookMsg),
            new EmailPreviewPlugin(new EmailPreviewOptions(maxThumbnailDimension: 320)));

        var png = Assert.IsType<byte[]>(properties.GetValueOrDefault(KnownPropertyKeys.Thumbnail));
        using var bitmap = SKBitmap.Decode(png);
        Assert.NotNull(bitmap);
        Assert.Equal(320, bitmap.Width);
    }

    [Theory]
    [InlineData(".pst", null)]
    [InlineData(".mbox", null)]
    [InlineData(".data", "application/mbox")]
    [InlineData(".data", "application/vnd.ms-outlook-pst")]
    public async Task MailboxesStayMetadataOnly(string extension, string? contentType)
    {
        using var source = new ByteArrayMetadataStream(Encoding.ASCII.GetBytes("mailbox bytes"));
        var name = "fixture" + extension;
        using var input = new MetadataGatheringInput(name, source) { MimeType = contentType };
        Assert.False(new EmailPreviewPlugin().IsSupported(input));

        var properties = new Dictionary<string, object>();
        var result = await new EmailPreviewPlugin()
            .GatherAsync(MetadataTarget.FilePath(name), properties, input, default);

        Assert.True(result.Skipped);
        Assert.Empty(properties);
        Assert.Equal(0, source.ChargedBytes);
    }

    [Fact]
    public async Task BodyExcerptIsBoundedByTheConfiguredLimit()
    {
        var bytes = Eml("Bounded", "sender@example.test", "Tue, 10 Mar 2026 12:00:00 +0000",
            "text/plain", new string('w', 50_000));
        var renderer = new StubRenderer(available: true, image: PngMarker);

        await CaptureAsync(".eml", bytes,
            new EmailPreviewPlugin(new EmailPreviewOptions(maxBodyExcerptCharacters: 120), renderer));

        Assert.Equal(120, renderer.Page!.BodyExcerpt!.Length);
    }

    [Fact]
    public async Task RendererWithoutAnImage_ProducesNoPreview()
    {
        var bytes = Eml("No image", "sender@example.test", "Tue, 10 Mar 2026 12:00:00 +0000",
            "text/plain", "Hello world");
        var renderer = new StubRenderer(available: true, image: null);

        var (result, properties) = await CaptureWithResultAsync(".eml", bytes,
            new EmailPreviewPlugin(EmailPreviewOptions.Default, renderer));

        Assert.True(result.Skipped);
        Assert.Empty(properties);
        Assert.Equal(1, renderer.CallCount);
    }

    [Fact]
    public async Task MessageWithoutAnyDrawnContent_ProducesNoPreview()
    {
        // The headers keep the file decodable, but nothing is left to draw.
        var bytes = Encoding.ASCII.GetBytes("Message-ID: <empty@example.test>\r\n\r\n");
        var renderer = new StubRenderer(available: true, image: PngMarker);

        var (result, properties) = await CaptureWithResultAsync(".eml", bytes,
            new EmailPreviewPlugin(EmailPreviewOptions.Default, renderer));

        Assert.True(result.Skipped);
        Assert.Empty(properties);
        Assert.Equal(0, renderer.CallCount);
    }

    [Fact]
    public async Task AboveSourceLimitIsRefused()
    {
        var exception = await Record.ExceptionAsync(() =>
            CaptureAsync(".eml", new byte[16 * 1024 * 1024 + 1], new EmailPreviewPlugin()));

        Assert.NotNull(exception);
        Assert.Equal("EmailSourceTooLargeException", exception.GetType().Name);
    }

    [Fact]
    public async Task CancelledToken_StopsBeforeReadingTheSource()
    {
        var bytes = Eml("Cancelled", "sender@example.test", "Tue, 10 Mar 2026 12:00:00 +0000",
            "text/plain", "Hello world");
        using var source = new ByteArrayMetadataStream(bytes);
        var name = "fixture.eml";
        using var input = new MetadataGatheringInput(name, source);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new EmailPreviewPlugin()
            .GatherAsync(MetadataTarget.FilePath(name), new Dictionary<string, object>(), input, cancelled.Token));

        Assert.Equal(0, source.ChargedBytes);
    }

    private static byte[] Eml(string subject, string from, string date, string contentType, string body) =>
        Encoding.ASCII.GetBytes(
            $"From: Example <{from}>\r\nTo: to@example.test\r\nSubject: {subject}\r\nDate: {date}\r\n" +
            $"Content-Type: {contentType}; charset=utf-8\r\n\r\n{body}");

    private static async Task<Dictionary<string, object>> CaptureAsync(string extension, byte[] bytes,
        EmailPreviewPlugin plugin)
    {
        var (result, properties) = await CaptureWithResultAsync(extension, bytes, plugin);
        Assert.False(result.Skipped);
        return properties;
    }

    private static async Task<(MetadataGatheringResult Result, Dictionary<string, object> Properties)>
        CaptureWithResultAsync(string extension, byte[] bytes, EmailPreviewPlugin plugin)
    {
        using var source = new ByteArrayMetadataStream(bytes);
        var name = "fixture" + extension;
        using var input = new MetadataGatheringInput(name, source);
        var properties = new Dictionary<string, object>();
        Assert.True(plugin.IsSupported(input));
        var result = await plugin.GatherAsync(MetadataTarget.FilePath(name), properties, input, default);
        return (result, properties);
    }

    private sealed class StubRenderer(bool available, byte[]? image) : IEmailThumbnailRenderer
    {
        public bool IsAvailable => available;

        public int CallCount { get; private set; }

        public EmailPreviewPage? Page { get; private set; }

        public int MaxDimension { get; private set; }

        public Task<byte[]?> RenderAsync(EmailPreviewPage page, int maxDimension, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            Page = page;
            MaxDimension = maxDimension;
            return Task.FromResult(image);
        }
    }
}