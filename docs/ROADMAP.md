# RelayDeck Roadmap

## Delivery approach

RelayDeck will be built in small, reviewable increments. Each task in `TASKS.md` should become one GitHub issue and normally one focused pull request. A release advances only when its exit gate passes; calendar dates are intentionally not committed before the technical spikes.

Current state: **foundation tasks RD-001 through RD-005 are merged; the local five-host portion of RD-006 passed in PR #14; the v0.1 RDP shell/session preview merged in PR #18; the RD-011 SSH transport preview merged in PR #20; the RD-012 local WebView2/xterm.js terminal preview merged in PR #22; the RD-013 private-key authentication preview merged in PR #24; RD-014 groups, search, and persistent light/dark themes are implemented under issue #25; RD-021 safe profile import/export and bounded redacted diagnostics are implemented under issue #27; the isolated RD-020 SFTP preview has implementation and local fake-transport evidence under issue #29**. Network-free RD-008 regressions now cover credential cancellation, serialized retries, lifecycle-gate release, and disposal before ActiveX activation. Disposal cancels pending lifecycle work and shares one cleanup task across concurrent callers. RD-009 cleanup regressions also prove that workspace-save failures do not strand sessions during tab close or application disposal, and concurrent coordinator disposal callers share the same cleanup task. Authenticated RDP and Linux checks remain blocked on documented test endpoints and do not pass through generated-key, fake-transport, import/export, local UI, or pre-activation lifecycle tests. RD-020 remains In progress pending real Linux acceptance. A workspace-local .NET 10 SDK 10.0.404 is available on this workstation. Clean-machine and Windows 11 validation remain future release work.

## Release map

| Stage | Release | Primary outcome | Blocking exit gate |
| --- | --- | --- | --- |
| M0 | Foundation | Reproducible solution, core models, safe local stores, validated RDP hosting approach | Solution builds/tests; five-session RDP spike report completed |
| M1 | v0.1 | Useful Windows RDP manager with saved servers and tabs | Five reliable embedded RDP sessions and clean tab disconnect behavior |
| M2 | v0.2 | Mixed Windows/Linux workflows | SSH password/key auth, verified host keys, working terminal, five mixed sessions |
| M3 | v0.3 | Multi-server visual workspace | Layout changes preserve sessions; workspace restores safely |
| M4 | v0.4 | Productivity and migration features | SFTP cancellation/progress and secret-free import/export verified |
| M5 | v1.0 | Stable public Windows release | Security, regression, measured performance, installer/ZIP, documentation complete |

VNC is optional v0.4 discovery and must not delay v1.0 unless explicitly promoted into the release scope.

## M0 — Foundation and technical de-risking

### Scope

- Establish repository, solution, test projects, .gitignore, MIT license, and Windows CI.
- Add protocol-independent server/workspace models and validation.
- Implement non-secret JSON persistence and Windows Credential Manager storage.
- Build a disposable RDP ActiveX spike before committing to final tab/layout hosts.
- Record RDP findings and finalize the initial session contract.

### Required sequence

1. RD-001 solution/repository bootstrap.
2. RD-002 CI, RD-003 domain models, and RD-006 RDP spike may proceed independently.
3. RD-004 JSON persistence and RD-005 credential storage follow the domain models.
4. Do not begin final RDP workspace layout code until RD-006 is accepted.

### Exit criteria

- Clean checkout builds and runs unit tests on a documented Windows development environment.
- No secret can be represented in exported/server JSON models.
- The RDP spike documents one and five simultaneous sessions, switching, focus, resizing, DPI, airspace, certificate behavior, and disposal.
- Any failed spike area has an explicit workaround, constraint, or roadmap change rather than an unverified assumption.

## M1 — v0.1 Working RDP prototype

### Scope

- Native WPF shell with compact sidebar and tab strip.
- Add, edit, save, and delete RDP server profiles.
- Password prompt and optional Credential Manager persistence.
- Embedded RDP sessions with NLA/certificate handling.
- Multiple simultaneous connections, tab switching, reconnect, and individual disconnect.
- Basic connection status and actionable errors.

### Deliberately excluded

SSH, split/grid views, SFTP, VNC, advanced themes, import/export, and custom protocol abstractions for future features.

### Exit criteria

- A user can add a Windows server, connect by double-clicking it, switch tabs without disconnecting, reconnect, and close a tab without affecting the remote machine.
- Five simultaneous RDP sessions are demonstrated on a documented Windows 11 test environment.
- Repeated open/close testing shows no persistent session objects or unbounded resource growth.
- Server JSON and logs contain no passwords or secrets.
- CI and the v0.1 regression checklist pass.

## M2 — v0.2 Mixed environments

### Scope

- SSH.NET shell sessions and xterm.js/WebView2 terminal rendering.
- Password and private-key authentication.
- Unknown/changed SSH host-key workflows.
- Terminal resize, ANSI color, Unicode, copy/paste, and multiple terminals.
- Linux graphical desktop connection through the existing RDP adapter and remote `xrdp`.
- Server groups, search, and light/dark themes.
- Documentation for remote `tmux` persistence.

### Exit criteria

- Password and key-based SSH sessions work against a real Linux test host.
- Unknown keys require a trust decision and changed keys cannot be silently accepted.
- Five simultaneous mixed RDP/SSH sessions work reliably; this is the final MVP criterion present in the supplied source.
- Terminal input/output remains isolated across sessions and survives tab switching.
- RDP-to-`xrdp` is included in real-environment regression testing.

## M3 — v0.3 Multi-server workspace

### Scope

- A focused layout spike using real RDP hosts before full UI implementation.
- Split layouts: 1×2 and 2×1.
- Grid layouts: 2×2, 2×3, and 3×3, in addition to 1×1.
- Maximize/restore for one tile, full-screen mode, tab reordering.
- Workspace persistence, improved reconnect, and keyboard shortcuts.

### Exit criteria

- Changing layout, maximizing, restoring, and reordering tabs do not unnecessarily reconnect sessions.
- Hidden/background sessions remain connected and visible tile content remains interactive.
- Restoring a workspace never automatically exposes credentials or bypasses host/certificate verification.
- RDP airspace, focus, resizing, and DPI behavior are recorded for every supported layout family.

## M4 — v0.4 Productivity

### Scope

- SFTP directory navigation, upload, download, progress, and cancellation.
- Non-secret configuration import/export with validation and conflict handling.
- Duplicate server action and improved local diagnostics.
- Optional VNC feasibility discovery and a separate go/no-go decision.

### Exit criteria

- SFTP operations report progress and cancel without hanging the UI or corrupting session state.
- Exported files contain no passwords, private keys, passphrases, or tokens.
- Import validation rejects malformed/unsupported data without destroying existing configuration.
- Diagnostics reproduce connection failures without recording secrets.
- VNC is either isolated behind a new release decision or explicitly deferred.

## M5 — v1.0 Stable public release

### Scope

- Security review of credential handling, host verification, exports, logs, and protocol defaults.
- Regression testing across supported session types and layouts.
- Performance and resource measurements, including repeated lifecycle tests.
- Windows installer and portable ZIP.
- User, development, security, VPN/private-network/gateway, and release documentation.
- Public GitHub release with reproducible artifacts.

### Exit criteria

- All recorded MVP criteria pass on supported Windows 11 systems.
- Ten mixed sessions are measured against the engineering target; twenty remain a stretch target and are not promised.
- No open critical/high security defect or known data-loss defect remains.
- Installation, upgrade, portable launch, and uninstall behavior are tested.
- Documentation distinguishes verified capabilities from limitations and unmeasured targets.

## Critical path

```text
Repository/solution
   ├── CI ───────────────────────────────────────────────┐
   ├── Domain models → JSON + credentials → Server UI     │
   └── RDP spike → RDP adapter → Tabs → v0.1              │
                                      ↓                   │
                    SSH + terminal → v0.2 ←───────────────┘
                                      ↓
                         Layout spike → v0.3
                                      ↓
                         SFTP/import/export → v0.4
                                      ↓
                    Security/performance/packaging → v1.0
```

UI components, infrastructure, tests, and documentation can proceed in parallel where `TASKS.md` dependencies allow. Shared contracts and RDP/SSH integration require architecture review.

## Working cadence

1. Select only a task whose dependencies are complete.
2. Create/claim its GitHub issue and use a separate branch or worktree.
3. Deliver the smallest vertical slice satisfying its acceptance criteria.
4. Run the required tests and record any real-machine evidence honestly.
5. Update the task status and decisions, then submit a pull request.
6. Stop and review at each release gate before expanding scope.

## Next implementation slice

Complete real Linux acceptance for the isolated **RD-020** SFTP preview under issue #29. Keep the task In progress until upload/download, large-file progress, cancellation, overwrite, permissions, disconnects, and concurrent sessions pass with disposable files on a documented endpoint. RD-019 remains the v0.3 gate and RD-022 remains blocked. Authenticated RDP/Linux validation is still required; advanced layouts remain blocked on RD-016, and packaging remains behind security/performance qualification. Local preview, migration, generated-key, fake-transport, and simulated-GUI checks do not satisfy those gates.
