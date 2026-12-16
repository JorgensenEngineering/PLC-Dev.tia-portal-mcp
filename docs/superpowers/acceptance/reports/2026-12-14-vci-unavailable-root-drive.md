# VCI workspace on an unavailable drive: Portal V21.1 crash, root cause and server guard

## Scope

The IMPROVEMENT_LOG item "VCI `list_mappings` on a migrated project" asked which mapping breaks
`list_mappings` on projects migrated to V21.1. On 2026-12-14 a standalone native probe read the VCI mappings
of a copy of a customer project migrated from V18 to V21 on TIA Portal V21.1 and, as a control, V21, then
isolated the trigger on a synthetic project. The server guard that followed was checked live through the MCP
server. The decision is [F-0006](../../../adr/fork/F-0006-vci-unavailable-root-drive.md); the native evidence and
per-case table are in [inputs/2026-12-14-vci-unavailable-root-drive-probe](inputs/2026-12-14-vci-unavailable-root-drive-probe/README.md).

## Native findings

- On the migrated copy, whose workspace root is on a network drive letter not mapped on the probe computer,
  **V21.1 terminated** (`NonRecoverableException`) while enumerating `Workspace.MappedObjects`. Portal's
  diagnostic report: `GetWorkspaceMappedObjects` → `HandleInvalidOperationException` →
  `CreateMappedWorkspaceObjectBrowsable` → `Enumerable.First`, "Sequence contains no elements", rethrown as
  "No exception expected in this code path.".
- V21 read the same 327 mappings (FCs, instance DBs, FBs, global DBs, all `SimaticML`); only `GetStatus` refused
  each with "invalid file path or access to the file path is denied".
- With the drive letter mapped (`subst`) to empty folders, V21.1 read all 327 mappings and every step.
- Synthetic project, both versions: a missing mapped file or a missing root folder on an available drive is
  read normally (V21.1 reports `WorkspaceFileMissing`). With the root's drive letter unmapped, **V21.1
  terminated on `MappedObjects.Count`**, while V21 counted and enumerated.

The trigger is the unavailable drive, not the migration. The production refusal "UserTextRangeListData is not
available" seen on 2026-12-09 did not reproduce and stays open.

## Live MCP check

Candidate: branch `fix/vci-list-mappings-migrated` working tree on `main` `2032f188`, Debug build against the
V21.1 Openness API; the full default suite (10,232) passed.

| Binary under test | SHA-256 |
| --- | --- |
| `TiaMcpServer.dll` | `754593783d7c62ef1edd30108ae82d9a9267457e42f237b88579280f8a616d40` |
| `openness-worker/TiaMcpServer.OpennessWorker.exe` | `ec5be6583fa002a5b97cfecb3fc317d2440ecc7998a884c4c19f6411b18470cc` |

The stdlib MCP client ran the server in `full` mode against the user's TIA Portal V21.1 UI instance (no
project open). The server opened the synthetic project whose workspace root is on an unmapped drive letter,
and closed it without saving. A first attempt timed out in `open_project` while the Openness access dialog for
the rebuilt worker was unanswered; it opened nothing.

| Call | Outcome |
| --- | --- |
| `open_project` | Applied. |
| `vci_read list_workspaces` | Succeeded, contract `1.2`: the workspace with `mappingCount: null` and the `diagnostic` naming the drive. |
| `vci_read list_mappings` and `list_workspaces` in one call | `list_mappings` failed as `worker_operation_failed` with the refusal naming the drive and the remedy; the second item still succeeded. |
| `vci_write delete_mapping` dry run | Refused at the root with the same `worker_operation_failed` message, before planning. |
| `get_project_status` | The project was still open: the attached Portal survived every call. |
| `close_project` `saveBeforeClose:false`; `list_portals` | Applied; the user's Portal stayed running with no project open. |

## Limits

- Only drive-letter roots are classified. `delete_workspace` on an unavailable drive and roots on an
  unreachable UNC share are unchecked and untested.
- The guard keys on the drive root's existence as the worker computer sees it; a drive that exists but denies
  access was not tested.
- The live check used the synthetic project; the migrated customer project was probed natively only.
