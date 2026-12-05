# RDP ActiveX hosting evidence

## Environment

- Windows 10.0.19044 x64.
- .NET SDK 10.0.404.
- Registered Microsoft RDP Client Control, CLSID `4EB89FF4-7F78-4A0F-8B8D-2BF02E94E4B2`, backed by `C:\Windows\System32\mstscax.dll`.

## Verified locally

An STA-threaded WPF integration check created five independent Microsoft RDP ActiveX controls inside `WindowsFormsHost` containers. Without making a network connection, the check verified:

- All five native controls initialized in one WPF workspace.
- RDP server, username, port, and desktop defaults could be applied.
- CredSSP/NLA was enabled through `AdvancedSettings5.EnableCredSspSupport`.
- `AdvancedSettings4.AuthenticationLevel` was set and read back as `1`, requiring successful server authentication rather than offering a proceed-after-failure path.
- Clipboard redirection was enabled.
- Drive, printer, port, and smart-card redirection were disabled.
- Each host could be hidden and shown, all hosts could be shown together, and the WPF window could be resized.
- Hosts were detached and COM controls disposed on the owning STA thread.

The check passed locally. The test is skipped as interactive-only when running in GitHub Actions.

## Build/interface findings

- `ResolveComReference` is not supported by the .NET Core MSBuild version used by `dotnet build`. Requiring a Visual Studio COM reference would break the CLI/CI workflow.
- The adapter therefore uses a small `AxHost` subclass and the control's dispatch interfaces, with no generated interop DLLs committed.
- CredSSP is exposed through `AdvancedSettings5`, not the default control dispatch interface used by this adapter.

## Not verified — release blockers

- One or five authenticated RDP sessions.
- NLA success/failure and server certificate failure against real endpoints.
- Remote disconnect reason mapping and graceful disconnect during an active session.
- Keyboard and mouse forwarding, full-screen shortcuts, and focus behavior during real input.
- DPI scaling, dynamic resolution, and re-parenting with connected sessions.
- Advanced split/grid layouts.
- Resource usage, long-running sessions, or leak-free repeated connected-session cleanup.

These items require a documented RDP test environment. Local construction tests are not a substitute and no performance or reliability claim is made.
