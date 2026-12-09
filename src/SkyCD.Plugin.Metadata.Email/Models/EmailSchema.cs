using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Metadata.Email.Models;

internal static class EmailSchema
{
    public const string MessageFormat = nameof(MessageFormat);
    public const string Subject = nameof(Subject);
    public const string From = nameof(From);
    public const string MessageId = nameof(MessageId);
    public const string InReplyTo = nameof(InReplyTo);
    public const string AttachmentNames = nameof(AttachmentNames);
    public const string ConversationTopic = nameof(ConversationTopic);
    public const string StoreKind = nameof(StoreKind);
    public const string StoreDiagnosticCode = nameof(StoreDiagnosticCode);
    public const string ToCount = nameof(ToCount);
    public const string CcCount = nameof(CcCount);
    public const string BccCount = nameof(BccCount);
    public const string AttachmentCount = nameof(AttachmentCount);
    public const string BodyLength = nameof(BodyLength);
    public const string FolderCount = nameof(FolderCount);
    public const string MessageCount = nameof(MessageCount);
    public const string HasHtmlBody = nameof(HasHtmlBody);
    public const string ScanIncomplete = nameof(ScanIncomplete);
    public const string HasAttachments = nameof(HasAttachments);
    public const string Protected = nameof(Protected);
    public const string IsEncrypted = nameof(IsEncrypted);
    public const string SentAt = nameof(SentAt);
    public const string ReceivedAt = nameof(ReceivedAt);
    public const string EarliestReceivedAt = nameof(EarliestReceivedAt);
    public const string LatestReceivedAt = nameof(LatestReceivedAt);

    public static MediaDescriptor Descriptor { get; } = new(
        [".eml", ".msg", ".pst"],
        ["message/rfc822", "application/vnd.ms-outlook", "application/vnd.ms-outlook-pst"],
        new MediaMetadataSchema("skycd.email.metadata", 1,
        [
            new(MessageFormat),
            new(Subject),
            new(From),
            new(MessageId),
            new(InReplyTo),
            new(AttachmentNames),
            new(ConversationTopic),
            new(StoreKind),
            new(StoreDiagnosticCode),
            new(ToCount),
            new(CcCount),
            new(BccCount),
            new(AttachmentCount),
            new(BodyLength),
            new(FolderCount),
            new(MessageCount),
            new(HasHtmlBody),
            new(ScanIncomplete),
            new(HasAttachments),
            new(Protected),
            new(IsEncrypted),
            new(SentAt),
            new(ReceivedAt),
            new(EarliestReceivedAt),
            new(LatestReceivedAt),
        ]));
}
