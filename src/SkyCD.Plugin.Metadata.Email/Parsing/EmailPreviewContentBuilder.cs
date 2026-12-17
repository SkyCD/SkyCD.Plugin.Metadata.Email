using System;
using System.Globalization;
using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using OfficeIMO.Email;
using SkyCD.Plugin.Metadata.Email.Models;

namespace SkyCD.Plugin.Metadata.Email.Parsing;

/// <summary>
/// Builds the bounded leading page of a single message: subject, sender, date and a plain-text body
/// excerpt. HTML bodies are converted to text by parsing; nothing is executed and no resource is fetched.
/// </summary>
internal static class EmailPreviewContentBuilder
{
    /// <summary>HTML markup is cut here before parsing; a first-page excerpt never needs more.</summary>
    private const int MaxHtmlCharacters = 256 * 1024;

    private static readonly HtmlParser Parser = new();

    private static readonly string[] SkippedElements =
        ["script", "style", "noscript", "template", "head", "title", "meta", "link"];

    private static readonly string[] BlockElements =
        ["p", "div", "br", "li", "ul", "ol", "h1", "h2", "h3", "h4", "h5", "h6",
         "tr", "table", "blockquote", "pre", "section", "article", "header", "footer", "hr"];

    internal static EmailPreviewPage? Build(EmailDocument message, EmailPreviewOptions options)
    {
        var subject = Trim(message.Subject);
        var from = Trim(message.From?.Address ?? message.From?.DisplayName);
        var date = message.Date ?? message.ReceivedDate;
        var body = BuildBodyExcerpt(message, options);
        if (subject is null && from is null && date is null && body is null)
            return null;

        return new EmailPreviewPage(
            subject,
            from,
            date is { } timestamp
                ? timestamp.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                : null,
            body);
    }

    private static string? BuildBodyExcerpt(EmailDocument message, EmailPreviewOptions options)
    {
        var text = message.Body.Text;
        if (string.IsNullOrWhiteSpace(text) && !string.IsNullOrEmpty(message.Body.Html))
            text = ConvertHtmlToText(message.Body.Html);
        if (string.IsNullOrWhiteSpace(text))
            return null;

        text = Normalize(text);
        return text.Length > options.MaxBodyExcerptCharacters ? text[..options.MaxBodyExcerptCharacters] : text;
    }

    private static string ConvertHtmlToText(string html)
    {
        if (html.Length > MaxHtmlCharacters)
            html = html[..MaxHtmlCharacters];

        IDocument document;
        try
        {
            document = Parser.ParseDocument(html);
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }

        var text = new StringBuilder();
        AppendText(document.Body ?? document.DocumentElement, text);
        return text.ToString();
    }

    private static void AppendText(INode? node, StringBuilder text)
    {
        switch (node)
        {
            case null:
                return;
            case IText value:
                text.Append(value.Text);
                return;
            case IElement element:
                var name = element.LocalName;
                if (Array.IndexOf(SkippedElements, name) >= 0)
                    return;

                var child = element.FirstChild;
                while (child is not null)
                {
                    AppendText(child, text);
                    child = child.NextSibling;
                }

                if (Array.IndexOf(BlockElements, name) >= 0)
                    text.Append('\n');
                return;
        }
    }

    /// <summary>Collapse whitespace runs and cap consecutive line breaks at two.</summary>
    private static string Normalize(string text)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var normalized = new StringBuilder(text.Length);
        var pendingBreaks = 0;
        foreach (var character in text)
        {
            if (character == '\n')
            {
                pendingBreaks++;
                continue;
            }

            if (character is ' ' or '\t')
            {
                FlushBreaks(normalized, pendingBreaks);
                pendingBreaks = 0;
                if (normalized.Length > 0 && normalized[^1] != ' ' && normalized[^1] != '\n')
                    normalized.Append(' ');
                continue;
            }

            FlushBreaks(normalized, pendingBreaks);
            pendingBreaks = 0;
            normalized.Append(character);
        }

        FlushBreaks(normalized, pendingBreaks);
        return normalized.ToString().Trim();
    }

    private static void FlushBreaks(StringBuilder normalized, int breaks)
    {
        for (var index = 0; index < Math.Min(breaks, 2); index++)
            normalized.Append('\n');
    }

    private static string? Trim(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}