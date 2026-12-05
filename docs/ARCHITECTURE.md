# RelayDeck Architecture

Status: planning baseline. Items marked **proposed** must be confirmed by the referenced engineering task before dependent implementation begins.

## 1. Architectural goals

RelayDeck is a local-first Windows desktop application that orchestrates proven remote-connection components. The architecture should optimize for:

1. Reliable session lifecycle and cleanup.
2. Secure handling of credentials and host identity.
3. A responsive WPF interface with minimal chrome.
4. Small, understandable components rather than a generic plug-in framework.
5. Independent work on RDP, SSH, UI, infrastructure, and quality assurance.

The application must not implement RDP, SSH, or VNC protocols itself, use Electron, require a cloud service, or add telemetry by default.

## 2. Planning assumptions

- Windows 11 x64 is the first validated platform. Other Windows versions and architectures are later compatibility work.
- .NET 10 SDK and WebView2 Runtime are development prerequisites; WebView2 is needed only when terminal support is added.
- Application data is stored per user under `%LOCALAPPDATA%\RelayDeck` by default.
- The portable ZIP uses the same per-user data location initially; a portable data-directory mode is not assumed.
- There is no automatic updater, account system, cloud synchronization, or remote control service in the initial architecture.
- The supplied specification ends after the MVP criterion “At least five simultaneous mixed sessions work reliably.” No additional MVP criteria are inferred from missing text.

## 3. Solution boundaries

```text
RelayDeck.App
├── WPF views, view models, and composition root
├── RDP host integration through RelayDeck.Protocols.Rdp
├── WebView2/xterm.js terminal view
└── Session/workspace coordination

RelayDeck.Protocols.Rdp ──► RelayDeck.Core
RelayDeck.Protocols.Ssh ──► RelayDeck.Core
RelayDeck.Infrastructure ──► RelayDeck.Core
RelayDeck.App ──► Core + Infrastructure + protocol adapters
```

| Project | Owns | Must not own |
| --- | --- | --- |
| `RelayDeck.App` | Main window, sidebar, tabs, dialogs, themes, workspace view models, terminal WebView2 host, application composition | Credential persistence details, SSH transport, reusable domain rules |
| `RelayDeck.Core` | Server profiles, protocol-independent session state, workspace models, validation, narrow interfaces | WPF controls, COM objects, WebView2, JSON file paths, Windows Credential Manager interop |
| `RelayDeck.Protocols.Rdp` | RDP ActiveX/`AxHost` adapter, RDP events, certificate/authentication surface, resize/focus/disposal behavior | Server lists, workspace persistence, general application navigation |
| `RelayDeck.Protocols.Ssh` | SSH.NET connections, shell streams, authentication, host-key callbacks, later SFTP operations | WPF view models, xterm.js UI, WebView2 controls |
| `RelayDeck.Infrastructure` | Versioned JSON stores, atomic writes, Windows Credential Manager, host-key persistence, redacted logging, import/export | UI and remote-rendering controls |
| `RelayDeck.Core.Tests` | Pure domain and state-transition tests | Real remote machines or interactive UI |
| `RelayDeck.Integration.Tests` | Windows-only persistence and protocol integration tests | Unattended tests that require unavailable credentials or interactive RDP sessions |

**Dependency rule:** `Core` has no dependency on any other RelayDeck project. Protocol projects do not depend on each other or on `App`. Shared interfaces are added only when at least one real implementation requires them.

## 4. Core domain

Initial domain types:

- `ServerProfile`: stable ID, display name, hostname, protocol, port, username, optional group, protocol-specific non-secret options, and an optional credential reference.
- `ConnectionProtocol`: RDP or SSH initially; VNC is not added until its release is scheduled.
- `SessionDescriptor`: stable session ID, profile ID, protocol, current state, and non-secret diagnostic summary.
- `WorkspaceState`: open session references, tab order, active tab, layout, tile assignments, and sidebar/theme preferences.
- `CredentialReference`: an opaque profile-linked identifier, never a password, key, or secret value.

Operating system and protocol remain independent. A profile may describe a Linux endpoint using RDP or a Windows endpoint using SSH without an OS-specific connection hierarchy.

### Session state model

```text
Disconnected → Connecting → Connected → Disconnecting → Disconnected
                   │             │
                   └──────► Faulted
```

- Every transition carries a reason and timestamp for diagnostics.
- Connect, disconnect, and reconnect operations are serialized per session.
- Closing a tab disconnects only that client session.
- Switching tabs never disconnects a session.
- Reconnect uses a new connection attempt while retaining the logical session identity where practical.
- Late events from an old connection attempt must not change the state of a newer attempt.

The preview `IRemoteSession` contract exposes the immutable profile, state-machine descriptor/events, connect, disconnect, reconnect, and asynchronous disposal. RDP rendering stays in the protocol adapter so Core has no UI/COM dependency. This is an implementation contract, not evidence that authenticated RD-006 validation is complete.

## 5. Application composition and UI

Use lightweight MVVM with a single composition root in `App.xaml.cs`.

- Start with small hand-written view-model and command infrastructure. Add an MVVM or DI package only when demonstrated duplication justifies it.
- `MainWindow` contains the sidebar, session tab strip, and workspace host; it does not contain connection logic.
- A session coordinator owns the mapping between profiles, logical sessions, protocol adapters, and session views.
- View models expose state and commands; protocol callbacks are marshaled to the UI thread before observable UI state is changed.
- Network work uses asynchronous APIs and cancellation. Do not block the UI thread with `.Wait()`, `.Result`, or synchronous network calls.
- RDP COM objects remain on their required STA/UI thread and are disconnected and disposed on that same thread.

The remote workspace receives the remaining window area after the compact sidebar and tab strip. Advanced configuration stays collapsed and no dashboard/ribbon layer is introduced.

## 6. RDP hosting strategy

The first implementation is an engineering spike, not the final workspace architecture.

Each RDP session receives its own Microsoft RDP ActiveX instance hosted through `WindowsFormsHost`/`AxHost`. The spike must determine:

1. Whether five independent controls connect, remain connected, and switch reliably.
2. How hosts behave when hidden, detached, re-parented, resized, maximized, and restored.
3. Airspace constraints with WPF overlays, dialogs, tab headers, and full-screen presentation.
4. Keyboard focus, Windows-key combinations, mouse capture, DPI scaling, and dynamic resolution.
5. NLA, server certificate validation, authentication failures, and disconnect reason mapping.
6. Repeated open/close cleanup, COM exception behavior, and resource growth.

**Proposed direction:** keep one native host per logical RDP session and avoid unnecessary control recreation. Split/grid layout changes may rearrange hosts only if the spike proves that this is reliable; otherwise the layout design must be revised before implementation.

Do not launch or re-parent `mstsc.exe`. Drive redirection is off by default, and certificate validation cannot be silently bypassed.

## 7. SSH and terminal strategy

`RelayDeck.Protocols.Ssh` owns an SSH.NET client and shell stream per terminal session. The RD-011 preview pins SSH.NET 2026.0.1 and configures a 30-second connection timeout, UTF-8, keep-alives, and removal of legacy SHA-1/MD5/CBC/3DES negotiation options. This is a secure-default preview, not evidence of real Linux interoperability.

- Password and private-key authentication are selected by profile configuration.
- Host-key verification is mandatory. Unknown keys require an explicit trust decision; changed keys block the connection pending explicit review.
- `KnownHostsStore` persists one canonical public key per hostname/IP and port in versioned `known_hosts.json`, separately from credentials. SHA-256 fingerprints are derived from the presented public key. Replacement requires the fingerprint that the user reviewed for the previously trusted key, and concurrent store updates are serialized per file.
- `SshSession` creates a fresh transport per attempt, serializes lifecycle/input/resize operations, tags output with the stable session ID, maps errors to sanitized diagnostics, and rejects stale-attempt callbacks. Explicit trust methods are separate from connection attempts; no callback is authorized to persist trust automatically.
- Private-key contents are not copied into JSON. A key path/reference may be stored, while passwords and passphrases use Windows Credential Manager when remembered.
- SSH output is delivered as a stream to the terminal view without interpreting terminal escape sequences in the protocol project.
- `RelayDeck.App` hosts xterm.js in WebView2. A narrow JavaScript bridge handles input, output, resize, copy/paste, disposal, and terminal errors.
- The bridge must serialize session identity with messages so output cannot leak between terminals.
- WebView2 initialization and terminal JavaScript errors become user-visible connection diagnostics rather than silent failures. Failed initialization can be retried without duplicating event handlers, and disposal is idempotent.
- RD-012 pins WebView2 SDK 1.0.4370.26, xterm.js 6.0.0, and addon-fit 0.11.0. The vendored MIT-licensed assets use a local virtual host and restrictive CSP; external navigation, new windows, browser accelerators, dev tools, and credential-related browser features are disabled.
- Terminal messages carry the stable session ID. Input/copy payloads and JSON messages are size-bounded, output uses base64 rather than script interpolation, and up to 4 MiB of early output is queued before readiness.
- Local WebView2 smoke checks with simulated transports passed for queued ANSI/Unicode output, keyboard input, one-paste clipboard behavior, resizing, two-terminal isolation, persistent views, external-navigation blocking, missing-asset diagnostics, initialization retry, repeated disposal, and clean process exit. These checks do not authenticate a Linux endpoint or satisfy RD-011/RD-015.

Documentation will recommend `tmux` on the remote host for persistence across client disconnects; RelayDeck does not pretend that a disconnected local SSH shell remains alive by itself.

Linux graphical desktops use the existing RDP path with remote `xrdp`. Native VNC does not block the first SSH release.

### SFTP preview

Each file browser owns a separate `SftpSession` and SSH.NET `SftpClient`; it does not share or replace the terminal transport. Unknown and changed host keys use the same explicit review and persistent trust policy as terminal connections. Operations and disposal are serialized per browser, transfer cancellation is scoped to that browser, and closing one browser does not disconnect another.

Remote paths are normalized as rooted POSIX paths, independently of local Windows paths. Existing local and remote destinations require explicit confirmation. A download is written to a uniquely named temporary file in the destination directory and moved to the selected destination only after the complete transfer and flush succeed. Cancellation or failure removes the temporary file where possible and leaves an existing destination untouched. Uploads write to the reviewed remote destination directly; a cancelled or interrupted upload can therefore leave a partial remote file, and the UI warns about this explicitly.

The browser view model exposes read-only progress. `ProgressBar.Value` is explicitly one-way because WPF's range-value metadata otherwise attempts to write back to that read-only property during window display. An STA regression test constructs the actual browser and pins this binding mode. Simulated GUI checks are development evidence only; real Linux permission, disconnect, large-file, and concurrent-session acceptance remains required.

## 8. Persistence and secrets

Default per-user layout:

```text
%LOCALAPPDATA%\RelayDeck\
├── servers.json          # Non-secret profiles and schema version
├── workspace.json        # Restorable UI/session references
├── settings.json         # Theme and application preferences
├── known_hosts.json      # Trusted SSH host identity, not credentials
└── logs\                 # Redacted local diagnostics
```

- JSON files have an explicit schema version and deterministic serialization.
- Writes use a temporary file, flush, and atomic replacement where supported; malformed data produces a recoverable error and does not silently overwrite the last good file.
- Passwords, private keys, passphrases, and tokens never appear in JSON, workspace state, exports, exceptions, or logs.
- Credential Manager entries use unique, profile-linked target names. Deleting or changing a profile must not accidentally remove credentials still referenced by another profile.
- Import/export includes non-secret profile configuration only and makes the omission of credentials clear to the user.

## 9. Security invariants

These invariants apply to every milestone, not only the final security review:

- No plaintext secrets in repository files, JSON, crash reports, or logs.
- No silently accepted new or changed SSH host keys.
- No silently ignored RDP certificate failures.
- Secure defaults and minimal device redirection.
- No credentials in test fixtures, issues, screenshots, or CI logs.
- Configuration exports contain no credential payloads.
- VPN, private-network, and gateway guidance is documentation; it does not weaken endpoint verification.

## 10. Reliability and performance validation

Measure RelayDeck overhead separately from RDP controls and WebView2 processes.

Record at each release gate:

- Cold startup time on the documented test machine.
- Idle managed memory and total process-tree memory.
- Connection count and protocol mix.
- UI responsiveness during connect/disconnect operations.
- Repeated session open/close cycles and resource trends.
- Observed failures, disconnect reasons, and cleanup behavior.

Five simultaneous RDP sessions are the first engineering gate. Five reliable mixed sessions are the recorded MVP gate. Ten mixed sessions are an initial engineering target, and twenty are a stretch target; none may be advertised as achieved without measurements.

## 11. Test strategy

| Layer | Automated coverage | Real-environment coverage |
| --- | --- | --- |
| Domain | Profile validation, secret exclusion, state transitions, workspace ordering | Not required |
| Infrastructure | JSON round trips, migration, corruption recovery, export redaction | Credential Manager on Windows test accounts |
| RDP | Event translation and lifecycle logic where isolateable | One/five sessions, NLA/certificates, focus, DPI, resize, layouts, cleanup |
| SSH | Authentication selection, host-key decisions, stream/error handling | Linux password/key login, Unicode/ANSI, resize, disconnect/reconnect |
| UI | View-model commands and state | Accessibility basics, tab/layout behavior, themes, full screen |
| Release | Build and unit tests on Windows CI | Installer/ZIP smoke tests and documented regression checklist |

CI success is not evidence that interactive RDP, SSH, layout, or performance behavior works. Real-machine checks require explicit recorded results.

## 12. Implementation rules

- Build a vertical slice before broad features: one embedded RDP session, then five, then the polished v0.1 shell.
- Keep each task and pull request narrow; avoid cross-cutting rewrites.
- Do not add VNC, SFTP, plug-in systems, or advanced layouts to early protocol tasks.
- Finalize shared abstractions from observed RDP and SSH needs, not anticipated future protocols.
- Record material changes in `DECISIONS.md` and update `TASKS.md` in the same change.
