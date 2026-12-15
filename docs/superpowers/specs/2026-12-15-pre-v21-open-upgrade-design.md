# Design: open pre-V21 projects through an explicit `open_project` upgrade

Status: accepted for implementation on `feat/pre-v21-projects` (2026-12-15).
Evidence: the pre-V21 upgrade probe (`scripts/probes/pre-v21-upgrade/`, kept inputs
`docs/superpowers/acceptance/reports/inputs/2026-12-14-pre-v21-upgrade-probe/`).

## Problem

The server refuses project files older than V21 before Portal. TIA Portal V21.1 cannot `Open` them
("Compatibility error … can only be opened with a software product of the same version"), but
`Projects.OpenWithUpgrade` opens an upgraded copy. Users with V18/V20 projects currently have to upgrade them
in the Portal UI first.

## Native behavior the design rests on (V18 and V20 sources, V21.1)

- `OpenWithUpgrade(file)` returns the opened upgraded project. The copy is a new sibling folder of the source
  folder, `<parent>\<folder>_V21_1\<folder>_V21_1.ap21_1`, named after the source **folder**, not the file.
- When `<folder>_V21_1` exists (an earlier upgrade or unrelated content), Portal writes `<folder>_V21_1_1` and
  leaves the existing folder untouched. Further collisions are unprobed.
- Portal also writes `<folder>_V21_1.backup\` and an upgrade log `<folder>_V21_1__<build>_<n>.txt` into the
  parent, and log files under `<folder>\Logs`. The source project file is kept.
- Duration: 161–189 s for 126 MB, 723–764 s for 1.4 GB. Disk: the case directory grew to about 2.6× the source.
- The opened copy can report `IsModified:true` (V18) or `false` (V20). `Save(ProjectSaveMode.None)` saves it in
  place; closing without saving keeps the upgraded file on disk.

## Decisions

1. **Opt-in on `open_project`.** New boolean `upgrade` (default false). No new tool, no new worker method:
   the worker's `open_project` gains `WorkerRequest.Upgrade` and calls `Projects.OpenWithUpgrade` instead of
   `Projects.Open`.
2. **Strict pairing of flag and file family.**
   - A pre-V21 project file without `upgrade:true` is a `validation_error` whose message names the opt-in.
   - `upgrade:true` with a V21/V21.1 project or a local-session file is a `validation_error`.
   - `upgrade` on any other lifecycle tool does not exist (host item check mirrors `saveAsNewVersion`).
3. **Which old versions.** Any `.apNN`/`.apNN_M` with NN below 21 is a pre-V21 project file
   (`EngineeringFileExtensions.IsPreV21Project`). Whether Portal can upgrade a given version is Portal's
   decision (write-safety model); only V18 and V20 are qualified, the docs say so.
4. **Destination is Portal's.** The host predicts `<parent>\<folder>_V21_1\<folder>_V21_1.ap21_1` for the
   preview only when `<folder>_V21_1` does not exist; otherwise `destinationProjectPath` is null and an info
   guard says Portal picks a suffixed folder. The binding always follows the project Portal returns.
5. **Target-identity check of the result** (worker before adoption, host again before binding): the returned
   project is a current (`.ap21_1`) file that exists, its folder is a sibling of the source folder (same
   parent), differs from it, and starts with `<folder>_V21_1`. Otherwise the worker fails `postcondition_failed`
   (project left open, inspect) and the host refuses to bind (`protocol_error`).
6. **Guards (info only).** `project_upgrade_creates_copy` always on an upgrade preview: names the source, the
   predicted copy, the backup folder and log, the logs written into the source folder, the observed durations
   and the 60-minute request limit. `project_upgrade_destination_exists` when `<folder>_V21_1` exists. No
   acknowledge or block guard: the source file is preserved, Portal never overwrites, and read-write already
   confirms every lifecycle call. Existing source guards (worker-owned source close, local-session sources)
   apply unchanged.
7. **Timeout (user decision 2026-12-15).** The `open_project` request with `upgrade:true` waits up to
   60 minutes (the configured maximum) whatever `--worker-timeout-minutes` says; every other request keeps the
   configured timeout. A timeout still kills the worker and invalidates the binding; Portal may still be
   upgrading, so the timeout guidance says to inspect Portal and the parent folder before retrying.
8. **Contract.** Lifecycle contract `2.4`. Read-write confirmation names the upgrade and the expected copy.
9. **Stubs.** `ProjectComposition.OpenWithUpgrade(FileInfo)` is added to the reference stubs and the reference
   probe; `ref/` is regenerated.

## Out of scope (logged)

Pre-V21 global libraries (`GlobalLibraries.OpenWithUpgrade`, `.al18`/`.al20`) and library archives
(`RetrieveWithUpgrade`), project archives (no project retrieve tool exists), UMAC-protected projects, missing
products, Multiuser server projects and local sessions of old versions, versions other than V18 and V20.

## Tests

- Contracts: `IsPreV21Project`, prediction, placement check and timeout selection.
- MCP protocol (FakeWorker `guarded-lifecycle` fixtures): opt-in required, flag refused on current files,
  preview guards and predicted destination, existing-folder preview, apply binds the copy and keeps the source,
  suffixed copy, misplaced result refused before binding.
- Existing pins: lifecycle contract `2.4`, tool schema, guard catalog.

## Documentation

ADR-0035 (decision), project operations reference, ARCHITECTURE lifecycle and timeout notes, AGENTS.md
lifecycle bullet and timeout rule, client-configuration guide (`MCP_TOOL_TIMEOUT` above 60 minutes for
upgrades), improvement log. Live MCP acceptance with a V18/V20 copy follows as a separate, authorized run.
