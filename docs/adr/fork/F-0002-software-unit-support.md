# F-0002: Standard and safety software units resolve through one locator, with Portal as the authority

**Status:** Accepted
**Decided:** 2026-12-09   **Recorded:** 2026-12-09
**Area:** plc
**Current home:** [Software units](../../ARCHITECTURE.md#software-units-softwareunitlocator) and the
[PLC operations summary](../../SupportedOperations/PLC_OPERATIONS_SUMMARY.md).

## Context

Blocks and types under `PLC/Units/<Unit>/...` already resolved, but each resolver, the tree walker
and the cross-reference reader carried its own loop over `PlcUnitSystemGroup.Units` only. The safety
unit, a separate `SafetyUnits` composition that every F-CPU has, was invisible, and tag tables were
read and written only under the PLC root. Native probes on V21.1 (commit `68f136f2`) showed
that unit names are unique across both kinds, tag-table names are unique across the root and all
units, and the safety unit exposes the same content groups and settable properties as a standard unit
but has no native create or delete.

## Decision

- One worker locator enumerates and finds a PLC's standard and safety units as `PlcUnitBase` with a
  kind. Every unit-aware path uses it; no caller loops over a unit composition itself.
- Safety units are readable and writable wherever standard units are. The server adds no
  safety-specific guard: Portal accepts or refuses each native call (ADR-0012, ADR-0021).
- Tag tables take an explicit optional `unitName` selector instead of a path prefix. Omitted, writes
  stay at the PLC root and inventories list the root and every unit.
- A unit owner is part of tag-table identity everywhere identity is compared: preview state,
  execution evidence and verification keys. It is absent at the root, so root payloads keep their
  shape.
- Units are managed by five `plc_write` operations on the existing direct-apply pipeline, not a new
  tool. The safety unit's missing native create and delete is reported as `target_kind_unsupported`
  before any native call; it is an absent API, not a guard.
- A unit delete or rename keys the unit's own content roots, so it supersedes earlier items inside
  the unit; relations are keyed under their unit.

## Rejected alternatives

- **A `Units/<Unit>` prefix in `folderPath`.** A tag-table folder may legally be named `Units`, so
  the path would be ambiguous.
- **Root-only `list_tag_tables` by default.** It would hide unit tables from a caller who does not
  know units exist; the owner member makes the wider default unambiguous.
- **Matching unit tables by name alone, relying on Portal's name uniqueness.** Identity would then
  rest on an unverified Portal invariant; owner-scoped keys cost nothing and survive a rename race.
- **Separate code paths for safety units.** They share the native surface; a second path would
  drift and need its own tests.
- **A preview guard refusing to delete a unit that others relate to.** Portal deletes it and leaves
  the relations dangling without failing; ADR-0021 allows only an informational preview guard.

## Consequences

- A new unit-aware feature goes through `SoftwareUnitLocator`; enumerating `Units` directly would
  silently skip the safety unit again.
- Tag-table identity comparisons must include the owner. A key or match that drops `unitName` can
  let a unit item supersede, or be confused with, a root item.
- Writes in a safety unit are unqualified beyond Portal's own acceptance; F-signature and safety
  program consistency remain the engineer's responsibility.
