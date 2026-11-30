# RelayDeck — Product and Engineering Specification

## 1. Product vision

RelayDeck is a lightweight, open-source Windows application for managing multiple remote Windows and Linux machines from a single interface.

Existing remote desktop managers are often unnecessarily complicated. RelayDeck aims to provide a modern, minimal, intuitive alternative.

The application must reuse existing, proven remote connection technologies rather than implement remote desktop protocols from scratch.

**Core philosophy: Maximum functionality, minimum interface complexity.**

## 2. Target audience

- Developers managing multiple virtual machines.
- System administrators.
- Cloud infrastructure users.
- People running multiple autonomous AI coding agents.
- Users looking for a simpler alternative to enterprise remote desktop managers.

## 3. Non-negotiable principles

- Free and open-source under the MIT license.
- No subscription.
- No mandatory account registration.
- No mandatory cloud backend.
- No advertisements.
- No telemetry by default.
- Local-first architecture.
- Lightweight and responsive.
- Native Windows experience.
- Minimal dependencies.
- Secure credential management.
- Reuse existing protocols and libraries.
- Avoid unnecessary abstractions and overengineering.

## 4. Technology stack

| Component | Technology |
|---|---|
| Language | C# |
| Runtime | .NET 10 LTS |
| UI framework | WPF |
| Architecture | Lightweight MVVM |
| Windows RDP | Microsoft RDP ActiveX |
| ActiveX hosting | WindowsFormsHost / AxHost |
| Linux SSH | SSH.NET |
| Terminal rendering | xterm.js with WebView2 |
| Linux graphical desktop | RDP via xrdp |
| VNC | Existing compatible library, later phase |
| File transfer | SFTP |
| Credential storage | Windows Credential Manager |
| Configuration storage | Local JSON |
| Unit testing | xUnit |
| CI/CD | GitHub Actions |
| Distribution | Windows installer and portable ZIP |
| License | MIT |

Do not implement custom RDP, SSH or VNC protocols.

Do not use Electron. WebView2 may be used specifically for terminal rendering, not as the primary application framework.

## 5. User interface

The interface should consist of three primary areas.

### Left sidebar

- Add server button.
- Search servers.
- Saved server list.
- Optional server groups.
- Windows and Linux icons.
- Connection status indicators.
- Right-click context menu.
- Collapsible sidebar.

### Top navigation

- Active connection tabs.
- Close individual sessions.
- Drag to reorder tabs.
- Tabbed, split and grid view controls.
- Full-screen button.

### Main workspace

- Embedded remote Windows desktop.
- Embedded Linux terminal.
- Embedded Linux graphical desktop where supported.
- Multiple simultaneous remote sessions.

The remote workspace must receive the majority of the available screen space.

Avoid ribbons, excessive toolbars, nested menus, complicated dashboards and enterprise-style configuration screens.

Support light and dark themes.

## 6. Server configuration

The Add Server dialog should initially expose only essential fields:

- Display name.
- Hostname or IP address.
- Connection protocol.
- Port.
- Username.
- Password or SSH key.
- Remember credentials.
- Optional group.

Advanced configuration must remain collapsed by default.

Supported connection types:

- RDP
- SSH
- VNC — later release

Operating system and connection protocol must be independent. Linux machines may support RDP, and Windows machines may support SSH.

## 7. Connection management

Users must be able to:

- Connect by double-clicking a saved server.
- Maintain multiple simultaneous connections.
- Switch between sessions without disconnecting.
- Disconnect individual sessions.
- Reconnect disconnected sessions.
- Edit and duplicate saved servers.
- Organize servers into groups.
- Import and export non-secret server configurations.
- Restore their previous workspace layout.

Closing a tab must disconnect the associated client session, not shut down the remote machine.

## 8. Windows RDP implementation

Use Microsoft's installed Remote Desktop ActiveX control through COM interop.

Do not launch mstsc.exe and attempt to reparent its external window.

Requirements:

- Embedded RDP sessions.
- Network Level Authentication.
- Secure authentication.
- Server identity and certificate validation.
- Clipboard redirection.
- Dynamic resolution where supported.
- Keyboard and mouse forwarding.
- Full-screen mode.
- Configurable drive redirection, disabled by default.
- Connection lifecycle events.
- Graceful disconnection.
- Multiple independent RDP control instances.

The first engineering milestone must validate that at least five simultaneous RDP sessions can be embedded and switched between reliably.

Investigate ActiveX hosting limitations, WPF airspace issues, keyboard focus, DPI scaling, resizing and COM resource disposal before committing to the final workspace architecture.

## 9. Linux support

### SSH

Use SSH.NET for secure connections and xterm.js for terminal rendering.

Requirements:

- Interactive terminal.
- Password authentication.
- SSH private key authentication.
- Host key verification.
- Terminal resizing.
- ANSI colors.
- Copy and paste.
- Unicode support.
- Multiple simultaneous terminals.
- Connection status and error handling.

Document the use of tmux for persistent terminal sessions when the client disconnects.

### Linux graphical desktop

Initially support Linux graphical desktops through RDP using xrdp on the remote machine.

Add native VNC support only after the core application is stable.

### File management

Introduce a simple SFTP file browser in a later phase.

Support upload, download, directory navigation, progress reporting and cancellation.

## 10. Workspace layouts

### Tabbed view

One active remote session occupies the main workspace.

Other sessions remain connected in the background.

### Split view

Two active sessions displayed side by side or vertically.

### Grid view

Multiple active sessions displayed simultaneously.

Supported initial layouts:

- 1 × 1
- 1 × 2
- 2 × 1
- 2 × 2
- 2 × 3
- 3 × 3

Users must be able to maximize any individual session and return to the previous layout.

Changing layouts must not unnecessarily disconnect or recreate sessions.

Validate technical feasibility with the RDP ActiveX hosting prototype before implementing advanced layouts.

## 11. Security

Security is a core requirement.

- Never store plaintext passwords in JSON.
- Never write passwords, private keys or tokens to logs.
- Store remembered credentials using Windows Credential Manager.
- Verify SSH host keys.
- Never silently accept changed SSH host keys.
- Never silently bypass RDP certificate validation.
- Use secure protocol defaults.
- Disable unnecessary device redirection by default.
- Keep credentials out of configuration exports.
- Do not commit credentials or test server secrets to GitHub.
- Document secure access through VPNs, private networks and RDP gateways.

## 12. Performance and reliability

Initial engineering targets:

- Fast application startup.
- At least 10 simultaneous mixed RDP and SSH sessions.
- Stretch target of 20 simultaneous sessions.
- Responsive interface during connection attempts.
- No UI freezing during network operations.
- Low idle resource consumption.
- Proper cleanup of disconnected sessions.
- No persistent memory leaks when opening and closing sessions.

Measure application overhead separately from the resource consumption of RDP controls and WebView2.

Do not claim performance targets have been achieved until measured.

## 13. Repository structure

```text
relaydeck/
├── src/
│   ├── RelayDeck.App/
│   ├── RelayDeck.Core/
│   ├── RelayDeck.Protocols.Rdp/
│   ├── RelayDeck.Protocols.Ssh/
│   └── RelayDeck.Infrastructure/
├── tests/
│   ├── RelayDeck.Core.Tests/
│   └── RelayDeck.Integration.Tests/
├── docs/
│   ├── SPECIFICATION.md
│   ├── ARCHITECTURE.md
│   ├── ROADMAP.md
│   ├── TASKS.md
│   └── DECISIONS.md
├── .github/
│   └── workflows/
├── AGENTS.md
├── CONTRIBUTING.md
├── SECURITY.md
├── README.md
├── LICENSE
└── RelayDeck.sln
```

Keep project boundaries clear, but do not introduce unnecessary services, microservices or abstraction layers.

## 14. Parallel AI agent development

Multiple AI agents with different reasoning and coding capabilities will contribute simultaneously.

The repository must be structured so that agents can work independently with minimal conflicts.

### Agent 1 — Architecture and coordination

- Define architecture.
- Define shared interfaces and models.
- Establish project structure.
- Maintain architectural decisions.
- Review pull requests.
- Resolve integration conflicts.

### Agent 2 — RDP engine

- Implement ActiveX hosting.
- Manage RDP sessions.
- Handle authentication and connection events.
- Implement resizing and keyboard focus.
- Test multiple simultaneous connections.

### Agent 3 — SSH engine

- Implement SSH.NET integration.
- Implement terminal rendering.
- Handle authentication and host key verification.
- Manage terminal sessions.

### Agent 4 — User interface

- Implement the application shell.
- Build server sidebar.
- Implement tabs.
- Implement server configuration dialogs.
- Implement workspace layouts.
- Implement themes.

### Agent 5 — Infrastructure

- Implement configuration persistence.
- Implement credential storage.
- Implement logging.
- Implement configuration import and export.

### Agent 6 — Quality assurance and distribution

- Implement automated tests.
- Configure GitHub Actions.
- Build release packages.
- Maintain documentation.
- Test usability and regression scenarios.

More capable agents should own architectural decisions, protocol integration, security and difficult debugging.

Less capable agents should receive narrowly scoped, clearly defined tasks such as documentation, isolated UI components, unit tests and straightforward bug fixes.

## 15. Mandatory instructions for every AI agent

These instructions must also be maintained in AGENTS.md.

1. Read AGENTS.md, SPECIFICATION.md, ARCHITECTURE.md and TASKS.md before making changes.
2. Fetch the latest repository changes before starting.
3. Check whether another agent is already working on the same task.
4. Claim a clearly scoped task through a GitHub issue.
5. Use a separate Git branch or Git worktree.
6. Do not modify unrelated files.
7. Do not change shared interfaces without coordination.
8. Do not rewrite working implementations without justification.
9. Do not introduce dependencies unnecessarily.
10. Do not silently remove existing functionality.
11. Keep changes small, focused and reviewable.
12. Run relevant builds and tests before submitting changes.
13. Never fabricate test results.
14. Document known limitations and unfinished work.
15. Submit changes through pull requests.
16. Do not merge directly into the main branch.
17. Do not force-push shared branches.
18. Update the associated task when work is completed.
19. Preserve backward compatibility where practical.
20. Prioritize a working, simple application over theoretical architectural perfection.

Each task must specify:

- Objective.
- Allowed scope.
- Dependencies.
- Acceptance criteria.
- Required tests.
- Completion status.

## 16. Development roadmap

### v0.1 — Working RDP prototype

- Native Windows application shell.
- Add and save servers.
- Embedded Microsoft RDP control.
- Multiple simultaneous RDP connections.
- Tabbed interface.
- Basic credential management.
- Connection and disconnection handling.

### v0.2 — Mixed environments

- SSH terminal.
- Linux support through SSH and xrdp.
- SSH key authentication.
- Server groups.
- Search.
- Light and dark themes.

### v0.3 — Multi-server workspace

- Split view.
- Grid view.
- Full-screen mode.
- Workspace persistence.
- Improved reconnection.
- Keyboard shortcuts.

### v0.4 — Productivity

- SFTP file browser.
- Configuration import and export.
- Connection duplication.
- Improved diagnostics.
- Optional VNC support.

### v1.0 — Stable public release

- Security review.
- Performance testing.
- Regression testing.
- Windows installer.
- Portable distribution.
- Complete documentation.
- Public GitHub release.

## 17. MVP acceptance criteria

The MVP is complete when:

- A user can install and launch RelayDeck on a supported Windows 11 system.
- A user can add Windows and Linux servers.
- At least five simultaneous mixed sessions work reliably