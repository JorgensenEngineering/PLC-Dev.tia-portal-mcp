# F-0003: V21 projects are upgraded to the V21.1 format only on an explicit save_project opt-in

**Status:** Accepted
**Decided:** 2026-12-09   **Recorded:** 2026-12-09
**Area:** platform
**Current home:** [V21 projects in TIA Portal V21.1](../../SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md#v21-projects-in-tia-portal-v211)
and the [guarded lifecycle contract](../../ARCHITECTURE.md#guarded-lifecycle-contract).

## Context

F-0001 retargeted the fork to the V21.1 API and made every save use `ProjectSaveMode.None`, leaving
the behavior of V21 (`.ap21`) projects unqualified. A native probe (commit `d766a13a`) built a genuine
V21 fixture with the V21 API and ran it through V21.1: projects open and archives retrieve directly;
after any change, `Save(None)` and parameterless `Save()` throw `EngineeringProjectVersionException`
and write nothing. That holds for every change type tried, not only V21.1 features: a tag edit, a
renamed tag table and a second CPU with V21-supported firmware V4.1 were refused like a CPU with the
V21.1-only firmware V4.2; `Save(SaveAsNewVersion)` replaces `X.ap21` with `X.ap21_1` in place, which V21 then
refuses to open; `SaveAs` writes a V21.1 copy; compressed archives of V21 projects are named `.zap21`.
Global libraries behave the same way.

## Decision

- The server never upgrades a V21 project implicitly. Every save keeps `ProjectSaveMode.None`, so
  Portal's refusal stops save, close-with-save and archive-with-save of a changed V21 project; the
  failure (`worker_operation_failed` with the typed `engineeringError`, as the shared classifier
  reports lifecycle methods) names the choice instead of hiding it.
- `save_project` gains `saveAsNewVersion`. It is the only path to `ProjectSaveMode.SaveAsNewVersion`,
  allowed for standalone projects only, and its preview fires an acknowledge guard, so read-write asks.
- After an upgrade the worker accepts the moved identity only for the exact `.ap21_1` sibling, and the
  binding follows it through the same resolved-path transition as `save_project_as`.
- Compressed archives of V21 projects are named with the extension Portal writes.

## Rejected alternatives

- **Upgrade automatically on save.** The upgrade is irreversible for V21 and changes the file the
  binding names; a save must not do that as a side effect.
- **Parameterless `Save()` as the opt-out.** It behaves like `ProjectSaveMode.None` but depends on an
  overload whose behavior is only documented, not chosen; the explicit mode stays.
- **Opt-in on `close_project` and `archive_project` too.** Two irreversible paths more for the same
  effect; saving first with the opt-in, then closing or archiving, covers them.
- **A block guard on V21 saves without the opt-in.** Portal refuses them itself without writing
  anything (ADR-0021); an info guard and the remediation suffice.

## Consequences

- `ProjectSaveMode.SaveAsNewVersion` may appear only behind the opt-in (`DeterministicSaveGuardTests`).
- Legacy detection rests on the `.ap21` extension; `project.Version` is empty for V21 and V21.1 alike.
- Global libraries get no upgrade option yet; a changed `.al21` cannot be saved through the server.
