# Legacy `.ap21` projects (M2) live acceptance: explicit V21.1 upgrade on save

## Candidate and scope

On 2026-12-09 the candidate was the M2 working tree on `feat/legacy-ap21` (on top of the probe
commit `d766a13a`): `save_project` `saveAsNewVersion`, the V21-project guards, upgrade remediation,
legacy archive naming and lifecycle contract `2.1` ([F-0003](../../../adr/fork/F-0003-explicit-v21-project-upgrade.md)).
The Debug build compiled against the installed V21.1 Openness API (`21.1.0.0`); the default suite
(10,168) and the packaging suite (39) passed on it.

| Binary under test | SHA-256 |
| --- | --- |
| `TiaMcpServer.dll` | `f5e992129822a790b9b3cdc62ada978336fa1c201a2812dc567341f9bafd91f8` |
| `openness-worker/TiaMcpServer.OpennessWorker.exe` | `71016daa29853e59cf30489a8fa7f3329128d1b8c9b87355c8a36d7c476bbc1c` |

The server ran as a child stdio process of the stdlib MCP client used for M1 and M3 (no elicitation
capability), in `full` mode. The fixture was the M2.0 probe's disposable V21 project (`LegacyV21.ap21`,
created with the V21 API: one S7-1500 `PLC_Legacy`, tag table `LegacyTags`), which the user opened in
their V21.1 UI Portal; the server bound to it. Raw requests and responses stay in the private working
area. The native probe is in [inputs/2026-12-09-legacy-ap21-probe](inputs/2026-12-09-legacy-ap21-probe/README.md).

## Results

| Check | Outcome |
| --- | --- |
| `bind_project` to the user-opened `.ap21` project | Verified; `get_project_status` path `.ap21`, not modified, `version` `""`. |
| `save_project` dry run, unmodified | Preview without guards; no destination. |
| `plc_write create_tag_table M2Live` | Applied. |
| `save_project` dry run, modified | Info guard `project_save_requires_upgrade` with the remediation. |
| `save_project` (no opt-in) | Failed: `worker_operation_failed` carrying Portal's "Saving the project/library would change the minimum required version from TIA Portal V21 to TIA Portal V21.1", followed by the remediation (save with `saveAsNewVersion:true`, or close without saving). The project stayed `.ap21` and modified. |
| `archive_project` dry run, Compressed, `saveBeforeArchive:false` | Effect `archivePath` `LegacyLive.zap21`; info guard `archive_without_save`. |
| `archive_project` (same) | Failed natively: "Operation is not possible while project has unsaved changes, please save the project before performing 'Archive'"; no archive written. |
| `save_project` `saveAsNewVersion:true` dry run | Acknowledge guard `project_version_upgrade`; `destinationProjectPath` the `.ap21_1` sibling; `rebindsToDestination:true`. |
| `save_project` `saveAsNewVersion:true` | Applied; result path `LegacyV21.ap21_1`; verification succeeded (`isModified:false`). The folder holds `LegacyV21.ap21_1` and no `.ap21`. |
| After the upgrade | `get_project_status` path `.ap21_1`; `list_tag_tables` includes `M2Live`; `list_portals` shows the user Portal's project as `.ap21_1`, bound and verified. |

## Corrections made after the run

- The refusal category is `worker_operation_failed`, not `engineering_rejected` as the first
  documentation and FakeWorker fixture stated: lifecycle methods are `ProjectLifecycle`, not
  `ProjectMutation`, so the shared classifier keeps them `worker_operation_failed` even though
  `EngineeringProjectVersionException` derives from `EngineeringTargetInvocationException`. The
  remediation, selected by the typed `engineeringError`, was applied as designed. Docs, ADR and fixture
  were corrected.
- Portal refuses to archive any project with unsaved changes (already recorded for V21 on 2026-10-03),
  so a changed V21 project cannot be archived until it is upgraded or its changes are discarded. The
  archive and close remediation texts were made operation-specific.

Neither correction changes the save or upgrade path that was exercised.

## Not covered

The `.zap21` archive name through the server (the attempted archive was refused for unsaved changes;
the native probe shows the name for an unmodified V21 project); read-write elicitation of the upgrade
(the scripted client has no elicitation support; covered by tests); close-with-save refusal live;
`save_project_as` of a V21 project through the server (native behavior in the probe); global
libraries; local sessions.
