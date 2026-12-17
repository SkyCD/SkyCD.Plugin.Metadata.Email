[![License](https://img.shields.io/github/license/SkyCD/SkyCD.Plugin.Metadata.Email?style=flat-square)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/SkyCD/SkyCD.Plugin.Metadata.Email?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Email/releases)
[![Build status](https://img.shields.io/github/actions/workflow/status/SkyCD/SkyCD.Plugin.Metadata.Email/nuget.yml?branch=main&style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Email/actions/workflows/nuget.yml?branch=main)
[![Downloads](https://img.shields.io/github/downloads/SkyCD/SkyCD.Plugin.Metadata.Email/total?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Email/releases)
[![SkyCD v3.0+](https://img.shields.io/badge/SkyCD-v3.0%2B-blue?style=flat-square)](https://github.com/SkyCD/SkyCD/releases)

# Email Metadata

Email Metadata reads the facts that saved mail messages carry and adds them to the SkyCD entry for each file, so you can search and sort a collection of saved messages without opening them one by one. It reads `.eml` messages, plus the `.msg` single message and `.pst` mailbox files that [Outlook](https://www.microsoft.com/en-us/microsoft-365/outlook) writes, and `.mbox` mailboxes. Single `.eml` and `.msg` files also get a preview image of the message's leading page. It only reads: it records what it finds and leaves the file untouched.

## What this plugin supports

A file that SkyCD recognises gets extra properties on its entry, and the values show up in the Properties dialog (Alt+Enter). Recipient, attachment and format counts are always published; text and date values appear only when the file carries them, so an entry lists the fields that file has.

### Single messages: `.eml` and `.msg`

| Property | Value |
| --- | --- |
| `MessageFormat` | `EML` or `MSG` |
| `Subject` | Subject line |
| `From` | Sender address, or the display name when there is no address |
| `MessageId`, `InReplyTo`, `ConversationTopic` | Message identifiers, when the file records them |
| `ToCount`, `CcCount`, `BccCount` | Number of recipients of each kind |
| `AttachmentCount` | Number of attachments |
| `AttachmentNames` | Attachment file names, comma separated, up to 16 names |
| `HasHtmlBody` | Whether the message carries an HTML part |
| `BodyLength` | Length of the message body |
| `SentAt` | Send date. A `.msg` file has to record the client submission time, otherwise the value stays empty |
| `ReceivedAt` | Received date, when the file records one |

Long text values are cut at 1024 characters, and each attachment name at 128 characters. Attachment files and message bodies are not stored, only the names, lengths and counts above.

### Message previews: `.eml` and `.msg`

Single messages also get a preview thumbnail: the subject drawn as a heading, the sender and date lines, and the leading plain-text excerpt of the body, encoded as a PNG whose longest edge is at most 768 pixels. The excerpt is capped at 4096 characters. HTML bodies are converted to text before drawing: scripts and styles are dropped, markup never reaches the image, and no remote resource is ever fetched. Attachment contents stay out of the preview. A message with no subject, sender, date or body, or one that cannot be decoded, gets no preview instead of a partial one. Mailboxes stay metadata-only: `.pst` and `.mbox` files never receive a preview.

### Mailboxes: `.pst` and `.mbox`

| Property | Value |
| --- | --- |
| `StoreKind` | `PST` or `mbox` |
| `Protected` | Whether a PST store is password protected; omitted for mbox |
| `IsEncrypted` | Whether a PST store uses an encryption method the reader cannot handle; omitted for mbox |
| `ScanIncomplete` | Whether the scan was limited or encountered malformed data |
| `StoreDiagnosticCode` | Why the scan is incomplete, for example `EmailStorePasswordException`, `UnsupportedPstEncryptionMethod`, `ItemScanLimit` or `EMAIL_MBOX_ENVELOPE_MISSING` |
| `FolderCount` | Number of folders; an mbox file represents one logical folder |
| `MessageCount` | Number of messages examined |
| `HasAttachments` | Whether any examined message has an attachment |
| `EarliestReceivedAt`, `LatestReceivedAt` | Date range of the examined messages |

Mbox files are recognised by `.mbox` extension or `application/mbox` content type. Both mboxo and mboxrd escaping, including `>From ` body lines, and LF, CRLF and CR line endings are supported. Received dates use the message's received header when available, otherwise the `From ` envelope date; a missing date is omitted rather than replaced with the sent date.

An empty mbox is a valid mailbox with zero messages. Malformed entries and truncated MIME parts report `ScanIncomplete` and a reader diagnostic, while keeping counts and dates already examined. `MessageCount` includes malformed entries examined; `HasAttachments=false` is published only for a complete scan, while a detected attachment can still publish `true` for a partial scan. Truncation of otherwise valid plain text cannot be detected without a length or structural marker.

### Limits and unsupported files

- Sources above 16 MiB are refused with a size error instead of being read.
- Empty single-message and PST files, files that fail to decode, and `.eml` files without headers are reported as unreadable rather than producing a half filled entry. Mbox reports malformed input through mailbox diagnostics.
- A password protected `.pst` publishes only `Protected`, `ScanIncomplete` and `StoreDiagnosticCode`. No folder, message or date values come from it.
- Large stores stop at 2048 examined messages. The entry then reports `ScanIncomplete` with `ItemScanLimit`, and the counts describe the part that was read.
- Attachment content and message bodies are never copied into the entry as text; the preview renders a bounded excerpt as an image.
- Mailbox formats other than PST and mbox are not supported.
- The plugin never writes to a file and adds no menus or Options pages.

## Installation

### From the SkyCD marketplace (recommended)

1. Open SkyCD and go to **Options → Plugins**.
2. Search for "Email Metadata" in the marketplace and choose **Install**.
3. SkyCD activates the plugin; restart is not required.

### Manual installation

1. Download the latest `SkyCD.Plugin.Metadata.Email.<version>.nupkg` from the [releases page](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Email/releases).
2. Extract it and copy the files from `lib/` into a new folder under your SkyCD plugin folder (set under **Options → Plugins → Plugin folder**). The package also carries the mail reading libraries it needs, so copy the whole folder contents.
3. In **Options → Plugins**, rescan the plugin folder if SkyCD does not pick the plugin up.

## Contributing

- Report bugs and request features through [GitHub Issues](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Email/issues).
- To fix a bug or add a feature, fork the repository and open a pull request against `main`.
- Development setup: the current .NET SDK, and read access to the SkyCD GitHub Packages feed that `NuGet.Config` declares. The repository has no solution file, so build and test each project by path:

      dotnet build src/SkyCD.Plugin.Metadata.Email/SkyCD.Plugin.Metadata.Email.csproj -c Release
      dotnet test tests/SkyCD.Plugin.Metadata.Email.Tests/SkyCD.Plugin.Metadata.Email.Tests.csproj -c Release
      dotnet format src/SkyCD.Plugin.Metadata.Email/SkyCD.Plugin.Metadata.Email.csproj --verify-no-changes

- Tests build their `.eml`, `.msg`, `.pst` and `.mbox` fixtures at runtime. The one checked in file, `tests/SkyCD.Plugin.Metadata.Email.Tests/Fixtures/protected.pst`, is a synthetic password protected store generated from a mail library fixture builder, and one test patches a header byte to reach the unsupported encryption branch. See [Fixtures/README.md](tests/SkyCD.Plugin.Metadata.Email.Tests/Fixtures/README.md).

## License

The mail reading library used here, [OfficeIMO](https://github.com/EvotecIT/OfficeIMO), is MIT licensed, and so is the fixture builder the protected store test file derives from. The HTML-to-text conversion for previews uses [AngleSharp](https://github.com/AngleSharp/AngleSharp), also MIT licensed. Third party attributions ship with the application's notices.