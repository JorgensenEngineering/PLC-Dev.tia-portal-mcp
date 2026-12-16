# F-0007: Pre-V21 projects open only as an upgraded copy on an explicit open_project opt-in

**Status:** Accepted
**Decided:** 2026-12-15   **Recorded:** 2026-12-15
**Area:** platform
**Current home:** [Projects older than V21](../../SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md#projects-older-than-v21)
and the [guarded lifecycle contract](../../ARCHITECTURE.md#guarded-lifecycle-contract).

## Context

The server refused project files older than V21 before Portal. A native probe on V21.1 with copies of a V18 and a
V20 project showed that `Projects.Open` refuses them ("Compatibility error … can only be opened with a software
product of the same version") and writes nothing, while `Projects.OpenWithUpgrade` opens an upgraded copy: a new
sibling of the source folder, `<folder>_V21_1\<folder>_V21_1.ap21_1`, named after the folder and suffixed `_1` when
that folder exists (never overwritten), plus a `.backup` folder and an upgrade log in the parent and log files in the
source folder. The source project file is kept. Upgrades took 3 minutes for 126 MB and 12–13 minutes for 1.4 GB,
beyond the 5-minute default worker timeout.

## Decision

- `open_project` gains `upgrade`. With it, the worker calls `OpenWithUpgrade` instead of `Open`; no new tool or
  worker method. A pre-V21 file without it, or `upgrade` with a V21/V21.1 project or a local session, is a
  `validation_error` naming the choice.
- Any `.apNN`/`.apNN_M` below 21 is a pre-V21 project file; whether Portal can upgrade that version is Portal's call.
- Portal chooses the destination. Previews predict the copy only while `<folder>_V21_1` is free and describe the
  rest as info guards (`project_upgrade_creates_copy`, `project_upgrade_destination_exists`); no acknowledge or
  block guard, since the source is kept and read-write already confirms every lifecycle call.
- The worker adopts, and the host binds, only an existing `.ap21_1` file in a sibling folder named after the
  source folder with `_V21_1`. Otherwise the worker fails `postcondition_failed` and the host `protocol_error`.
- The upgrading request alone waits 60 minutes, the largest configurable worker timeout. Lifecycle contract `2.4`.

Rejected: a separate `upgrade_project` tool (same pipeline, more surface); predicting and enforcing Portal's exact
folder name (observed once per collision case, so the binding follows Portal's result instead); the configured
timeout with a warning (a timeout mid-upgrade leaves Portal's state unknown and needs a server restart to raise).

## Consequences

- Users can open V18/V20 projects without the Portal UI; the binding follows the copy, as for `save_project_as`.
- The one-timeout-per-request rule has a single exception: an upgrading `open_project`. MCP clients need a tool
  timeout above 60 minutes for large upgrades.
- Only V18 and V20 sources are qualified natively; the MCP path is qualified live with a V18 project. Portal
  wrote no upgrade log for that small project, so the log is project-dependent.
- Global libraries (`.al18`/`.al20`), archives (`RetrieveWithUpgrade`), UMAC-protected projects and other versions
  are unprobed and stay refused or unqualified.

## Evidence

- [Live MCP acceptance](../../superpowers/acceptance/reports/2026-12-15-pre-v21-open-upgrade-live.md).
- [Raw probe evidence](../../superpowers/acceptance/reports/inputs/2026-12-14-pre-v21-upgrade-probe/README.md); probe
  source `scripts/probes/pre-v21-upgrade/`.
