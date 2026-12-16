# Legacy `.ap21` native probe (M2.0, 2026-12-09)

Probe: `scripts/probes/legacy-ap21/` (standalone, no MCP host or worker). English UI. Every run
started its own headless Portal and worked only in a scratch folder (`<scratch>`); no other Portal was
attached or listed.

| Run | Build | What ran |
| --- | --- | --- |
| `fixture` | V21 API (`21.0.0.0`) | Created `LegacyV21.ap21` (S7-1500 `6ES7 513-1AL02-0AB0/V2.9`, tag table `LegacyTags`), a compressed `LegacyArchive.zap21` and the global library `LegacyLibV21.al21` with one folder. `project.Version` was `""`. |
| `run-1` | V21.1 API (`21.1.0.0`) | Cases L1–L11 and L4, each on a fresh copy of the fixture. |
| `v21-open-check` | V21 API | Re-opened five V21.1 results in V21. |

Each journal step records the native return or exception separately from postconditions (path,
`Version`, `IsModified`, tag tables, file listings with size and UTC write time).

| # | Question | Native outcome | Postcondition |
| --- | --- | --- | --- |
| L1 | `Projects.Open(.ap21)` in V21.1 | Returned. | Opens directly: path stays `.ap21`, `Version` `""`, `IsModified` false. Opening writes only the transient `.info` file (removed on close); the `.ap21` is untouched. |
| L2 | `Save(None)`, unmodified | Returned. | No file changed. V21 re-opens it. |
| L3 | `Save(None)` after a V21-compatible change (new tag table) | **`EngineeringProjectVersionException`**: "Saving the project/library would change the minimum required version from TIA Portal V21 to TIA Portal V21.1. Use ProjectSaveMode.SaveAsNewVersion to save as new version." | Nothing written; the project stays modified; a re-open shows the change was not persisted. |
| L4 | Parameterless `Save()` after the same change | Same exception, in 12 ms. | No dialog, no block (watchdog not triggered); nothing written. |
| L5 | `Save(SaveAsNewVersion)` after a change | Returned. | **In-place upgrade with a new extension:** `LegacyV21.ap21` is gone, `LegacyV21.ap21_1` holds the change, `project.Path` follows it, `ProjectInfo.txt` is rewritten. The old V21 file is not kept. |
| L6 | `Save(SaveAsNewVersion)`, unmodified | Returned. | No-op: still `.ap21`, nothing written; V21 re-opens it. |
| L7 | `Projects.OpenWithUpgrade(.ap21)` | Returned. | Same as `Open`: no upgrade at open, path `.ap21`, not modified. |
| L8 | `Project.SaveAs` of a legacy project | Returned. | The copy is **`LegacyCopy.ap21_1`** and the open project switches to it; the source `.ap21` is untouched. |
| L9 | Compressed `Archive`, bare name and `LegacyOutNamed.zap21_1` | Both returned. | Bare name: no extension (as for current projects). The `.zap21_1` name produced **`LegacyOutNamed.zap21`**: Portal writes the legacy archive extension for a legacy project. |
| L10 | `Retrieve` and `RetrieveWithUpgrade` of the `.zap21` | Both returned. | Both give `LegacyV21.ap21`, not modified; nothing is upgraded until a save. V21 re-opens the retrieved project. |
| L11 | `GlobalLibraries.Open(.al21)`, change, `Save(None)`, change, `Save(SaveAsNewVersion)` | Open returned; `Save(None)` threw the same `EngineeringProjectVersionException` text; `SaveAsNewVersion` returned. | Same pattern as projects: `LegacyLibV21.al21` is replaced by `LegacyLibV21.al21_1`. |
| V1 | V21 opens the V21.1 results | `.ap21` from L2, L6 and L10 returned; `.ap21_1` from L5 and L8 threw `EngineeringTargetInvocationException` "The specified path '…' is invalid." | An upgrade cannot be undone for V21. |

## Run 2: latest CPU revision (`fixture-2`, `run-2`)

`fixture-2` used `6ES7 513-1AM03-0AB0`: the V21 catalog offers firmware V3.0, V3.1, V4.0 and V4.1, and
the fixture CPU is V4.1; the V21.1 catalog adds V4.2. `run-2` repeated L1–L11 (same outcomes as run 1)
and tried one change type per fresh copy, each saved with `ProjectSaveMode.None`:

| # | Change | `Save(None)` |
| --- | --- | --- |
| L3 | Create a tag table | `EngineeringProjectVersionException` |
| X1 | Change an existing tag's logical address | `EngineeringProjectVersionException` |
| X2 | Rename an existing tag table | `EngineeringProjectVersionException` |
| X3 | `CreateFB` (SCL) | `CreateFB` itself refused ("only supports the programming language 'ProDiag'"); nothing changed, so the save was a no-op. Inconclusive. |
| X4 | Add a second CPU with the same firmware V4.1 (supported by V21) | `EngineeringProjectVersionException` |
| X5 | Add a CPU with firmware V4.2 (V21.1 only) | `EngineeringProjectVersionException` |

The refusal text is identical in every case ("Saving the project/library would change the minimum
required version from TIA Portal V21 to TIA Portal V21.1"). Through Openness, any saved change to a
V21 project needs the V21.1 format, independent of V21.1-only features such as firmware V4.2.

Kept for the [legacy `.ap21` live acceptance](../../2026-12-09-legacy-ap21-live.md) and
[F-0003](../../../../../adr/fork/F-0003-explicit-v21-project-upgrade.md). Each run folder holds
`journal.jsonl` (one line per native step) and `summary.json` (the per-case observations). No MCP
envelopes.
