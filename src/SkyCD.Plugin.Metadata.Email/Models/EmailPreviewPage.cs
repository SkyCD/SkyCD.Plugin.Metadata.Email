namespace SkyCD.Plugin.Metadata.Email.Models;

/// <summary>
/// The bounded leading page of a single message that the thumbnail renderer draws.
/// </summary>
/// <param name="Subject">The subject line, when the message carries one.</param>
/// <param name="From">The sender address, or the display name when there is no address.</param>
/// <param name="Date">The send or received date formatted invariantly, when the message records one.</param>
/// <param name="BodyExcerpt">The leading plain-text body excerpt; HTML bodies are converted to text.</param>
public sealed record EmailPreviewPage(string? Subject, string? From, string? Date, string? BodyExcerpt);