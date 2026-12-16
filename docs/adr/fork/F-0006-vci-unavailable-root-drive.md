# F-0006: VCI mapping access refuses a workspace whose root drive is unavailable

**Status:** Accepted
**Decided:** 2026-12-14   **Recorded:** 2026-12-14
**Area:** vci
**Current home:** [VCI reference](../../SupportedOperations/VCI_OPERATIONS_SUMMARY.md#scopes-files-and-formats) and [Architecture](../../ARCHITECTURE.md#vci-reads-and-writes).

## Context

A copy of a customer project migrated from V18 to V21 crashed the probe's TIA Portal V21.1
(`NonRecoverableException`) when it enumerated a VCI workspace's mappings; V21 read all 327 mappings. The
Portal diagnostic report placed the failure in Portal's VCI layer: `GetWorkspaceMappedObjects` →
`HandleInvalidOperationException` → `CreateMappedWorkspaceObjectBrowsable` → `Enumerable.First`
("Sequence contains no elements", rethrown as "No exception expected in this code path."). The workspace
root was on a network drive letter not mapped on that computer. With the letter mapped to empty folders,
V21.1 read every mapping. A synthetic project then isolated the trigger: with the root's drive letter
unmapped, V21.1 terminated already on `MappedObjects.Count`, while V21 counted and enumerated and refused
only `GetStatus` ("invalid file path"); a missing folder on an available drive worked on both versions.

## Decision

- Before any `MappedObjects` access the worker classifies the workspace root with `VciRootAvailability`:
  a drive-letter root whose drive root does not exist is unavailable. Nothing else is classified.
- `list_workspaces` reports `mappingCount: null` and a conditional `diagnostic` for such a workspace and
  still counts the others (`vci_read` contract `1.2`). `list_mappings`, write previews and the mapping writes
  (`export`, `sync_to_workspace`, `sync_to_project`, `delete_mapping`) refuse with `worker_operation_failed`
  naming the drive, without a Siemens exception type, before Portal is asked.
- `delete_workspace` and roots on an unreachable UNC share stay unchecked: they are untested.

Rejected: refusing whenever the root folder is missing (proven safe on an available drive, so broader than
the evidence); failing all of `list_workspaces` (hides the healthy workspaces); leaving the crash to Portal (it
terminates the user's attached Portal and its unsaved work).

## Consequences

- The guard depends on the worker computer's view of the drive; the decision is per call, with no cache.
- A Portal update that fixes the VCI layer makes the guard a refusal of a readable workspace; re-qualify it
  on later Portal versions before keeping it.
- The production "UserTextRangeListData" refusal of `list_mappings` remains a separate open item.

## Evidence

- [VCI unavailable-root-drive report](../../superpowers/acceptance/reports/2026-12-14-vci-unavailable-root-drive.md).
- [Probe evidence](../../superpowers/acceptance/reports/inputs/2026-12-14-vci-unavailable-root-drive-probe/README.md);
  probe source `scripts/probes/vci-migrated-mappings/`.
