# RelayDeck

RelayDeck is a lightweight, local-first Windows application for managing remote Windows and Linux machines from one minimal interface.

The application uses proven connection technologies rather than implementing remote protocols itself: Microsoft RDP ActiveX for embedded desktops, SSH.NET for SSH/SFTP, and WebView2 with xterm.js for terminal rendering.

## Development status

RelayDeck has a **development-preview RDP/SSH shell**: saved server management, collapsible groups, case-insensitive search across server details, persistent light/dark themes, credential prompting, independent session tabs, reconnect/disconnect controls, and disconnected workspace restoration. Local tests cover navigation, theme persistence/contrast, and five real ActiveX control hosts, but no authenticated RDP endpoint has been tested. The SSH preview combines password/private-key selection, optional remembered passphrases, strict host-key review, separate `known_hosts.json` persistence, and a WebView2/xterm.js terminal. Generated-key tests cover unencrypted/encrypted RSA parsing and sanitized failures; simulated-transport checks cover terminal interaction, isolation, reconnect, and output stress. An isolated SFTP preview adds directory navigation, upload/download, explicit overwrite review, progress, and cancellation; only fake-transport automated and disposable GUI checks have run. No real Linux endpoint has been tested. Advanced layouts, installers, and release qualification remain in progress. This is not yet a stable public release.

## Principles

- Free and open source under the MIT license.
- No accounts, subscriptions, advertisements, mandatory cloud backend, or default telemetry.
- Local JSON for non-secret configuration and Windows Credential Manager for remembered secrets.
- Native WPF interface with lightweight MVVM.
- Multiple simultaneous sessions without implementing custom RDP, SSH, or VNC protocols.

## Documentation

- [Product specification](docs/SPECIFICATION.md)
- [Architecture](docs/ARCHITECTURE.md)
- [Roadmap](docs/ROADMAP.md)
- [Task backlog](docs/TASKS.md)
- [Architectural decisions](docs/DECISIONS.md)
- [Agent and contribution workflow](AGENTS.md)

## Development prerequisites

- Windows 11 x64 for initial validation.
- .NET 10 SDK.
- Microsoft WebView2 Runtime for SSH terminal rendering. The pinned xterm.js assets and their MIT license notices are included under `src/RelayDeck.App/Assets/terminal/`.

Build and test from the repository root:

```powershell
dotnet restore RelayDeck.sln
dotnet build RelayDeck.sln --configuration Release
dotnet test RelayDeck.sln --configuration Release
```

A workspace-local SDK may be used during development. The `.dotnet/` and `.tools/` directories are ignored and are not distributed with the source.

## Configuration import/export and diagnostics

Use **Tools → Export configuration…** to save server profiles in a strict, versioned JSON format. Exports accept at most 1,000 profiles and deliberately omit passwords, passphrases, tokens, private-key contents, and credential references. Private-key paths remain non-secret configuration and must be verified after import. Only server profiles are transferred; workspace state, themes, and trusted SSH host keys are not exported.

Use **Tools → Import configuration…** to import files up to 1 MiB. RelayDeck validates the complete file before saving anything. Existing profile IDs are left unchanged, new profiles receive no credential reference, and repeated imports do not create duplicates. Re-enter credentials before connecting.

**Tools → Open diagnostics folder** opens the local `logs` directory. Best-effort redacted diagnostics use a current and previous file, each limited to 256 KiB under normal operation. Logs contain fixed event categories, counts, and error types rather than raw exception messages; they are local-only and are not telemetry. Automated redaction and bounds checks supplement, but do not replace, the final security review.

## SFTP file browser preview

Select an SSH server and choose **Files** to open an independent SFTP connection. Unknown or changed SSH host keys still require explicit fingerprint review. Enter a rooted POSIX remote path, then use **Up**, **Go**, **Refresh**, or Enter on a selected directory. Upload and download use native file pickers and require confirmation before replacing an existing destination.

Downloads are received into a temporary file beside the selected destination and moved into place only after completion. Cancelling a download preserves an existing destination and removes the temporary file where possible. Uploads write directly to the confirmed remote destination, so cancellation or interruption can leave a partial remote file; the browser displays a warning. Each browser has one active transfer and independent cancellation, so other sessions remain connected.

This preview has passed only automated fake-transport tests and disposable simulated GUI checks. Real Linux upload/download, permission, disconnect, large-file, and concurrent-session acceptance is still required.

## Keeping remote shells across disconnects

Install `tmux` on the remote Linux host, then run `tmux new -A -s relaydeck` inside the RelayDeck terminal. This creates or reattaches to a remote session named `relaydeck`. After reconnecting SSH, run the same command to attach again.

`tmux` preserves the shell and its processes **on the remote host**. RelayDeck does not keep a disconnected local SSH shell alive by itself, and closing a tab still disconnects only that client connection.

## Repository layout

```text
src/RelayDeck.App/                 WPF application and composition root
src/RelayDeck.Core/                Protocol-independent domain models
src/RelayDeck.Protocols.Rdp/       Microsoft RDP ActiveX adapter
src/RelayDeck.Protocols.Ssh/       SSH.NET transport and later SFTP
src/RelayDeck.Infrastructure/      JSON, credentials, and local diagnostics
tests/RelayDeck.Core.Tests/        Domain unit tests
tests/RelayDeck.Integration.Tests/ Windows and protocol integration tests
docs/                             Product and engineering documentation
```

## Security

Never commit passwords, private keys, tokens, real server credentials, or local test configuration. Connection and performance capabilities must not be claimed until they have been tested in a real documented environment.

## License

RelayDeck is available under the [MIT License](LICENSE).
