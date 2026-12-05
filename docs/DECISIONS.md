# RelayDeck Architectural Decisions

This file records decisions that affect multiple tasks. Accepted decisions can be changed only with a new entry explaining the evidence and migration impact.

## D-001 — Use the prescribed Windows/.NET stack

Status: **Accepted**
Source: supplied product specification

Decision: C# on .NET 10, WPF with lightweight MVVM, Microsoft RDP ActiveX, SSH.NET, and WebView2/xterm.js only for terminal rendering.

Consequences: RelayDeck is Windows-first and can reuse mature protocol implementations. Electron, custom protocol implementations, and external `mstsc.exe` window re-parenting are excluded.

## D-002 — Separate non-secret configuration from credentials

Status: **Accepted**
Source: supplied product specification

Decision: Versioned local JSON stores contain only non-secret configuration. Windows Credential Manager stores remembered secrets through opaque profile-linked references. SSH known-host identity is persisted separately.

Consequences: Import/export and repository diagnostics are safer. Every profile deletion, duplication, and migration task must define credential-reference behavior.

## D-003 — Keep Core small and compose in the application

Status: **Proposed**
Confirm in: RD-003 and RD-006

Decision: Core contains domain models and narrow contracts only. `App` is the composition root; no general plug-in system, service locator, microservices, or DI container is introduced by default.

Consequences: Fewer layers and dependencies. The RDP spike may require adjustments to session contracts before they are accepted.

## D-004 — Validate persistent native RDP hosts before workspace design

Status: **Proposed**
Confirm in: RD-006 and RD-016

Decision: Begin with one native host per RDP session. Prefer preserving host instances across tab and layout changes, but do not assume re-parenting or hiding is safe until tested.

Consequences: Advanced layouts are blocked on real evidence. A failed re-parenting test may constrain the layout implementation or require a different host composition.

## D-005 — Put terminal rendering in App, SSH transport in its adapter

Status: **Proposed**
Confirm in: RD-011 and RD-012

Decision: SSH.NET owns transport and host verification in `RelayDeck.Protocols.Ssh`; WebView2/xterm.js is a WPF UI adapter in `RelayDeck.App`.

Consequences: Core and SSH transport remain testable without a browser control. A narrow, session-identified bridge is required for input/output/resize and disposal.

RD-011 transport detail: host-key callbacks only compare the presented public identity with the previously persisted record. Rejected keys become pending review data; only separate explicit trust actions may add or replace a record. Changed-key replacement also checks the reviewed previous fingerprint inside the store's serialized update. This does not mark D-005's terminal portion or real Linux validation complete.

RD-012 terminal detail: the preview uses pinned, vendored xterm.js assets inside a locked-down local WebView2 virtual host. A bounded session-identified JSON/base64 bridge isolates terminal data. Local simulated-transport UI checks passed, including a regression fix that prevents Chromium and the bridge from pasting the same clipboard value twice. Failed initialization is retryable and terminal views persist across tab switches. Real Linux interaction remains required before D-005 is accepted.

RD-013 authentication detail: profiles select password or private-key authentication explicitly, while older JSON without the selection remains password-based and may retain an inert key path. Key files are loaded only from the selected path; only an optional passphrase uses the profile-linked Credential Manager entry. Changing protocol or authentication purpose removes the old remembered secret before a replacement is saved. SSH.NET authentication objects are disposed with each transport, and key parser failures become sanitized diagnostics. Generated keys and fake transports do not satisfy real Linux acceptance.

RD-020 SFTP detail: each browser uses an independent SSH connection and the established host-key review path. Remote navigation accepts rooted POSIX paths only. Overwrite decisions are explicit; downloads use a same-directory temporary file and replace the destination only after complete receipt, while uploads warn that cancellation can leave a partial remote file. Per-session serialization and cancellation preserve other sessions. The read-only transfer-progress view-model property requires an explicit one-way WPF binding, pinned by an STA window-construction regression test. Fake-transport tests and disposable GUI checks do not accept D-005 or satisfy RD-020's real Linux requirements.

## D-006 — Do not fake interactive protocol validation

Status: **Accepted**

Decision: CI builds and unit tests supplement, but do not replace, real Windows RDP and Linux SSH/xrdp checks. Performance claims require recorded measurements.

Consequences: Release gates include a documented test environment and explicit results. Unavailable real machines are reported as a limitation, never converted into passing imaginary tests.

## D-007 — Defer VNC and avoid blocking core releases

Status: **Accepted**
Source: supplied product specification

Decision: VNC receives an optional discovery task only after the multi-server workspace is stable. It has no reserved Core abstraction and does not block v1.0 unless scope is explicitly changed.

Consequences: Earlier releases remain focused and no unused “future protocol” framework is built.

## D-008 — Separate preview implementation from release validation

Status: **Accepted**

Decision: Basic shell and protocol implementation may proceed after the locally verified five-host RDP construction test. SSH transport preview work may proceed after Core, credential storage, and the local shell are available, before RD-010; it still requires the host-key protections in D-002 and the SSH security invariants. An isolated SFTP preview may proceed after the merged RD-013 SSH preview and RD-021 diagnostics, before RD-019, because it reuses the existing SSH path and does not depend on RDP host re-parenting or advanced layouts. Authenticated RDP and Linux checks remain open and block every applicable release gate. Advanced layouts remain blocked on RD-016, and preview code/artifacts must not be described as stable or user-ready.

Consequences: Development is not halted solely by unavailable external endpoints, while the specification's real-session requirements and D-006 remain intact. RD-010 explicitly depends on the authenticated RD-006 checks. RD-011 and RD-020 cannot be marked Done until their real Linux acceptance checks pass, and neither RD-010, RD-015, RD-019, nor RD-022 is advanced by fake-transport tests. RD-019 remains the required v0.3 gate; only the preview implementation order changes.

## D-009 — Replace palette resources for immediate WPF theme changes

Status: **Accepted**
Source: RD-014 implementation and WPF rendering tests

Decision: Every palette brush consumer uses `DynamicResource`; theme changes replace the brush objects in the application resource dictionary. Non-palette styles and value converters may remain static resources.

Consequences: Compiled XAML can freeze directly mutated brushes, and mixed static/dynamic consumers can produce inconsistent colors. Resource replacement avoids both behaviors and was verified with actual WPF elements and interactive light/dark switching. Existing settings fields are preserved when the theme is saved, failed saves restore the previous theme, and settings/theme data contains no credentials.

## D-010 — Migrate only allow-listed profiles and keep diagnostics local

Status: **Accepted**
Source: RD-021 implementation and local Windows validation

Decision: Configuration transfer uses a versioned envelope with explicit root, data, and profile fields; unsupported, duplicate, wrongly typed, malformed, oversized, and semantically invalid data is rejected. Credential references have no export representation and are always cleared on import. Existing profile IDs are skipped, the complete valid profile set is saved before UI state changes, and private-key paths remain non-secret configuration without key contents. Local diagnostics are best-effort, redacted, limited to current/previous 256 KiB files, and record fixed categories rather than raw exception messages.

Consequences: Profiles can move without moving credentials or SSH trust. Users must re-enter credentials and verify key paths after import. Repeating an import is safe, but existing profiles are not updated by a transfer. Diagnostics remain local and bounded, and logging failures cannot interrupt application actions. These controls do not replace authenticated protocol tests, malicious-input review, or the final security gate.

## Decision log

| ID | Decision | Status | Revisit trigger |
| --- | --- | --- | --- |
| D-001 | Prescribed Windows/.NET stack | Accepted | Platform requirement change |
| D-002 | JSON/Credential Manager separation | Accepted | Demonstrated security or portability issue |
| D-003 | Small Core and App composition root | Proposed | RD-003/RD-006 findings |
| D-004 | Persistent native RDP hosts | Proposed | RD-006/RD-016 findings |
| D-005 | SSH transport/terminal UI separation | Proposed | RD-011/RD-012 findings |
| D-006 | Real protocol/performance evidence | Accepted | Never substitute fabricated evidence |
| D-007 | VNC deferred | Accepted | Explicit release-scope decision |
| D-008 | Preview implementation is not release validation | Accepted | Authenticated RD-006 and release-gate results |
| D-009 | Dynamic palette-resource replacement | Accepted | WPF platform/theme behavior changes |
| D-010 | Allow-listed profile transfer and local diagnostics | Accepted | Migration/security findings or schema evolution |
