# RelayDeck Agent Instructions

## Required reading

Before making changes, read:

1. `AGENTS.md`
2. `docs/SPECIFICATION.md`
3. `docs/ARCHITECTURE.md`
4. `docs/TASKS.md`
5. Relevant entries in `docs/DECISIONS.md` and `docs/ROADMAP.md`

## Mandatory workflow

1. Read the required documents before making changes.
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

## Task contract

Every task in `docs/TASKS.md` and every new implementation issue must specify:

- Objective.
- Allowed scope.
- Dependencies.
- Acceptance criteria.
- Required tests.
- Completion status.

Do not start a task unless its dependencies are complete. If work reveals a dependency or scope problem, stop and update the issue/task plan before expanding the change.

## Ownership lanes

| Lane | Typical task IDs | Coordination requirement |
| --- | --- | --- |
| Architecture/coordination | RD-001, RD-003, RD-006, contract reviews | Own shared models/interfaces and decision records |
| RDP | RD-006, RD-008, RD-016, RD-017 | Coordinate early with UI on hosts and lifecycle |
| SSH | RD-011, RD-012, RD-013, RD-020 | Coordinate terminal bridge and host-key UX with UI |
| UI | RD-007, RD-009, RD-014, RD-017, RD-018 | Do not place protocol or persistence logic in views |
| Infrastructure | RD-004, RD-005, RD-021 | Preserve secret exclusion and schema compatibility |
| QA/distribution | RD-002, release validation, RD-024, RD-025 | Record real results; never infer interactive success from CI |

One agent may work in multiple lanes, but only one agent should claim a given task at a time.

## Change boundaries

- `RelayDeck.Core` must not reference WPF, WebView2, COM, SSH.NET, or Infrastructure.
- Protocol projects must not reference `RelayDeck.App` or each other.
- Do not add interfaces for hypothetical features without a current consumer.
- RDP and SSH work must follow the security invariants in `docs/ARCHITECTURE.md`.
- Advanced layout work is blocked until the RDP layout spike is accepted.
- VNC is optional and deferred; do not include it in unrelated tasks.

## Security and test data

- Never commit passwords, private keys, tokens, credential exports, or real test-server secrets.
- Use local, ignored configuration or environment-specific secret injection for real tests.
- Never print secrets in logs, test output, issues, pull requests, or screenshots.
- Do not weaken SSH host-key or RDP certificate verification to make a test pass.

## Completion checklist

Before marking a task Done:

- All acceptance criteria are satisfied and within allowed scope.
- Required automated tests have actually run and passed.
- Real-machine checks are recorded separately where required.
- No unrelated files or behavior changed.
- Documentation, decisions, and task status are current.
- Known limitations and unverified targets are explicit.
- The change is submitted through a pull request for review.
