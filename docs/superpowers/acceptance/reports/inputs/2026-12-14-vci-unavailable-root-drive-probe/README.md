# VCI unavailable-root-drive native probe (2026-12-14)

Probe: `scripts/probes/vci-migrated-mappings/` (standalone, no MCP host or worker). English UI. The same source
builds against the V21.1 API (`VciMappingsProbeV211.exe`) and the V21 API (`VciMappingsProbeV21.exe`). Every run
started its own headless Portal and worked only on copies in a scratch folder (`<scratch>`).

| Folder | Build | What ran |
| --- | --- | --- |
| `migrated-project/derived-summary.json` | V21.1, V21 | A copy of a customer project migrated from V18 to V21 (`.ap21`, one VCI workspace, 327 `SimaticML` mappings of FCs, instance DBs, FBs and global DBs), its workspace root on a network drive letter not mapped on the probe computer. Three runs: V21.1 and V21 with the drive unavailable, and V21.1 with the drive letter mapped (`subst`) to a scratch folder holding only the expected empty folders. Derived only: project, folder, block and file names are removed and paths replaced by `<path>`. |
| `migrated-project/crash-report-excerpt.json` | V21.1 | Exception types, messages and the top stack frames from the Portal diagnostic report written when the V21.1 run terminated. |
| `synthetic-v211`, `synthetic-v21` | V21.1, V21 | A scratch project with one tag table exported to a workspace on the local drive: reopened with the mapped file moved away (R1), the whole root folder moved away (R2), and restored (R3). |
| `drive-v211`, `drive-v21` | V21.1, V21 | The same fixture with the workspace root on a drive letter mapped with `subst` to a scratch folder: reopened with the letter unmapped (D1) and mapped again (D2); the letter is unmapped at the end. |

| Case | V21 | V21.1 |
| --- | --- | --- |
| Migrated project, root drive unavailable | `MappedObjects` enumerates all 327 mappings; object, parent chain, directory, file name and format read for every mapping; `GetStatus` refuses each with "invalid file path or access to the file path is denied" | **`MappedObjects` enumeration terminates the Portal** (`NonRecoverableException`) |
| Migrated project, drive mapped to empty folders | not run | All 327 mappings and every step read, `GetStatus` included |
| Synthetic R1 mapped file missing / R2 root folder missing | `Count` and enumeration work | `Count` and enumeration work; status `WorkspaceFileMissing` |
| Synthetic D1 root drive unavailable | `Count` and enumeration work; `GetStatus` refuses ("invalid file path") | **`MappedObjects.Count` terminates the Portal** |
| Synthetic D2 drive available again | `Equal` | `Equal` |

Runs not kept: one synthetic run stopped because the probe created the workspace before its root folder
existed (Portal requires the folder), and one drive run timed out at Portal start while the Openness access
dialog was unanswered. Kept for the [VCI unavailable-root-drive report](../../2026-12-14-vci-unavailable-root-drive.md)
and [F-0006](../../../../../adr/fork/F-0006-vci-unavailable-root-drive.md). No MCP envelopes.
