# Plan: support TIA Portal V21.1 projects (`.ap21_1`) on the V21.1 Openness API

**The required feature** is working with projects created in TIA Portal V21.1 (`.ap21_1`) through the V21.1 Openness API. That is **Milestone 1**, and it stands on its own. Milestones 2 (legacy `.ap21` saving) and 3 (software units) are optional and come later; nothing in Milestone 1 waits for them.

| Milestone | Status | Delivers |
|---|---|---|
| **M1: `.ap21_1` on V21.1** | **Required** | M1.0 probes, M1.1 extension catalog PR, M1.2 API retarget PR, live acceptance |
| M2: legacy `.ap21` in V21.1 | Optional, later | explicit opt-in to upgrade a V21 project |
| M3: software units | Optional, later | standard and safety units everywhere, plus unit management writes |

## Context

The server is pinned to the V21 Openness API (assembly `21.0.0.0`, `Portal V21\PublicAPI\V21\net48`), which only attaches to V21 Portals. Every project validator accepts only `.ap21`/`.als21`/`.amc21`. The development machine runs V21.1, so the server can't reach its Portals or its projects.

Findings on the development machine (read-only inspection):

- **API:** `C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48`, assembly version **21.1.0.0**, same public key token (`29bfe5fdf4ba5d3b`), same 16 DLLs, identical SimaticML schemas. V21.1 also ships a V21 compatibility API (21.0.0.0) under `Portal V21.1\PublicAPI\V21`; the resolver must not pick it.
- **Registry:** `HKLM\SOFTWARE\Siemens\Automation\Openness\21.1\PublicAPI\21.1.0.0\net48`, value `Siemens.Engineering.Base`, holds the full DLL path. The key the resolver uses today (`InstalledApps\Totally Integrated Automation Portal V21`) does not exist on this machine. The install root is in `_InstalledSW\TIAP21.1\EditionMain`, value `Path`.
- **API diff, V21 to V21.1:** additive only (+3,057 members in Base, +582 in Step7, +584 in WinCCUnified; one private enum field removed). It adds `ProjectSaveMode { None, SaveAsNewVersion }`, `Project.Save(ProjectSaveMode)`, `UserGlobalLibrary.Save(ProjectSaveMode)` and `EngineeringProjectVersionException`. That exception derives from `EngineeringTargetInvocationException`, so the shared classifier already reports it as `engineering_rejected` with `engineeringError`.
- **Extensions V21.1 registers:** `.ap21_1`, `.als21_1`, `.zap21_1`, `.al21_1`, `.zal21_1`. The local-session engineering file (`.amc21_1`?) is unconfirmed.
- `TiaPortalProcess.Path` gives each Portal's executable path, which identifies its version.
- The stub DLLs in `ref/` are **committed binaries**, and the CI and NuGet package build compiles against them.

**Decisions (confirmed by the maintainer):**
1. V21.1 only, with one worker build.
2. Legacy `.ap21` projects stay accepted input. Upgrading one on save needs an explicit opt-in (M2).
3. Retarget plus extensions. New V21.1 features are follow-ups.
4. Software units: full parity plus unit management (M3).
5. Safety units: read and write, with Portal deciding what it accepts (M3).

---

# Milestone 1: `.ap21_1` projects on the V21.1 API (required)

## M1.0 Probes (evidence in `docs/superpowers/evidence/2026-12-09-v21-1-retarget/`)

**Status: run on 2026-12-09.** Probes 1–4 are answered; the local session wasn't probed (no V21.1 Project Server). Outcomes, already reflected below:
- The V21.1 API does **not** list V21 Portals. Control: the V21 API listed the same Portal.
- Create gives `.ap21_1`, and `project.Version` is **empty** for a current project.
- A compressed archive gets no extension from Portal for either projects or libraries.
- Save-as gives `<dir>\<name>.ap21_1`. The old `*.ap??` pattern only matched through the 8.3 short name.
- Exports carry `V21.1`. Imports declaring `V21` and `V21.1` are both accepted.
- `Save(ProjectSaveMode.None)` behaves the same as `Save()` on projects and libraries.

The original questions follow for reference.

Write one small net48 probe against `PublicAPI\V21.1\net48`, in the style of `scripts/probes/plc-native-write-behavior/`. Record each native return or exception separately from postconditions.

**Fixtures:** a scratch `.ap21_1` project created in V21.1 (PLC with blocks, types and tag tables; a Unified HMI; a subnet), a scratch V21.1 global library, and a V21.1 local session if a compatible Project Server is available.

1. **Processes:** run `TiaPortal.GetProcesses()` with one V21 and one V21.1 Portal open. Which processes are listed? Can the V21 one be attached? What does `Path` show?
2. **Output extensions:**
   - `Create`: gives `.ap21_1`?
   - `SaveAs`: the copy's file name?
   - compressed `Archive`: still appends no extension, so the server must append `.zap21_1`?
   - global library: create and archive give `.al21_1` and `.zal21_1`?
   - local session: opening `.als21_1`, and the engineering path extension (`.amc21` or `.amc21_1`)
3. **SimaticML:**
   - What header does a V21.1 export carry?
   - Does an `.ap21_1` project accept an import declaring `version="V21"`? And `"V21.1"`?

   The answers set `BlockSourceGenerator.EngineeringVersion`.
4. **Save:** on an `.ap21_1` project, `Save(ProjectSaveMode.None)` behaves like `Save()`, and `UserGlobalLibrary.Save(ProjectSaveMode.None)` behaves like `Save()`.

Keep the raw call/response files under `docs/superpowers/acceptance/reports/inputs/` at the end.

## M1.1 PR: version-neutral extension catalog (lands first, safe on V21)

This PR accepts both families and doesn't depend on the API version. It can merge and release while the server still targets V21, so M1.2 is usable the moment it lands. After it lands in the fork, it can be offered upstream as a separate PR (see Fork strategy).

**New Siemens-free catalog:** `TiaMcpServer.Contracts/Paths/EngineeringFileExtensions.cs`.

| Kind | Accepted input | Produced by the server |
|---|---|---|
| Project | `.ap21_1`, `.ap21` | n/a (Portal names projects) |
| Local session | `.als21_1`, `.als21` | n/a |
| Local-session engineering | `.amc21`, `.amc21_1` (the V21.1 form is unconfirmed; narrow it after a local-session probe) | n/a |
| Project archive (appended name) | `.zap21_1`, `.zap21` | `Current…` constant: `.zap21` in this PR, `.zap21_1` in M1.2 |
| Global library | `.al21_1`, `.al21` | n/a |
| Library archive (appended name) | `.zal21_1`, `.zal21` | `Current…` constant: `.zal21` in this PR, `.zal21_1` in M1.2 |

- Predicates: `IsProject`, `IsLocalSession`, `IsLocalEngineering`, `IsGlobalLibrary`, `IsLegacy(path)`, all using `WindowsPath.GetExtension` with OrdinalIgnoreCase.
- `EnsureExtension(name, accepted, produced)` must be idempotent for every accepted suffix. In particular it must never append `.zap21` to `x.zap21_1`; the current `EndsWith` would.

**Call sites** (one pattern: replace each literal comparison with a catalog predicate):
- Host:
  - [ConfiguredProjectPath.cs](../../../TiaMcpServer/Cli/ConfiguredProjectPath.cs)
  - [ProjectBindingCheck.cs](../../../TiaMcpServer/Diagnostics/Checks/ProjectBindingCheck.cs)
  - `TiaPortalProcessCheck.cs:88`
  - [LifecycleWriteDomain.cs:88-91](../../../TiaMcpServer/ProjectLifecycle/LifecycleWriteDomain.cs#L88-L91)
  - `LifecyclePayloadContract.cs:20`
  - [ProjectBindingInspectionCatalog.cs](../../../TiaMcpServer/Tools/ProjectBindingInspectionCatalog.cs)
  - `ProjectBindingTools.cs:23`
  - [ProjectWriteTools.cs](../../../TiaMcpServer/Tools/ProjectWriteTools.cs) (tool descriptions)
  - `OpennessWorkerClient.Lifecycle.cs:163`
  - `ProjectContextPayloadContract.cs`
  - [ProjectRebindStatePayloadContract.cs:20](../../../TiaMcpServer/Worker/ProjectRebindStatePayloadContract.cs#L20)
  - `ProjectSessionBinding.cs:467,499`
  - `LibraryWriteItem.cs:35`
  - `DoctorCommand.cs:15`
- Contracts:
  - [ProjectRebindStateInfo.cs:53,71](../../../TiaMcpServer.Contracts/Project/ProjectRebindStateInfo.cs#L53)
  - [ArchiveModeNames.cs:15](../../../TiaMcpServer.Contracts/Project/ArchiveModeNames.cs#L15)
  - `LibraryWriteMethods.cs:10,168`
- Worker:
  - [TiaPortalSession.cs:429-436](../../../TiaMcpServer.OpennessWorker/Openness/Project/TiaPortalSession.cs#L429-L436)
  - `TiaPortalTargetSelector.cs:49`
  - `LocalSessionContextResolver.cs:26`

**Keep host and worker in step.** The host and the worker each work out whether a worker-opened source project will be closed (`WillCloseSource`, in `ProjectRebindStateInfo` and `ProjectRebindStatePayloadContract`). Both must use the same predicate, otherwise `.ap21_1` sources are never closed on a cross-destination open, or the host rejects the worker's answer.

**Save-as discovery bug:** [ProjectLifecycleService.cs:221](../../../TiaMcpServer.OpennessWorker/Openness/Project/ProjectLifecycleService.cs#L221) finds the copy with `Directory.GetFiles(copyDirectory, "*.ap??")`. That doesn't match `.ap21_1`. On drives that keep 8.3 short names it can still match through the short name `.AP2`, which hides the bug on some machines. Enumerate `*.ap21*` and filter with `IsProject`. Test on a path without short names.

**Tests (minimal churn):**
- `.ap21` stays valid input, so **existing fixtures don't change**.
- Add `[Theory]` cases with both families to each validator's tests.
- Update the rejection messages, which list the accepted set.
- Add FakeWorker scenarios for an `.ap21_1` project, plus `.als21_1` and the probed engineering extension.
- `EngineeringFileExtensionsTests`: casing, idempotency, `.zap21` vs `.zap21_1`, and `WindowsPath.GetExtension` emulation off Windows (the Linux CI job).

## M1.2 PR: retarget to the 21.1.0.0 API

**Build and compile references**
- [Directory.Build.props](../../../Directory.Build.props): new `TiaPortalOpennessDir`, defaulting to `C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48`. The build **ignores** `TiaPortalV21Dir` and warns when it is set. MSBuild reads environment variables as properties, so honoring it could silently compile against V21.
- [TiaMcpServer.OpennessWorker.csproj](../../../TiaMcpServer.OpennessWorker/TiaMcpServer.OpennessWorker.csproj): switch to the new property and update the error text.
- [scripts/install-local-tool.ps1](../../../scripts/install-local-tool.ps1): change the default path to V21.1 and pass `/p:TiaPortalOpennessDir`.

**Stubs, including the committed binaries**
- [reference-stubs/Directory.Build.props](../../../reference-stubs/Directory.Build.props): `AssemblyVersion` and `FileVersion` become `21.1.0.0`. The public-only `.snk` stays, because the key token is unchanged.
- Add stub surface for `ProjectSaveMode`, `Project.Save(ProjectSaveMode)`, `UserGlobalLibrary.Save(ProjectSaveMode)` and `EngineeringProjectVersionException : EngineeringTargetInvocationException`. Add matching entries to `TiaMcpServer.OpennessReferenceProbe`.
- Change the expected identity to `21.1.0.0` in [verify-reference-stubs.ps1:83](../../../scripts/verify-reference-stubs.ps1#L83) and `ReferenceStubSourceContractTests.cs:58-59`. Update [reference-stubs/README.md](../../../reference-stubs/README.md).
- **Regenerate and commit `ref/Siemens.Engineering.{Base,Step7,WinCCUnified}.dll`** with `verify-reference-stubs.ps1 -Configuration Release -Update`, following the evidence rules in `docs/development/building.md`. Without this step the NuGet worker still references 21.0.0.0 and fails at runtime: [AssemblyResolver.cs:99](../../../TiaMcpServer.OpennessWorker/Openness/Infrastructure/AssemblyResolver.cs#L99) compares the full assembly name.
- [scripts/verify-doctor-package.ps1](../../../scripts/verify-doctor-package.ps1): assert that the packaged `TiaMcpServer.OpennessWorker.exe` references `Siemens.Engineering.Base, Version=21.1.0.0`. Extend `DoctorPackageVerificationScriptTests`.

**Worker assembly resolution:** [AssemblyResolver.cs](../../../TiaMcpServer.OpennessWorker/Openness/Infrastructure/AssemblyResolver.cs)
- Candidates, in order:
  1. env `TiaPortalOpennessDir`
  2. env `TiaPortalV21Dir` (legacy)
  3. env `TiaPortalLocation` + `PublicAPI\V21.1\net48`
  4. the Openness registry value from Context (64-bit view, then 32-bit)
  5. `_InstalledSW\TIAP21.1\EditionMain\Path` + suffix
  6. the default path
- A candidate counts as complete only when `AssemblyName.GetAssemblyName(Base).Version == 21.1.0.0`. This rejects the V21 install and V21.1's compatibility folder with a clear "found 21.0.0.0 at X; V21.1 required" message.
- Resolve **once per process** (cached). Today it runs on every assembly-resolve event ([L89](../../../TiaMcpServer.OpennessWorker/Openness/Infrastructure/AssemblyResolver.cs#L89)).
- Keep the test seams (`CreateCandidatePaths`, `SelectFirstCompleteCandidate`).

**Portal selection:** no filter is needed. Probe 1 showed that the V21.1 API never lists V21 Portals, so [TiaPortalProcessInventory.cs:21](../../../TiaMcpServer.OpennessWorker/Openness/Project/TiaPortalProcessInventory.cs#L21) stays as it is. Change the message at `TiaPortalTargetSelector.cs:76` to "No running TIA Portal V21.1 instance". That message, together with the doctor warning below, is what a user with only a V21 Portal open will see.

**Host discovery and doctor**
- [TiaPortalInstallationLocator.cs](../../../TiaMcpServer/Worker/TiaPortalInstallationLocator.cs): mirror the candidate order and the version check. Add a version-reader seam to `IFileSystemService` so Linux tests can fake it.
- Update the V21 texts in `OpennessAssembliesCheck`, `TiaPortalInstallationCheck`, `OpennessGroupCheck`, `OperatingSystemCheck` and `TiaPortalProcessCheck`.
- `TiaPortalProcessCheck`: Warning when only non-V21.1 Portals are running, classified by executable path. An unreadable path counts as "unknown version", not as a failure.
- Warning when `TiaPortalV21Dir` is set.

**Deterministic saves:** `ProjectLifecycleService` (L179, L304, L328) and `LibraryWriter` (L87, L95) call `Save(ProjectSaveMode.None)` instead of the parameterless `Save()`. On `.ap21_1` projects this is identical (probe 4). For legacy projects it guarantees an exception rather than a possible modal dialog, and a refusal surfaces as `engineering_rejected`. The upgrade opt-in is M2.

**SimaticML:** keep [BlockSourceGenerator.cs:9](../../../TiaMcpServer.OpennessWorker/Openness/Block/BlockSourceGenerator.cs#L9) at `"V21"`. Probe 3 showed V21.1 accepts it for `.ap21_1` projects, and it is the safer value for legacy projects. In this PR the catalog's `Current…` archive constants switch to `.zap21_1` and `.zal21_1`; probe 2 confirmed that Portal appends no archive extension itself.

**Existing native-behavior guards** (VCI SimaticSD safety-OB refusal, archive-inside-project block, Network subnet-rename postcondition, `update_tag` rename read-back) stay unchanged. Their evidence comes from V21, and their texts keep saying "observed on V21". Re-qualifying them on V21.1 is a follow-up.

**Tests:**
- `AssemblyResolverTests`, `OpennessAssembliesCheckTests`, `TiaPortalInstallationCheckTests`, `WindowsPathCases`
- process inventory and selector tests
- `Category=Packaging` (this PR touches csproj, props, reference stubs and the package script)

## M1 documentation

- **ADR** `docs/adr/0029-target-tia-portal-v21-1.md`: V21.1 only; resolver identity and version check; the extension catalog; deterministic `Save(ProjectSaveMode.None)`; legacy `.ap21` accepted but untested until M2. Link it from `docs/adr/README.md`.
- **Requirement statements** move from V21 to V21.1, and the extension sets are listed, **only where people install, build or configure**. That keeps the fork's docs close to upstream (see Fork strategy). **Evidence statements** ("verified/observed on V21") are **not** rewritten. Files:
  - [AGENTS.md](../../../AGENTS.md): overview, the build command at L89, and a short "this fork targets V21.1" note
  - [README.md](../../../README.md): requirements and quick start, with absolute URLs only
  - the NuGet `Description` in `TiaMcpServer/TiaMcpServer.csproj:8`
  - `docs/guides/{installation,troubleshooting,mcp-client-configuration}.md`
  - `docs/development/{building,local-mcp-testing}.md`, including the upstream merge routine
  - `docs/SupportedOperations/PROJECT_OPERATIONS_SUMMARY.md`: the accepted extensions
  - `.github/pull_request_template.md`
- Other files that mention V21 stay unchanged, in particular `ARCHITECTURE.md`, `ROADMAP.md`, `SECURITY.md`, `CONTRIBUTING.md`, the other operation summaries and the issue templates. The ADR states once that the fork's requirement is V21.1.
- State plainly that legacy `.ap21` projects are accepted but their V21.1 behavior is unqualified until M2.
- The archive tag lives on `upstream`. Before `python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30`, run `git fetch upstream tag docs-archive-2026-10-30`.

## M1 verification

**Status 2026-12-09:** offline gates passed (default suite, packaging, both builds) and live acceptance ran at `48048c3b`: read-only on a migrated production `.ap21_1` project, writes and lifecycle on disposable projects. Report: `docs/superpowers/acceptance/reports/2026-12-09-v21-1-ap21-1-live.md`. Open: local sessions (no V21.1 Project Server), the VCI `list_mappings` refusal on the migrated project, and the unexercised rows listed in the report.

1. **Offline (each PR):**
   - `dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true`
   - `dotnet test TiaMcpServer.Tests --filter "Category!=Packaging"`
   - in M1.2: `--filter "Category=Packaging"`, and `verify-reference-stubs.ps1` in read-only mode passing after `-Update`

   The Linux CI job stays green.
2. **Real API build:** `dotnet build TiaMcpServer.slnx -m:1`. The log shows `…PublicAPI\V21.1\net48`, and the built worker references Base 21.1.0.0.
3. **Doctor:** reports the V21.1 install via the Openness registry source and the running V21.1 Portals. With `TiaPortalV21Dir` pointed at V21, it warns and still resolves V21.1.
4. **Live acceptance on V21.1 with the scratch `.ap21_1` project**, through the MCP sandbox (`docs/development/local-mcp-testing.md`):
   - binding: `get_project_status`; `bind_project` implicit and with an explicit `.ap21_1` path; `--project` set to `.ap21_1`
   - reads: browse, `plc_read`, `read_cross_references`, `network_read`, `hmi_read`, `library_read`, VCI read
   - writes: `plc_write`, `network_write`, `hmi_write`, `vci_write` and `library_write`, each with a dry run, an apply and a preview reference; `compile_check`
   - lifecycle:
     - `create_project` gives `.ap21_1`
     - `open_project` of `.ap21_1`
     - a cross-destination open closes a worker-owned `.ap21_1` source
     - `save_project`
     - `save_project_as` (the discovery fix)
     - `archive_project` Compressed gives `.zap21_1`
     - `close_project`
   - library: `open_global` on `.al21_1`; `archive_global` gives `.zal21_1`
   - Multiuser: the inspection actions on V21.1, and a local session `.als21_1` bind and save if a server is available
   - with a V21 and a V21.1 Portal both running: binding sees only the V21.1 Portal; with only a V21 Portal running, the error and the doctor warning are clear

   Report to `docs/superpowers/acceptance/reports/2026-12-xx-v21-1-ap21-1-live.md`.
5. Before merge: prune `docs/superpowers/{plans,specs,evidence}` (`docs: prune working files`).

---

# Milestone 2: legacy `.ap21` projects in V21.1 (optional, later)

M1 already accepts `.ap21` and never risks a modal save. M2 makes the legacy path qualified and adds the upgrade.

**Fixtures:** created with the V21 installation (an `.ap21` project, an `.al21` library, a `.zap21` archive) and probed only as copies. Someone must be present during the parameterless-`Save()` probe in case a modal dialog opens.

**Probes:**
- Does `Projects.Open(.ap21)` work in V21.1 without `OpenWithUpgrade`? What do `project.Version` and `Path` report?
- `Save(None)` on an unmodified project, after a compatible edit, and after a V21.1-only edit.
- Parameterless `Save()`: exception or modal dialog?
- `Save(SaveAsNewVersion)`: does the path change, and is the old file kept?
- Legacy `.al21`: does it open with `Open`, or only with `OpenWithUpgrade`?

**Branch A: direct open works.** Add `save_project(saveAsNewVersion=false)`.
- Standalone only; a local session gives `validation_error`.
- Lifecycle contract goes from 2.0 to 2.1. Include the flag in the preview-reference canonical request and in audit `requestedOperations`.
- Guards: `project_version_upgrade` (Acknowledge) and `project_version_upgrade_may_be_required` (Info, for saves and saves-before-close/archive without the opt-in).
- Detect a legacy project by its `.ap21` extension. `project.Version` is empty for current V21.1 projects (M1.0), so it can only add to that signal if the M2 probe shows legacy projects report a value.
- If the path changes, verify and rebind the way `save_project_as` does (`AcceptCurrentProjectIdentity`, a new `ResolvedProjectPath`, `LifecycleBindingStrategy` publishes the binding).
- Refusals keep the remediation text "save_project with saveAsNewVersion:true, or close with saveBeforeClose:false".

**Branch B: open needs an upgrade.** Without a flag, `open_project` of `.ap21` fails with a clear refusal. `open_project(upgrade=true)` calls `OpenWithUpgrade` behind an Acknowledge guard and verifies the destination path before publishing the binding, as create and save-as already do. `saveAsNewVersion` is not added.

**Tests:** lifecycle guard, preview and protocol tests; FakeWorker scenarios for refused saves and both upgrade paths; the conformance schema snapshot.

---

# Milestone 3: software units (optional, later)

The `SW.Units` API is identical in V21 and V21.1 (287 members), so M3 doesn't depend on M1 beyond the build.

**Today:** blocks and types under `PLC/Units/<Unit>/...`, unit nodes in the project tree, units in cross-references, and a VCI path segment.

**Gaps:**
- unit tag tables in `plc_read`/`plc_write`
- safety units (`PlcUnitSystemGroup.SafetyUnits`), which nothing visits
- VCI `Children` never expands units
- unit nodes in the tree have no details
- no unit lifecycle or relation operations
- `LibraryWriteTargets` resolves tag tables only at the PLC root
- `compile_check` has no unit scope

**Probes:**
- `PlcUnitComposition.Create` and `PlcUnit.Delete` (with contents and relations present), and whether a unit can be renamed
- setters for `Comment`, `Author` and `NamespacePreset` on both unit kinds
- `Relations.Create(name, UnitRelationType)` and `PlcUnitRelation.Delete` on both kinds
- any route to create or delete a safety unit (the composition exposes only `Find`)
- whether unit names are unique across standard and safety units
- how `UnitAccessType` and `Namespace` are exposed
- `ICompilable` on units

**PR 3a, content parity:**
- A shared `SoftwareUnitLocator` (standard and safety units as `PlcUnitBase`, `target_ambiguous`/`target_not_found`) replaces the loops in `BlockTargetResolver`, `PlcTypeTargetResolver`, `ProjectTreeSnapshotWalker`, `CrossReferenceReader` and `CrossReferenceTargetResolver`.
- A `unitName` selector on `list_tag_tables` and on every tag write, plus a `unitName` member in `TagTableInfo` and `TagMutationResultInfo`.
- Tags inside units get their own keys in `PlcExecutionLedger`, `PlcVerificationPolicy` and `PlcWorkingState`, so they never collide with root tags.
- Unit details in the tree (`unitKind`, `comment`, `author`, `namespacePreset`, `relations`); block and type nodes add `namespace` and `unitAccess`.
- A new read operation, `plc_read list_software_units`.
- VCI expands units; `LibraryWriteTargets` resolves unit paths; a `compile_check` unit scope if `ICompilable` exists.
- **`plc_read` contract 1.0 → 1.1** (HMI read set the precedent for additive changes).

**PR 3b, management:** five operations through the direct-apply pipeline:
- `create_software_unit`, `update_software_unit`, `delete_software_unit`
- `create_unit_relation`, `delete_unit_relation`

Details:
- Safety units are allowed in all five. Without a native create/delete route, those two report `target_kind_unsupported` with the reason.
- A preview-only `plc_deletes_unit_contents` info guard.
- A unit delete supersedes every earlier item under that unit; a silently ignored rename fails `postcondition_failed`.
- `plc_write` contract 3.0 → 3.1.
- Wiring goes through `OperationPolicyCatalog`, `ProjectCapabilityCatalog.OperationFor`, `PlcOperationCatalog`, `PlcWritePlanner`, `Program.cs` and a new `SoftwareUnitWriter`, plus stub surface.

**Docs:** ADR `0030-software-unit-support.md`; `ARCHITECTURE.md`; `docs/SupportedOperations/{PLC,VCI}_OPERATIONS_SUMMARY.md`.

---

## Follow-ups (`docs/IMPROVEMENT_LOG.md`)

- Re-qualify the V21-evidence guards on V21.1: VCI SimaticSD safety OB, archive inside the project folder, subnet rename, `update_tag` rename.
- V21.1 features not yet used: `UserGlobalLibrary` Author/Copyright/Family/Version, `PlcTagValidationInfo`, `ValidateAndRepairService`, block protection providers, OPC UA client, HMI parameter sets.
- An upgrade opt-in for library saves; `OpenWithUpgrade`/`RetrieveWithUpgrade` for pre-V21 projects; creating a unit from a master copy.
- Refresh the SimaticML test fixtures (byte-identical to V21 exports, per `.gitattributes:10`) if the V21.1 header differs.
- The old probe projects under `scripts/probes/` still reference V21 paths. Retarget them only when they are re-run.

## Fork strategy (decided: the API switch never goes upstream)

`origin` (`JorgensenEngineering/PLC-Dev.tia-portal-mcp`) is a fork of `upstream` (`Czarnak/tia-portal-mcp`). **M1.2, and M2 because it needs the 21.1 API, stay in the fork permanently.** Their PRs target `origin/main` (the fork has no `develop`), never `upstream`.

- **Possible upstream contributions:** M1.1 (the version-neutral extension catalog) can be offered upstream as a separate PR after it lands in the fork. M3 doesn't need the 21.1 API, so it can go upstream as long as it uses no V21.1-only members.
- **Keep the V21.1 difference in a few files:**
  - `Directory.Build.props`
  - `reference-stubs/Directory.Build.props` and the regenerated `ref/*.dll`
  - `AssemblyResolver.cs` and `TiaPortalInstallationLocator.cs`
  - the catalog's `Current…` constants
  - the expected identity in `verify-reference-stubs.ps1` and `verify-doctor-package.ps1`
  - `install-local-tool.ps1`

  Everything else should merge cleanly.
- **Guard tests against upstream regressions,** so a merge that reintroduces V21-only code fails CI:
  - a source scan that fails on a project/session/archive/library extension literal outside `EngineeringFileExtensions` (M1.1)
  - a scan that fails on a parameterless `Save()` call on a project or global library in the worker (M1.2)
- **Upstream merge routine** (document it in `docs/development/building.md` in the fork):
  1. Merge `upstream/main` into a branch from `develop`.
  2. If `ref/*.dll` conflicts, take either side, then regenerate with `verify-reference-stubs.ps1 -Configuration Release -Update` from the merged sources. The fork's props keep the identity at 21.1.0.0.
  3. Run the stub build, the default tests and `Category=Packaging`.
  4. Review upstream changes that touch Openness behavior for V21-only evidence before relying on them on V21.1.
- **Docs stay close to upstream:** see M1 documentation. Leaving the existing fixtures untouched also keeps merge conflicts small.
