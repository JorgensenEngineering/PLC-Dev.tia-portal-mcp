# F-0004: V21 global libraries are upgraded to the V21.1 format only on an explicit save_global opt-in

**Status:** Accepted
**Decided:** 2026-12-11   **Recorded:** 2026-12-11
**Area:** platform
**Current home:** [V21 libraries in TIA Portal V21.1](../../SupportedOperations/LIBRARY_OPERATIONS_SUMMARY.md#v21-libraries-in-tia-portal-v211)

## Context

F-0003 left V21 (`.al21`) global libraries without an upgrade option: every `library_write` save uses
`ProjectSaveMode.None`, which Portal V21.1 refuses after any change (probe case L11), so a changed V21
library could not be saved through the server. A library probe (cases G1–G7) showed the upgrade path
matches projects (`Save(SaveAsNewVersion)` replaces `X.al21` with `X.al21_1`, the library stays open at
the new path; unchanged libraries are untouched) but archiving differs: Portal keeps the requested archive
name for V21 libraries instead of substituting the legacy extension, and refuses to archive unsaved changes.

## Decision

- `save_global` gains `saveAsNewVersion`, the only library path to `ProjectSaveMode.SaveAsNewVersion`.
  Every other save, `close_global` with save included, keeps `ProjectSaveMode.None`.
- The worker accepts a moved library only at the exact `.al21_1` sibling and reports it with the new
  identity and `upgradedFromPath`; any other path change is `postcondition_failed` with `saved:true`.
- Previews describe the upgrade with the info guards `library_version_upgrade` and
  `library_save_requires_upgrade`. Library guards stay non-interactive: read-write already asks once for
  every call with a lifecycle item, and its confirmation names the upgrade.
- Version refusals keep the shared classification (`engineering_rejected`; library writes are
  ProjectMutation) and gain a remediation selected by the Siemens exception type.
- `archive_global` naming is unchanged for V21 libraries.

Rejected: an implicit upgrade on save (irreversible for V21, moves the file); an opt-in on `close_global`
(saving first covers it); an acknowledge guard (would add a second prompt to an already prompting call);
renaming V21 library archives to `.zal21` by analogy with projects (Portal writes the requested name).

## Consequences

- Narrows F-0003's last consequence: a changed `.al21` library can now be saved, only with the opt-in.
- `ProjectSaveMode.SaveAsNewVersion` may appear only behind the two opt-ins (`DeterministicSaveGuardTests`).
- Legacy detection rests on the `.al21` extension; an unreadable modified flag counts as possibly modified.
- Library write contract `2.2`.

## Evidence

- [V21 library live acceptance](../../superpowers/acceptance/reports/2026-12-11-legacy-al21-live.md).
- [V21 library probe evidence](../../superpowers/acceptance/reports/inputs/2026-12-11-legacy-al21-probe/README.md)
  and case L11 in the [legacy `.ap21` probe evidence](../../superpowers/acceptance/reports/inputs/2026-12-09-legacy-ap21-probe/README.md).
