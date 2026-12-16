# V21.1 guard re-qualification: archive containment, rename read-backs and the VCI SimaticSD guard

## Scope

Four guards rested on TIA Portal V21 observations (IMPROVEMENT_LOG, V21.1 retarget follow-ups). On
2026-12-11 a standalone native probe repeated each guard's native operation on TIA Portal V21.1 and, as a
control, on V21. Then a live MCP check covered the one changed behavior on V21.1. The decision is
[F-0005](../../../adr/fork/F-0005-v21-1-guard-requalification.md); the raw journals and per-case table are in
[inputs/2026-12-11-guard-requalification-probe](inputs/2026-12-11-guard-requalification-probe/README.md).

## Native probe results

| Guard | Native operation repeated | V21 | V21.1 | Outcome |
| --- | --- | --- | --- | --- |
| `archive_inside_project_folder` (lifecycle block) | `Project.Archive` into the project folder, a subfolder, a nested subfolder; compressed and uncompressed | Explicit `EngineeringTargetInvocationException` "A project directory that already exists cannot be saved"; no archive; subfolder and marker intact after save, close and re-open | Same | **Retired.** The reported silent subfolder deletion did not reproduce on either version. |
| `update_tag` rename read-back | `PlcTag.Name` set to another tag's name and to a case variant | Returns; name unchanged | Same | Kept |
| `update_subnet` rename read-back | Subnet rename to another subnet's name and a case variant, in `ExclusiveAccess` + transaction (the worker's shape) and without | Returns (and commits); name unchanged | Same | Kept |
| VCI `SimaticSD` safety-OB refusal | `Workspace.ExportObject` of a runtime group's SCL `CyclicInterrupt.Safety` OB (matches the guard predicate) with the worker's path form | `SimaticML` refused as inconsistent; `SimaticSD` **`NonRecoverableException`** (the probe's Portal ended) | `SimaticML` and `SimaticSD` refused: "not exportable", also after a clean compile | Kept: on V21.1 the guard only changes the refusal text; the historical real-project OB is untested there. |

The main safety block (F_FBD) exported as `SimaticSD` on both versions, so the export call shape was valid.

## Live MCP check (archive guard retired)

Candidate: branch `feat/v21-1-guard-requalification` working tree on `main` `ddacdb96`, Debug build against
the V21.1 Openness API.

| Binary under test | SHA-256 |
| --- | --- |
| `TiaMcpServer.dll` | `06f90e62cbeaba2719bcf796d2cb776de867570a8f8c49688ecac3a5e70f1b8f` |
| `openness-worker/TiaMcpServer.OpennessWorker.exe` | `2976afc8e146d1dc93d67f3910b690b0a5e4cbd917cb4d3690776b4d13d6a742` |

The stdlib MCP client from M1–M4 ran the server in `full` mode against the user's V21.1 UI Portal (no
project open). The server opened a disposable copy of the M1 acceptance project and closed it without
saving at the end.

| Check | Outcome |
| --- | --- |
| `archive_project` dry run into the project folder | Preview, no guards; effect `archivePath` inside the folder. Lifecycle `contractVersion` `2.2`. |
| `archive_project` into the project folder, `saveBeforeArchive:false` | Attempted failure (`success:false`, `error:null`): `worker_operation_failed` with Portal's "A project directory that already exists cannot be saved. Select a different path." |
| Same into a subfolder holding a marker file; again with `saveBeforeArchive:true` | Same failure each time. No archive in the project folder; the subfolder and marker intact; the project stayed unmodified. |
| `archive_project` into an outside folder (control) | Applied; `G4.zap21_1` written; verification succeeded. |
| `close_project` `saveBeforeClose:false` | Applied. |

The failure document carries category and message only, not the typed `engineeringError`; this holds for
every lifecycle failure and is logged in IMPROVEMENT_LOG.

## Limits

- The VCI case used a synthetic runtime group, not the historical real-project OB from the
  [V21.0 evidence](2026-12-02-vci-direct-apply-native-evidence.md). V21.1 compiled-state exports used the
  unrooted path form; the OB's "not exportable" refusal precedes the path check (the main block's export in
  the same run reported a path error instead).
- In one V21.1 run, compiling the F-PLC right after a successful VCI export of its main safety block hung for
  seven minutes until the probe's Portal was stopped; unattributed and logged.
- Read-write prompting and local sessions were not exercised (archive is standalone-only).
