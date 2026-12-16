# F-0005: V21.1 re-qualification retires the archive containment guard and keeps three native-behavior guards

**Status:** Accepted
**Decided:** 2026-12-11   **Recorded:** 2026-12-11
**Area:** write-safety
**Supersedes:** [ADR-0027](../0027-direct-project-lifecycle-apply.md)'s archive containment check before dispatch. Its other decisions still apply.
**Current home:** [Project lifecycle safety](../../SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md#safety-and-session-binding), the [VCI reference](../../SupportedOperations/VCI_OPERATIONS_SUMMARY.md), and the PLC and Network rename read-backs.

## Context

F-0001 retargeted the fork to TIA Portal V21.1 and logged four guards whose evidence came from V21:
the lifecycle block guard `archive_inside_project_folder` (added on a report that Portal silently deletes
an archive subfolder), the VCI `SimaticSD` refusal for an SCL safety cyclic-interrupt OB (a V21 exporter
crash), and the `update_tag` and `update_subnet` rename read-backs (silently ignored colliding renames).
One standalone probe repeated each guard's native operation on V21.1 and, as a control, on V21.

## Decision

- Retire `archive_inside_project_folder` (host guard and worker check). V21 and V21.1 refuse archive
  output in the project folder, a subfolder, a nested subfolder and uncompressed mode with an explicit
  `EngineeringTargetInvocationException` ("A project directory that already exists cannot be saved"),
  write no archive and leave the subfolder intact through save, close and re-open. Under the write-safety
  rule an explicit refusal belongs to Portal. Lifecycle contract `2.2`.
- Keep the VCI `SimaticSD` guard. A synthetic runtime group's OB matching the guard predicate reproduced
  the V21 crash (`NonRecoverableException`); V21.1 refused the same export before and after a clean compile
  ("not exportable"). On V21.1 the guard changes only the refusal text, and the historical real-project OB
  is untested there; a wrong removal would crash the user's Portal.
- Keep both rename read-backs: V21 and V21.1 still return from a colliding rename (also a case variant,
  inside or outside a transaction) without renaming.

Rejected: keeping the archive guard as a convenience (duplicates Portal's refusal, ADR-0012); retiring the
VCI guard on synthetic evidence alone (asymmetric cost: an unchanged message versus a Portal crash).

## Consequences

- An archive into the project folder now reaches Portal: previews show no block guard, and with
  `saveBeforeArchive:true` the save has already run when Portal refuses.
- The containment helper remains for the VCI workspace-root check, renamed `ProjectFolderContainment`.
- Open follow-ups (IMPROVEMENT_LOG): the VCI guard on a real-project OB, an unattributed compile hang after a
  VCI export of a main safety block, and lifecycle failure documents that omit `engineeringError`.

## Evidence

- [Guard re-qualification report](../../superpowers/acceptance/reports/2026-12-11-guard-requalification.md).
- [Raw probe evidence](../../superpowers/acceptance/reports/inputs/2026-12-11-guard-requalification-probe/README.md);
  probe source `scripts/probes/guard-requalification/`.
