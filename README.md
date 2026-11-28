# Email Metadata for SkyCD

Read message headers and attachment summaries, and capture mailbox-level counts and dates.

## Install and use

In SkyCD 3, open **Options → Plugins → Browse**, search for **Email Metadata**, and install it. Restart SkyCD, then scan your collection.

## Supported formats

[EML](https://www.rfc-editor.org/rfc/rfc5322), [Outlook MSG](https://learn.microsoft.com/en-us/openspecs/exchange_server_protocols/ms-oxmsg/), and [Outlook PST](https://learn.microsoft.com/en-us/openspecs/office_file_formats/ms-pst/).

## Run the tests

With the .NET 10 SDK and read access to the SkyCD GitHub Packages NuGet source, run the following command.

    dotnet test tests/SkyCD.Plugin.Metadata.Email.Tests/SkyCD.Plugin.Metadata.Email.Tests.csproj -c Release

## License

[MIT](LICENSE). See the [original SkyCD notice](NOTICE-SkyCD-BSD-2-Clause.txt) for extracted code.
