# Plan: software unit support (M3)

**Decided (2026-12-08):** full software-unit parity plus unit management. Safety units are readable
and writable, with Portal deciding what it accepts. Follow-up record: `docs/IMPROVEMENT_LOG.md`,
"Open: software unit support". Origin: the V21.1 retarget plan (PR #1, commit `b6793446`).

| Step | Delivers |
|---|---|
| **M3.0 probes** | native behavior of unit create/rename/delete, setters, relations, safety units, unit content, compile |
| **PR 3a, content parity** | standard and safety units everywhere content already works, unit tag tables, unit details, `list_software_units` |
| **PR 3b, management** | create, update and delete software units; create and delete unit relations |

## Context

**Already supported:** blocks and types under `PLC/Units/<Unit>/...` (`BlockTargetResolver`,
`PlcTypeTargetResolver`), unit nodes in the project tree, unit tag tables and blocks in
cross-references, and a `PlcUnit` path segment in VCI.

**Gaps:**
- PLC tag read/write (`TagTableReader`, `TagTargetResolver`, `TagMutationService`) only sees `plcSoftware.TagTableGroup`.
- Safety units (`PlcUnitSystemGroup.SafetyUnits`) are visited nowhere.
- VCI `Children(PlcSoftware)` never yields units and has no unit case.
- Tree unit nodes have `Details = null`.
- No unit lifecycle or relation operations.
- `LibraryWriteTargets` resolves tag tables only at the PLC root.
- `compile_check` has only `block` and `plc` scopes.

**V21.1 API surface (reflection, `Siemens.Engineering.Step7` 21.1.0.0):**
- `PlcUnitBase` (both kinds): `Name`, `Author`, `NamespacePreset` get/set; `Comment` (MultilingualText);
  `Relations`; `BlockGroup`, `TypeGroup`, `TagTableGroup`, `ExternalSourceGroup`, `PlcAlarmTextlistGroup`.
- `PlcUnit`: `Delete()`. `PlcSafetyUnit`: no `Delete`.
- `PlcUnitComposition`: `Create(name)`, `CreateFrom(MasterCopy[, MasterCopyMode])`, `Find(name)`.
  `PlcSafetyUnitComposition`: `Find(name)` only.
- `PlcUnitRelationComposition`: `Create(relatedObject, UnitRelationType)`, `Find(relatedObject)`.
  `PlcUnitRelation`: `RelatedObject` get/set, `RelationType` get, `Delete()`.
- `UnitRelationType`: `SoftwareUnit`, `NonUnitDB`, `TODB`. `UnitAccessType`: `Published`, `Unpublished`.

## M3.0 probes (evidence in `docs/superpowers/evidence/2026-12-09-software-units/`)

**Status: run 2026-12-09, all nine answered.** Consequences for PR 3a/3b:
- An F-CPU always has one safety unit (default name `SafetyUnit`). There is no native route to create
  one (`EngineeringNotSupportedException`) and no delete. `create_software_unit` always creates a
  standard unit; `delete_software_unit` on a safety unit reports `target_kind_unsupported`.
- Rename, `Author`, `NamespacePreset` and `Comment` work on both kinds, so `update_software_unit`
  supports both. Relations work on both.
- Unit names are unique across both kinds; tag-table names are unique across the PLC root and all
  units. `SoftwareUnitLocator.Find` therefore returns at most one match (keep `target_ambiguous` as a
  defensive check). Unit tag selectors still carry `unitName` to resolve the owning group, and keys keep
  it.
- Each unit has its own default tag table.
- Block unit access is the attribute `Access` (`Published`/`Unpublished`); `Namespace` is readable.
- Units of both kinds are `ICompilable`, so `compile_check` gains a unit scope.
- Relations: Portal refuses duplicates but accepts nonexistent targets. Deleting a unit leaves incoming
  relations in other units dangling, so the delete preview also lists incoming relations
  (preview-only info guard `plc_unit_has_incoming_relations`, next to `plc_deletes_unit_contents`).

The original questions follow for reference.

A standalone net48 probe on its own headless V21.1 Portal and a scratch project with an F-CPU
(`scripts/probes/software-units/`). Native returns and exceptions are journaled separately from
postconditions.

1. **Inventory:** units and safety units on a fresh F-CPU; does a safety unit exist or appear?
2. **Create/rename:** `Units.Create`, then `Name` set and read back.
3. **Setters:** `Author`, `NamespacePreset` and `Comment` items on a standard unit, and on a safety unit if one exists.
4. **Relations:** `SoftwareUnit` and `NonUnitDB` relations, `Find`, `RelatedObject` set, `Delete`.
5. **Safety unit creation:** generic `IEngineeringComposition.Create` on `SafetyUnits`.
6. **Name uniqueness:** a duplicate standard name, and a standard unit with a safety unit's name.
7. **Unit content:** tag table and tag in a unit, an FC imported into a unit; how unit access (`Published`/`Unpublished`) and `Namespace` are exposed on blocks.
8. **Compile:** `ICompilable` on a unit, and its result.
9. **Delete:** a unit with content and with an incoming relation; what happens to the relation.

## PR 3a: content parity

- A shared `SoftwareUnitLocator` in the worker: standard and safety units as `PlcUnitBase` with a kind;
  `Find` fails `target_ambiguous`/`target_not_found`. It replaces the unit loops in
  `BlockTargetResolver`, `PlcTypeTargetResolver`, `ProjectTreeSnapshotWalker`, `CrossReferenceReader`
  and `CrossReferenceTargetResolver`; `PlcUnit`-typed members become `PlcUnitBase` where only shared
  members are used.
- A `unitName` selector on `plc_read list_tag_tables` and every tag write; a `unitName` member in
  `TagTableInfo` and `TagMutationResultInfo` (explicit null at the root). Unit tags get their own
  keys in `PlcExecutionLedger`, `PlcVerificationPolicy` and `PlcWorkingState`.
- Unit details in the tree (`unitKind`, `comment`, `author`, `namespacePreset`, `relations`); block
  and type nodes add `namespace` and `unitAccess` (per probe 7).
- New read operation `plc_read list_software_units`.
- VCI expands units; `LibraryWriteTargets` resolves unit paths; a `compile_check` unit scope if
  probe 8 finds `ICompilable`.
- Contract: `plc_read` 1.0 → 1.1.

### PR 3a deviations (as implemented)

- **`unitName` is conditional, not explicit null.** `TagTableInfo`, `TagMutationResultInfo`,
  `PlcWriteExecutionTargetInfo` and the preview `PlcTargetIdentity` omit `unitName` at the PLC root
  (registered in `ConditionalMemberRegisterTests`), so root payloads keep their shape. Keys are
  scoped in `PlcExecutionLedger` (table key `root`/`unit:<name>`) and `PlcWorkingState`;
  `PlcVerificationPolicy` derives its keys from the ledger and needed no change.
- **`TagTableReader.ReadAll` stays root-only.** Its only caller is the Network hardware tag index;
  IO tag matching inside units is a follow-up.
- **VCI unit expansion is deferred** (decision taken without a probe of unit-scoped VCI
  workspaces). Logged as a follow-up rather than shipped untested.
- **`library_write` unit placement is deferred.** `LibraryWriteTargets`, `LibraryTypeWriter`,
  `LibraryTypeTargets` and `LibraryWritePlanReader` resolve blocks, types and tag tables at the PLC
  root only (the plan wrongly assumed blocks and types already resolved units there). Unit support
  needs a `plcUnitName` selector across master-copy and type operations and a `library_write`
  contract change, so it is a follow-up for that tool rather than tag-table-only parity here.
- **Tree: no `unitAccess`.** The tree walker reads typed properties only (source contract), and
  block unit access is the attribute `Access`; the tree adds `UnitKind`, `Author`,
  `NamespacePreset` and block `Namespace`. `unitAccess` belongs with `list_software_units` or a
  follow-up.

## PR 3b: management

### PR 3b deviations (as implemented)

- `plcName` is optional, as for the tag operations (an omitted name that matches several PLCs is
  `target_ambiguous`), rather than required.
- The relation target field is `relatedObject` (the native property name), not `relatedName`;
  `comment` is `[{culture, text}]` and is checked against project languages (create) or the unit's
  comment (update) before any setter.
- A second preview guard, `plc_unit_has_incoming_relations`, describes relations other units keep to
  a deleted unit (Portal leaves them dangling; probe U9).
- `create_software_unit` creates standard units only; there is no kind input, because a PLC has at
  most its one built-in safety unit and Openness offers no create for it.

Five `plc_write` operations on the direct-apply pipeline: `create_software_unit`,
`update_software_unit` (rename, comment, author, namespacePreset), `delete_software_unit`,
`create_unit_relation`, `delete_unit_relation`. Safety units are allowed in all five; without a
native create/delete route those two report `target_kind_unsupported` with the reason. A preview-only
`plc_deletes_unit_contents` info guard; a unit delete supersedes earlier items under that unit; a
silently ignored rename fails `postcondition_failed`. Contract: `plc_write` 3.0 → 3.1.

## Docs

ADR `0030-software-unit-support.md`; `docs/ARCHITECTURE.md`; `docs/SupportedOperations/{PLC,VCI}_OPERATIONS_SUMMARY.md`;
remove the software-unit entry from `docs/IMPROVEMENT_LOG.md` when delivered.

## Verification

Offline: default suite, `Category=Packaging`, stub build (stubs gain the unit surface), docs check.
Live: a disposable V21.1 project with standard and safety units, through the MCP sandbox, with a report
in `docs/superpowers/acceptance/reports/`. Prune plans and evidence before merge.
