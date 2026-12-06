# RelayDeck Task Backlog

## How to use this backlog

- Convert a task to a GitHub issue before starting it and record the issue number beside its status.
- Status values: **Done**, **Ready**, **In progress**, **Blocked**, **Not started**. “Ready” means dependencies are complete; “Not started” is used for future tasks whose dependencies remain.
- One task should normally produce one focused pull request. Large later-phase tasks may be split into child issues, but each child must repeat the six required fields below.
- Update status only with evidence. Do not mark real-machine, security, or performance checks complete from unit tests alone.
- This workstation has an ignored, workspace-local .NET 10 SDK 10.0.404; contributors may use any compatible .NET 10 SDK selected by `global.json`.

## Current queue

1. **RD-001** — Repository and solution bootstrap (Done — issue #1; PR #2).
2. **RD-002**, **RD-003**, **RD-006** — eligible parallel follow-ups after RD-001.
3. Stop at the RD-006 RDP feasibility gate before finalizing session hosts or advanced workspace design.

---

## RD-000 — Product and implementation planning

- **Objective:** Convert the supplied product brief into architecture, release, decision, and task guidance.
- **Allowed scope:** `AGENTS.md` and `docs/` planning files only; no application implementation.
- **Dependencies:** None.
- **Acceptance criteria:** Required planning documents exist; roadmap preserves the specified releases; RDP risk is gated before layout work; every implementation task contains the six required fields.
- **Required tests:** Verify file presence, cross-references, task IDs, and scope consistency; confirm no code or test result is claimed.
- **Status:** Done.

## RD-001 — Repository and solution bootstrap

- **Objective:** Create a reproducible .NET 10 solution and the prescribed project/test structure.
- **Allowed scope:** Root solution/build files, `.gitignore`, `README.md`, `LICENSE`, `Directory.Build.props` if needed, empty project skeletons under `src/` and `tests/`; no protocol or feature implementation.
- **Dependencies:** RD-000; .NET 10 SDK installed locally.
- **Acceptance criteria:** All specified projects target appropriate .NET 10 Windows frameworks; project references follow `ARCHITECTURE.md`; MIT license is present; `RelayDeck.sln` builds; empty xUnit test projects run; GitHub remote is configured without committing secrets.
- **Required tests:** Run `dotnet restore`, `dotnet build`, and `dotnet test` on Windows and record actual SDK/version output.
- **Status:** Done — issue #1; PR #2.

## RD-002 — Windows CI baseline

- **Objective:** Build the solution and run automated tests on every pull request and main-branch push.
- **Allowed scope:** `.github/workflows/`, CI-specific build/test settings, and CI documentation; no packaging or interactive protocol claims.
- **Dependencies:** RD-001.
- **Acceptance criteria:** `windows-latest` restores, builds, and tests with .NET 10; failures fail the workflow; logs are retained; credentials and local test configuration are neither required nor printed.
- **Required tests:** Run the workflow on a test pull request and verify both a successful run and deliberate failure reporting, then remove the deliberate failure.
- **Status:** Done — issue #3; PR #4. CI success and deliberate failure behavior verified.

## RD-003 — Core domain models and validation

- **Objective:** Implement protocol-independent profiles, groups, session/workspace state, and validation without UI or protocol dependencies.
- **Allowed scope:** `RelayDeck.Core`, `RelayDeck.Core.Tests`, and D-003 in `DECISIONS.md`; no RDP/SSH implementations or secret-bearing persisted fields.
- **Dependencies:** RD-001.
- **Acceptance criteria:** Stable profile/session IDs and protocol-independent OS handling are represented; RDP/SSH ports and required fields are validated; credential references contain no secret payload; session transitions reject invalid/late operations; Core has no forbidden dependencies.
- **Required tests:** xUnit coverage for valid/invalid profiles, transition paths, stable IDs, workspace ordering, and serialized secret exclusion.
- **Status:** Done — issue #5; PR #6. 28 Core tests passed locally.

## RD-004 — Versioned local JSON persistence

- **Objective:** Reliably load and save server, workspace, and settings data without secrets.
- **Allowed scope:** `RelayDeck.Infrastructure`, related Core store contracts/models, and automated tests; no Credential Manager interop or UI dialogs.
- **Dependencies:** RD-003.
- **Acceptance criteria:** Schema versions and migrations are explicit; writes use temporary files and atomic replacement where supported; missing files create safe defaults; malformed files are not silently overwritten; save/load preserves non-secret data and stable IDs.
- **Required tests:** Round-trip, default, malformed JSON, interrupted-write simulation, migration, and secret-exclusion tests using temporary directories.
- **Status:** Done — issue #7; PR #8. 13 integration tests and GitHub CI passed.

## RD-005 — Windows Credential Manager store

- **Objective:** Store, retrieve, update, and delete remembered passwords/passphrases through profile-linked opaque references.
- **Allowed scope:** `RelayDeck.Infrastructure`, credential contracts, and Windows-only tests; no protocol connection logic or real user credentials.
- **Dependencies:** RD-003.
- **Acceptance criteria:** Secrets never enter JSON or logs; non-remembered credentials are not persisted; duplicate profiles handle references safely; deletion cannot remove a credential still referenced elsewhere; missing credentials produce an actionable result.
- **Required tests:** Windows integration tests with disposable dummy credentials and cleanup, plus unit tests for reference ownership and error mapping.
- **Status:** Done — issue #9; PR #10. Real Windows Credential Manager lifecycle test passed.

## RD-006 — RDP ActiveX feasibility spike

- **Objective:** Validate embedded Microsoft RDP hosting and identify constraints before final session/workspace architecture.
- **Allowed scope:** Minimal RDP adapter/spike UI in `RelayDeck.Protocols.Rdp` and `RelayDeck.App`, ignored local test configuration, and D-003/D-004 findings; no polished shell, layouts, or production persistence.
- **Dependencies:** RD-001 and access to a documented RDP test environment.
- **Acceptance criteria:** Demonstrate one and five independent embedded sessions; test tab-like hide/switch, resize, focus, keyboard/mouse, DPI, NLA, certificate failure, disconnect, and disposal; document airspace/re-parenting findings and resource observations; finalize or revise the proposed session contract.
- **Required tests:** Recorded real-machine checklist for all spike cases plus repeated open/close cycles. No real server addresses, accounts, passwords, or screenshots containing secrets may be committed.
- **Status:** Blocked — issue #11. Five local ActiveX hosts passed construction/security/switch/resize/disposal checks; authenticated endpoint validation remains required.

## RD-007 — Application shell and server management

- **Objective:** Build the compact WPF shell, sidebar, search-ready server list, and add/edit/delete server workflows.
- **Allowed scope:** `RelayDeck.App` views/view models and UI tests; use Core/Infrastructure contracts without changing protocol adapters; advanced settings remain collapsed.
- **Dependencies:** RD-003, RD-004, RD-005, and the locally verified portion of RD-006. This authorizes preview implementation only, not release sign-off.
- **Acceptance criteria:** Users can add/edit/delete RDP profiles with essential fields first; port defaults follow protocol; password/key input is never persisted by the view model; double-click raises a connect request; light-theme baseline is usable and workspace receives most window space.
- **Required tests:** View-model validation/command tests, persistence integration tests, and manual Windows UI checks for navigation, validation, credential prompting, and error display.
- **Status:** Done — issue #15. Server add/edit/delete/duplicate, search, credential prompting, and clean WPF shutdown were exercised locally.

## RD-008 — Production RDP session adapter

- **Objective:** Turn the accepted spike into a reliable RDP session implementation.
- **Allowed scope:** `RelayDeck.Protocols.Rdp`, narrow session contract updates, and protocol tests; no split/grid layout or SSH work.
- **Dependencies:** RD-003, RD-005, and the locally verified portion of RD-006. Real RDP acceptance remains release-blocking under RD-006/RD-010.
- **Acceptance criteria:** NLA and certificate behavior match security requirements; clipboard works; drive redirection defaults off; resize/dynamic resolution and lifecycle events work; multiple controls are independent; late events are ignored; disconnect/dispose occurs on the correct thread.
- **Required tests:** Automated event/state tests where isolateable and real RDP tests for authentication, certificates, redirection defaults, resizing, focus, failure mapping, reconnect, and repeated cleanup.
- **Status:** In progress — issue #16. The preview adapter, secure settings, STA lifecycle, polling grace period, and stale-attempt protection are implemented. Six network-free STA regressions cover dismissed and token-cancelled credential prompts, concurrent cancelled lifecycle operations, retry/disconnect gate release, and disposal before ActiveX activation. Disposal now cancels pending lifecycle work through a linked lifetime token, and concurrent callers share the same cleanup task; both behaviors failed bounded regressions before the fix. The full local Release suite passed with 34 Core and 160 integration tests. These tests do not contact an endpoint; authenticated RDP acceptance remains open.

## RD-009 — Session coordinator and tabbed workspace

- **Objective:** Coordinate multiple simultaneous sessions and present them in a responsive tabbed interface.
- **Allowed scope:** `RelayDeck.App` session coordinator, tab strip/view models, and integration tests; protocol internals remain in their adapters.
- **Dependencies:** RD-007 and the preview portion of RD-008; real multi-session acceptance remains release-blocking.
- **Acceptance criteria:** Double-click connects; tabs can be selected/closed; switching does not disconnect; closing disconnects only its client; duplicate connect behavior is defined; status/errors update asynchronously; reconnect works; no network operation freezes the UI.
- **Required tests:** Coordinator state/concurrency tests and real RDP checks for multiple sessions, rapid switching, close/reconnect, failure recovery, and UI responsiveness.
- **Status:** In progress — issue #17. Fake-session concurrency/lifecycle tests and local UI checks passed. Regressions prove that workspace-save failures during tab close and application disposal do not prevent the intended session cleanup, and concurrent disposal callers now share the same gated cleanup task after an early-return defect was reproduced. The full local Release suite passed with 34 Core and 161 integration tests. These simulated operations contact no endpoint. Real multi-RDP reconnect, focus, and responsiveness checks remain open.

## RD-010 — v0.1 release validation

- **Objective:** Verify the complete RDP prototype and produce an internal v0.1 checkpoint.
- **Allowed scope:** Release checklist, tests, documentation, and version metadata; implementation defects become separate focused issues.
- **Dependencies:** RD-002, RD-004, RD-005, RD-009, and completion of authenticated RD-006 checks.
- **Acceptance criteria:** All v0.1 roadmap exit criteria pass; five simultaneous RDP sessions are recorded; saved profiles survive restart; no secret appears in files/logs; known limitations are listed; no advanced layout claims are made.
- **Required tests:** Clean-checkout CI, clean-install smoke test, five-session lab run, session lifecycle/resource check, persistence restart test, and secret scan of test artifacts.
- **Status:** Not started.

## RD-011 — SSH transport and host-key verification

- **Objective:** Implement asynchronous SSH.NET password sessions with strict host identity handling.
- **Allowed scope:** `RelayDeck.Protocols.Ssh`, host-key persistence in Infrastructure, related Core contracts/tests, and D-005; no WebView2 UI or SFTP.
- **Dependencies:** RD-003, RD-005, and the local RD-007 shell for preview implementation under D-008. Authenticated Linux checks and RD-010/RD-015 remain release-blocking.
- **Acceptance criteria:** Password authentication and shell streams work; unknown keys require explicit trust; changed keys block pending review; host keys persist safely; cancellation/timeouts/disconnects are mapped without secret leakage.
- **Required tests:** Unit tests for key decisions and error mapping plus real Linux tests for first trust, trusted reconnect, changed key rejection, wrong password, cancellation, and remote disconnect.
- **Status:** In progress — issue #19. Preview implementation has 82 passing local Release tests and no reported NuGet dependency advisories; it remains open for real Linux acceptance.

## RD-012 — WebView2/xterm.js terminal

- **Objective:** Embed an interactive terminal connected to the SSH shell stream.
- **Allowed scope:** Terminal WebView2 host and JavaScript assets in `RelayDeck.App`, narrow SSH bridge updates, D-005, and tests; no general-purpose browser UI.
- **Dependencies:** RD-007 and the merged RD-011 transport preview under D-008. Real Linux acceptance remains separately release-blocking.
- **Acceptance criteria:** Input/output, ANSI colors, Unicode, resize, copy/paste, and multiple terminals work; messages are session-isolated; tab switching preserves the shell; WebView2/JavaScript failures are visible and disposable.
- **Required tests:** Bridge/unit tests and real Linux checks for interactive commands, colors, Unicode, resize, clipboard, background tabs, multiple terminals, failed runtime initialization, and repeated disposal.
- **Status:** In progress — issue #21. Local WebView2 checks passed for queued ANSI/Unicode output, keyboard input, single-paste clipboard shortcuts, resize, two-terminal isolation, persistent views, navigation blocking, visible missing-asset errors, initialization retry, repeated disposal, and clean exit using simulated transports. Real Linux terminal acceptance remains required.

## RD-013 — SSH key authentication and terminal hardening

- **Objective:** Add private-key authentication and complete SSH lifecycle/reconnect behavior.
- **Allowed scope:** `RelayDeck.Protocols.Ssh`, terminal/session UI integration, credential handling, and tests; no SFTP or VNC.
- **Dependencies:** RD-005, RD-012.
- **Acceptance criteria:** Supported private keys and optional remembered passphrases work; key contents are not copied into JSON; auth errors are actionable; reconnect does not accept changed keys; output cannot cross sessions; `tmux` persistence guidance is documented.
- **Required tests:** Real Linux password/key/passphrase cases, invalid key handling, reconnect/host-key tests, stream stress, and automated secret-exclusion tests.
- **Status:** In progress — issue #23. Password/private-key selection, remembered-passphrase purpose reset, generated RSA key parsing, sanitized key errors, changed-key reconnect regression, and bounded output stress coverage are implemented for the preview. Local Windows editor, passphrase-prompt, missing-key diagnostic, and clean-shutdown checks passed. Real Linux password/key/passphrase acceptance remains required.

## RD-014 — Groups, search, and themes

- **Objective:** Improve navigation and add light/dark themes without crowding the shell.
- **Allowed scope:** `RelayDeck.App`, non-secret settings/group persistence, view-model tests, and theme resources; no protocol changes.
- **Dependencies:** RD-007; may proceed in parallel with RD-011–RD-013.
- **Acceptance criteria:** Optional groups and case-insensitive search work across saved servers; theme choice persists; connection status and focus remain legible in both themes; empty states and long names remain usable.
- **Required tests:** Filtering/grouping/settings unit tests and manual contrast, keyboard navigation, long-list, restart, and empty-state checks in both themes.
- **Status:** Done — issue #25. The full local Release suite passed with 34 Core and 89 integration tests, JavaScript syntax and dependency-advisory checks passed, and the local five-host RDP check passed. Disposable-profile GUI checks covered both themes, persisted restart settings, search, grouping/collapse, focus/keyboard navigation, long lists/names, editor contrast, and clean shutdown. Native Windows title bars/scrollbars retain system styling; no remote endpoint was contacted, so protocol/release gates remain unchanged.

## RD-015 — v0.2 mixed-environment validation

- **Objective:** Verify Linux/Windows workflows and the recorded five-mixed-session MVP gate.
- **Allowed scope:** Release checklist, tests, docs, and version metadata; defects become focused issues.
- **Dependencies:** RD-013, RD-014.
- **Acceptance criteria:** SSH password/key and RDP/xrdp workflows pass; host/certificate protections remain intact; five mixed sessions are reliable; groups/search/themes pass regression; limitations and resource observations are recorded.
- **Required tests:** CI, real five-session mixed lab run, xrdp graphical session, terminal isolation, restart/persistence, security negative tests, and repeated connect/disconnect checks.
- **Status:** Not started.

## RD-016 — RDP layout feasibility spike

- **Objective:** Validate real native-host behavior for split, grid, maximize, restore, and full-screen layouts.
- **Allowed scope:** Focused spike code in RDP/App, D-004 decision update, and test evidence; no production workspace rewrite.
- **Dependencies:** RD-010.
- **Acceptance criteria:** Every proposed layout family is tested with RDP; moving/hiding/resizing hosts does not unexpectedly disconnect or lose input; airspace, DPI, focus, and full-screen constraints are documented; unsupported behavior produces an explicit design alternative.
- **Required tests:** Real RDP sessions in 1×2, 2×1, 2×2, 2×3, and 3×3 arrangements, maximize/restore cycles, DPI changes, keyboard focus, and resource observation.
- **Status:** Not started.

## RD-017 — Split, grid, maximize, and full-screen workspace

- **Objective:** Implement the accepted multi-session layout design while preserving live sessions.
- **Allowed scope:** `RelayDeck.App` workspace/layout UI, RDP host integration required by accepted D-004, and tests; no new protocols.
- **Dependencies:** RD-009, RD-015, RD-016.
- **Acceptance criteria:** All specified layouts work; users assign sessions to tiles, maximize/restore a tile, reorder tabs, and enter/exit full screen; layout changes do not unnecessarily recreate sessions; SSH terminals behave consistently.
- **Required tests:** View-model layout tests and real mixed-session regression across all layouts, maximize/full-screen, focus, resizing, DPI, close/disconnect, and repeated transitions.
- **Status:** Not started.

## RD-018 — Workspace restore, reconnect, and shortcuts

- **Objective:** Restore the prior workspace and improve session recovery/navigation.
- **Allowed scope:** Workspace persistence, reconnect policy, keyboard shortcuts, related UI/view models, and tests; secrets remain outside workspace files.
- **Dependencies:** RD-004, RD-017.
- **Acceptance criteria:** Tab order/layout/active session restore after restart; credential and host verification are never bypassed; users choose whether/when to reconnect; disconnected sessions have clear retry behavior; documented shortcuts do not conflict with remote input.
- **Required tests:** Persistence and migration tests plus manual restart, partial reconnect, missing credential, changed host/certificate, shortcut/focus, and remote-input regression cases.
- **Status:** Not started.

## RD-019 — v0.3 workspace validation

- **Objective:** Verify all multi-server workspace behavior before productivity features.
- **Allowed scope:** Release checklist, tests, docs, and version metadata; defects become focused issues.
- **Dependencies:** RD-018.
- **Acceptance criteria:** All v0.3 roadmap exit criteria pass with mixed sessions; workspace restore is safe; no session duplication or unexpected disconnection occurs; unresolved native-host limitations are explicit.
- **Required tests:** Full layout matrix, restart/restore, reconnect/failure cases, keyboard/full-screen regression, and repeated layout/session lifecycle resource checks.
- **Status:** Not started.

## RD-020 — SFTP file browser

- **Objective:** Add simple secure upload/download and directory navigation over SSH.
- **Allowed scope:** SFTP operations in `RelayDeck.Protocols.Ssh`, file-browser UI/view models in `RelayDeck.App`, and tests; no general local file-manager replacement.
- **Dependencies:** For preview implementation, the merged RD-013 SSH preview, RD-021, and the accepted D-008 sequencing revision. RD-019 remains the v0.3 release gate rather than a technical dependency of this isolated preview. Real Linux acceptance is required before this task is Done or RD-022 passes.
- **Acceptance criteria:** Directory listing/navigation, upload, download, overwrite confirmation, progress, cancellation, and actionable errors work asynchronously; local/remote paths are distinguished; secrets are not logged; file operations are isolated per session.
- **Required tests:** Automated path/error/state tests and real Linux upload/download, large-file progress, cancellation, overwrite, permissions, disconnect, and concurrent-session cases with disposable files.
- **Status:** In progress — issue #29. The full local Release suite passed with 34 Core and 152 integration tests, with no failures or skips; an STA regression constructs the real browser and pins the one-way progress binding after a window-display defect was fixed. Disposable fake-transport GUI checks covered explicit unknown-host trust, independent Alpha/Beta browsers, Enter/empty-directory/Up/Go/Refresh navigation, upload/download progress, overwrite denial and confirmation, active upload cancellation with a partial-file warning, and active download cancellation with unchanged destination bytes and no temporary file. Beta refreshed successfully after Alpha cancellations and closure, both browsers followed dark/light changes and restored the original theme, and closing the labeled main window closed the remaining browser and exited with no harness process. These simulated checks are not Linux acceptance. Real Linux upload/download, large-file progress, cancellation, overwrite, permissions, disconnect, and concurrent-session checks remain incomplete and prevent Done status.

## RD-021 — Configuration import/export, duplication, and diagnostics

- **Objective:** Add safe migration and everyday troubleshooting workflows.
- **Allowed scope:** Import/export in Infrastructure, server duplication and diagnostics UI, related Core models/tests, and documentation; no credential export or cloud sync.
- **Dependencies:** RD-004, RD-007, RD-013; may be split into child issues for import/export, duplication, and diagnostics.
- **Acceptance criteria:** Export excludes all secrets; import validates versions/data and handles ID conflicts without destroying existing profiles; duplication creates a distinct safe profile; diagnostics redact sensitive values and explain common failures.
- **Required tests:** Round-trip, malformed/unsupported import, conflict, duplicate-reference, redaction, and log/export secret scans plus manual usability checks.
- **Status:** Done — issue #27. The local Release suite passed with 34 Core and 123 integration tests; JavaScript syntax, patch-format, scoped secret-scan, and direct/transitive NuGet vulnerability checks passed. Real Windows file-dialog checks covered export, import into separate isolated storage, stable IDs, grouping/search, cleared credential references, repeat-import skipping, malformed-import byte preservation, diagnostics Explorer launch, restart persistence, Tools in both themes, and clean shutdown. Automated tests cover safe duplication, bounded/redacted logs, overlapping operations, and malformed/unsupported data. No remote endpoint was contacted; authenticated protocol and release gates remain unchanged.

## RD-022 — v0.4 productivity validation

- **Objective:** Validate productivity features and decide whether VNC enters a future release.
- **Allowed scope:** Release checklist, tests, docs, version metadata, and a time-boxed VNC feasibility note; no VNC implementation without a new approved task.
- **Dependencies:** RD-020, RD-021.
- **Acceptance criteria:** All v0.4 exit criteria pass; SFTP cancellation and import recovery are reliable; no secret-bearing artifact is produced; VNC is explicitly deferred or receives a separate architecture/task plan.
- **Required tests:** CI, real SFTP regression, import/export security tests, diagnostics review, full mixed-session smoke test, and documentation review.
- **Status:** Not started.

## RD-023 — Security and privacy review

- **Objective:** Review the complete application against its security invariants and local-first promises.
- **Allowed scope:** Security tests, threat model, documentation, and narrowly scoped fixes; systemic changes require new decisions/tasks.
- **Dependencies:** RD-022.
- **Acceptance criteria:** Credential lifecycle, JSON/migrations, import/export, logs, RDP certificates/redirection, SSH host keys, WebView2 data, and release artifacts are reviewed; no telemetry/account/cloud dependency exists; critical/high findings block release.
- **Required tests:** Secret scans, negative certificate/host-key cases, malicious/malformed import tests, permission/error cases, dependency vulnerability review, and manual privacy audit.
- **Status:** Not started.

## RD-024 — Performance and reliability qualification

- **Objective:** Measure session capacity, startup, responsiveness, and cleanup on documented hardware.
- **Allowed scope:** Benchmark/test harnesses, performance reports, and narrowly scoped fixes; no unsupported marketing claims.
- **Dependencies:** RD-022.
- **Acceptance criteria:** Cold startup and idle/session resource use are recorded separately for app, RDP, and WebView2; ten mixed sessions are measured; twenty are optional stretch evidence; repeated lifecycle tests show no persistent leak; failures and hardware are documented.
- **Required tests:** Repeated cold starts, idle measurement, ten-session mixed run, repeated open/close/layout cycles, responsiveness during network faults, and extended soak test.
- **Status:** Not started.

## RD-025 — v1.0 packaging, documentation, and release

- **Objective:** Deliver a tested Windows installer, portable ZIP, complete documentation, and public GitHub release.
- **Allowed scope:** Installer/release workflows, packaging metadata, user/contributor/security documentation, final regression checklist, and release artifacts; feature changes require new tasks.
- **Dependencies:** RD-023, RD-024.
- **Acceptance criteria:** Installer and ZIP launch on clean supported Windows 11 systems; install/upgrade/uninstall behavior is tested; licenses/third-party notices are included; docs cover RDP, SSH, xrdp, tmux, SFTP, VPN/private networks/gateways, limitations, and verified performance; artifacts reproduce from a tagged release.
- **Required tests:** Clean-machine installer and portable smoke tests, upgrade/uninstall, final protocol/layout regression, artifact checksum/signature verification where configured, CI release run, and documentation link review.
- **Status:** Not started.

## Completion rule

A release is not complete merely because its feature tasks are merged. Its RD-010/RD-015/RD-019/RD-022/RD-025 gate must also pass, and any unverified target must remain labeled as such.
