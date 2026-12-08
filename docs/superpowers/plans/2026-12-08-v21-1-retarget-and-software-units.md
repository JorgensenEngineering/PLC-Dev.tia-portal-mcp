# Plan: retarget the MCP server to TIA Portal V21.1 Openness, support `.ap21_1` projects, and complete software unit support

**PR sequence:**
- **Phase 0:** native probes
- **PR 1:** 21.1 build and runtime retarget
- **PR 2:** extension catalog and `.ap21_1` family
- **PR 3:** legacy-save opt-in
- **PR 4:** software unit content parity
- **PR 5:** software unit management

Each PR carries its own docs and tests. PRs 4 and 5 depend only on PR 1.

## Context

The server is pinned to the TIA Portal **V21** Openness API (assembly `21.0.0.0`, `Portal V21\PublicAPI\V21\net48`). The development machine has V21 Upd3 and **V21.1** side by side, and every running Portal is V21.1. A V21 client attaches only to V21 Portals, so today the server can't reach the V21.1 instances. V21.1 also writes `.ap21_1` projects, which every validator in the server rejects.

Findings from the development machine (read-only inspection):

- **API location and identity:** `C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48`, assembly version **21.1.0.0**, public key token `29bfe5fdf4ba5d3b` (unchanged), and the same 16 DLLs. The SimaticML schema set is identical. V21.1 also ships a V21 compatibility API (21.0.0.0) under `Portal V21.1\PublicAPI\V21`. The resolver must not pick that one.
- **Registry:** `HKLM\SOFTWARE\Siemens\Automation\Openness\21.1\PublicAPI\21.1.0.0\net48` has value `Siemens.Engineering.Base` set to the full DLL path. The resolver's current key (`InstalledApps\Totally Integrated Automation Portal V21`) **does not exist** on this machine. The install root is in `_InstalledSW\TIAP21.1\EditionMain`, value `Path`.
- **API diff (XML docs, V21 to V21.1):** purely additive. Base gains 3,057 members, Step7 582 and WinCCUnified 584. The only removal is a private enum field. The additions that matter here:
  - `ProjectSaveMode { None, SaveAsNewVersion }`
  - `Project.Save(ProjectSaveMode)` and `UserGlobalLibrary.Save(ProjectSaveMode)`
  - `EngineeringProjectVersionException`, which derives from `EngineeringTargetInvocationException`. A ProjectMutation method that hits it is therefore already classified as `engineering_rejected` with a typed `engineeringError`, so no new failure category is needed.
  - `ProjectBase.Version` already exists.
- **Extensions registered by V21.1:** `.ap21_1`, `.als21_1`, `.zap21_1`, `.al21_1`, `.zal21_1`. The local-session engineering file (`.amc21_1`?) is unconfirmed and has to be probed.

**Decisions (confirmed by the maintainer):**
1. Support **V21.1 only**, with one worker build.
2. Legacy `.ap21` projects stay usable, and saving one is an **explicit opt-in upgrade** (`saveAsNewVersion:true`).
3. **Retarget plus extensions only.** New V21.1 features are logged as follow-ups.
4. **Software units: full parity plus unit management.**
5. **Safety units: read and write**, with Portal deciding what it accepts.

**Software units today:** the `SW.Units` API is identical in V21 and V21.1 (287 members, no diff), so the retarget changes nothing here.
- **Already supported:**
  - blocks and PLC types under `PLC/Units/<Unit>/Blocks|Types/...`, resolved by `BlockTargetResolver` and `PlcTypeTargetResolver`
  - unit nodes in the project tree
  - unit tag tables and blocks in cross-references
  - a `PlcUnit` path segment in VCI
- **Gaps:**
  - PLC tag read/write (`TagTableReader`, `TagTargetResolver`, `TagMutationService`) only sees `plcSoftware.TagTableGroup`.
  - **Safety units** (`PlcUnitSystemGroup.SafetyUnits`, `PlcSafetyUnit`) aren't visited anywhere.
  - VCI `Children(PlcSoftware)` never yields units and has no `PlcUnit` case.
  - Tree unit nodes have `Details = null`.
  - There are no unit lifecycle or relation operations.
  - `LibraryWriteTargets` resolves tag tables only at PLC root.
  - `compile_check` has only `block` and `plc` scopes.

## Phase 0: Native probes before any code change (evidence goes to `docs/superpowers/evidence/2026-12-xx-v21-1-retarget/`)

AGENTS.md says to probe native behavior before encoding it. Write one small net48 console probe against `PublicAPI\V21.1\net48`, following the pattern of `scripts/probes/plc-native-write-behavior/`, and record each native return or exception separately from postconditions:

1. `TiaPortal.GetProcesses()` on the 21.1 API: are V21.1 processes visible, and are V21 processes visible (expected: not)?
2. `Projects.Open(.ap21)` in V21.1: does it open without `OpenWithUpgrade`? What are `project.Path` and `project.Version`?
3. Save on a legacy project:
   - `Save(ProjectSaveMode.None)` on unmodified, compatibly modified, and V21.1-only modified states (expect success, success, and then `EngineeringProjectVersionException`).
   - Parameterless `Save()`: does it throw or show a **modal dialog**? Run this under a timeout.
4. `Save(ProjectSaveMode.SaveAsNewVersion)`: does the path change from `.ap21` to `.ap21_1`? Is the old file kept? What do `project.Path` and the Portal process project path report afterwards?
5. Output extensions:
   - `Create`, `SaveAs`, and compressed `Archive` (does it still append no extension?).
   - Local session: `.als21_1` open, and the engineering path extension (`.amc21` or `.amc21_1`).
   - Global library: create gives `.al21_1`? archive gives `.zal21_1`? Does a legacy `.al21` open via `Open`, or does it need `OpenWithUpgrade`?
6. SimaticML: compare the export header (`<Engineering version="V21.1">`?) and import acceptance of `version="V21"` against `"V21.1"`, into both a current and a legacy-format project. This decides `BlockSourceGenerator.EngineeringVersion`.

7. Software units, on a scratch PLC with one standard unit and one safety unit:
   - `PlcUnitComposition.Create(name)`, `PlcUnit.Delete()` (also with content and relations present), and whether `Name` can be set (rename).
   - Can `Comment` (multilingual?), `Author` and `NamespacePreset` be set on `PlcUnit` and on `PlcSafetyUnit`?
   - `Relations.Create(name, UnitRelationType.{SoftwareUnit,NonUnitDB,TODB})` and `PlcUnitRelation.Delete()`, on both unit kinds.
   - Can a safety unit be created at all? `PlcSafetyUnitComposition` exposes only `Find`, so try generic `IEngineeringComposition.Create`.
   - Are unit names unique across standard and safety units?
   - Do a unit's block, type and tag-table groups accept the existing create, import and delete paths?
   - How are a block's or type's published/unpublished access (`UnitAccessType`) and `Namespace` exposed: property or attribute name?
   - `GetService<ICompilable>()` on `PlcUnit` and `PlcSafetyUnit`.

The probe results fix the open questions marked **(probe)** below. Keep the raw files under `docs/superpowers/acceptance/reports/inputs/` at the end.

## PR 1: Build and runtime retarget to 21.1.0.0 (no behavior change apart from the version)

**Compile references and stubs**
- [Directory.Build.props](../../../Directory.Build.props):
  - Introduce the version-neutral `TiaPortalOpennessDir`, defaulting to `C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48`.
  - Keep `TiaPortalV21Dir` as a deprecated fallback input.
- [TiaMcpServer.OpennessWorker.csproj](../../../TiaMcpServer.OpennessWorker/TiaMcpServer.OpennessWorker.csproj): switch to the new property and update the error text.
- [reference-stubs/Directory.Build.props](../../../reference-stubs/Directory.Build.props): change `AssemblyVersion` and `FileVersion` to `21.1.0.0`. The existing public-only `.snk` stays valid because the token is unchanged.
- Add stub surface for:
  - `ProjectSaveMode`
  - `Project.Save(ProjectSaveMode)`
  - `UserGlobalLibrary.Save(ProjectSaveMode)`
  - `EngineeringProjectVersionException : EngineeringTargetInvocationException`

  These go in `reference-stubs/Siemens.Engineering.Base/{Core,Library}.cs`, plus probe-surface entries in `TiaMcpServer.OpennessReferenceProbe/`.
- [scripts/verify-reference-stubs.ps1:83](../../../scripts/verify-reference-stubs.ps1#L83) and `TiaMcpServer.Tests/Diagnostics/ReferenceStubSourceContractTests.cs:58-59`: change `21.0.0.0` to `21.1.0.0`. Update [reference-stubs/README.md](../../../reference-stubs/README.md).

**Worker assembly resolution:** [AssemblyResolver.cs](../../../TiaMcpServer.OpennessWorker/Openness/Infrastructure/AssemblyResolver.cs)
- Candidate order:
  1. env `TiaPortalOpennessDir`
  2. env `TiaPortalV21Dir` (legacy)
  3. env `TiaPortalLocation` + `PublicAPI\V21.1\net48`
  4. **`Openness\21.1\PublicAPI\21.1.0.0\net48` → `Siemens.Engineering.Base`** directory (64-bit, then 32-bit view)
  5. `_InstalledSW\TIAP21.1\EditionMain\Path` + suffix
  6. the default path
- Strengthen `ContainsRequiredAssemblies`: a candidate counts as complete only if `AssemblyName.GetAssemblyName(Base).Version == 21.1.0.0`. This stops the resolver from silently choosing the V21 install or V21.1's `PublicAPI\V21` compatibility folder. It also turns today's late `FileNotFoundException("version does not match")` into a clear "found 21.0.0.0 at X; V21.1 required" message.
- Keep the testable seams (`CreateCandidatePaths`, `SelectFirstCompleteCandidate`).

**Host install discovery and doctor**
- [TiaPortalInstallationLocator.cs](../../../TiaMcpServer/Worker/TiaPortalInstallationLocator.cs): mirror the same precedence and version check through `IRegistryService` and `IFileSystemService`. A file-version reader seam is probably needed in `IFileSystemService`.
- Update texts in [OpennessAssembliesCheck](../../../TiaMcpServer/Diagnostics/Checks/OpennessAssembliesCheck.cs), [TiaPortalInstallationCheck](../../../TiaMcpServer/Diagnostics/Checks/TiaPortalInstallationCheck.cs), `OpennessGroupCheck`, `OperatingSystemCheck` and [TiaPortalProcessCheck](../../../TiaMcpServer/Diagnostics/Checks/TiaPortalProcessCheck.cs).
- `TiaPortalProcessCheck`: add a Warning when only non-V21.1 Portal processes are running. Classify by executable path (`Portal V21.1\Bin`) through `ProcessEnumerationService`.
- Doctor: Warning when the deprecated `TiaPortalV21Dir` is set.
- Update the worker message in [TiaPortalTargetSelector.cs:76](../../../TiaMcpServer.OpennessWorker/Openness/Project/TiaPortalTargetSelector.cs#L76) ("No running TIA Portal V21.1 instance").

**SimaticML:** set [BlockSourceGenerator.cs:9](../../../TiaMcpServer.OpennessWorker/Openness/Block/BlockSourceGenerator.cs#L9) `EngineeringVersion` according to probe 6. Keep `"V21"` if V21.1 accepts it, because that avoids forcing a version upgrade on legacy-format projects.

**Tests:** `AssemblyResolverTests`, `OpennessAssembliesCheckTests`, `TiaPortalInstallationCheckTests`, `WindowsPathCases`, and Packaging (`Category=Packaging`, because product csproj, Directory.Build.props and reference-stubs change).

## PR 2: Central engineering-file extensions and `.ap21_1`-family support

**New Siemens-free catalog:** `TiaMcpServer.Contracts/Paths/EngineeringFileExtensions.cs`. It replaces the roughly 30 scattered `".ap21"` literals and gives each kind its current and legacy extensions:

| Kind | Accept (input) | Produce (output) |
|---|---|---|
| Project | `.ap21_1`, `.ap21` (legacy) | `.ap21_1` |
| Local session | `.als21_1`, `.als21` **(probe)** | n/a |
| Local-session engineering | `.amc21_1` and/or `.amc21` **(probe)** | n/a |
| Project archive | `.zap21_1`, `.zap21` (idempotent on input name) | `.zap21_1` |
| Global library | `.al21_1`, `.al21` | n/a |
| Library archive | `.zal21_1`, `.zal21` | `.zal21_1` |

Helpers:
- `IsProject` / `IsLocalSession` / `IsLocalEngineering` / `IsLegacyProject(path)`, all based on `WindowsPath.GetExtension` and OrdinalIgnoreCase.
- `EnsureExtension(name, accepted[], produced)`. It must not turn `x.zap21_1` into `x.zap21_1.zap21`; today's `EndsWith` check would break here.

**Call sites to switch to the catalog** (one pattern: replace each literal comparison with a catalog predicate):
- Host:
  - [ConfiguredProjectPath.cs](../../../TiaMcpServer/Cli/ConfiguredProjectPath.cs)
  - [ProjectBindingCheck.cs](../../../TiaMcpServer/Diagnostics/Checks/ProjectBindingCheck.cs)
  - `TiaPortalProcessCheck.cs:88`
  - [LifecycleWriteDomain.cs:88-91](../../../TiaMcpServer/ProjectLifecycle/LifecycleWriteDomain.cs#L88-L91)
  - `LifecyclePayloadContract.cs:20`
  - [ProjectBindingInspectionCatalog.cs](../../../TiaMcpServer/Tools/ProjectBindingInspectionCatalog.cs)
  - `ProjectBindingTools.cs:23`
  - [ProjectWriteTools.cs](../../../TiaMcpServer/Tools/ProjectWriteTools.cs) (descriptions)
  - `OpennessWorkerClient.Lifecycle.cs:163`
  - `ProjectContextPayloadContract.cs`
  - `ProjectRebindStatePayloadContract.cs`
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

**Latent bug to fix:** [ProjectLifecycleService.cs:221](../../../TiaMcpServer.OpennessWorker/Openness/Project/ProjectLifecycleService.cs#L221) discovers the save-as copy with `Directory.GetFiles(copyDirectory, "*.ap??")`. That pattern does **not** match `.ap21_1`, so every V21.1 `save_project_as` would fail `postcondition_failed`. Enumerate `*.ap21*` and filter with `EngineeringFileExtensions.IsProject`.

**FakeWorker and tests:**
- Switch "current" scenarios in `TiaMcpServer.FakeWorker/{Program,Lifecycle/LifecycleScenarios,Library,Network}` to `.ap21_1`, `.als21_1` and so on. Keep explicit legacy `.ap21` scenarios.
- Bulk test update: about 900 occurrences in 140 files, mostly path fixtures. Change fixtures only where the assertion is about the current format. Add `[Theory]` cases covering both extensions for every validator.
- Change messages ("not a TIA Portal V21 .ap21 file") to list the accepted set.
- Add `EngineeringFileExtensionsTests` covering idempotency, casing and the `.zap21` vs `.zap21_1` suffix edge cases.

## PR 3: Legacy-project save with an explicit opt-in upgrade

**The worker never calls parameterless `Save()` again.** In `ProjectLifecycleService`:
- `SaveProject` (L179), `ArchiveProject` (L304) and `CloseProject` (L328) call `project.Save(ProjectSaveMode.None)`.
- Only `save_project` with `saveAsNewVersion:true` calls `Save(ProjectSaveMode.SaveAsNewVersion)`.

This makes the native outcome deterministic (an exception instead of a possible modal dialog, see probe 3). A refused save surfaces through the existing classifier as `engineering_rejected` with `engineeringError.type = "Siemens.Engineering.EngineeringProjectVersionException"`. The host adds the remediation: "call save_project with saveAsNewVersion:true, or close with saveBeforeClose:false".

In `LibraryWriter.cs:87,95`, `UserGlobalLibrary.Save()` becomes `Save(ProjectSaveMode.None)`. A library upgrade opt-in is out of scope and goes to IMPROVEMENT_LOG. `LocalSession.Save()` has no mode overload and stays unchanged.

**Public contract:**
- `save_project(saveAsNewVersion: bool = false, dryRun)` in [ProjectWriteTools.cs](../../../TiaMcpServer/Tools/ProjectWriteTools.cs).
- Field in `LifecycleWriteItem`, `WorkerRequest` and the worker dispatch.
- Valid only for a standalone owner. For a local session it is a `validation_error`.
- Bump the lifecycle write contract from `2.0` to `2.1` (additive input plus guard codes). Confirm the convention in `docs/roadmap/json-contract.md`.
- Include the field in the canonical request used by preview references (ADR-0028) and in audit v2 `requestedOperations`.

**Guards**, added to `LifecycleWriteDomain.GuardDefinitions` (L43):
- `project_version_upgrade` (**Acknowledge**): `saveAsNewVersion:true` on a legacy project, identified by the `.ap21` extension or by `ProjectBase.Version` read during preview. It says the save overwrites the project in V21.1 format and can't be undone for V21.
- `project_version_upgrade_may_be_required` (**Info**): save, close-with-save or archive-with-save on a legacy project without the opt-in. Portal may refuse the save.
- Read-write still prompts once per call. Full mode satisfies the Acknowledge guard by policy, as today. Extend the confirmation text (L35-38) when the upgrade flag is set.

**Identity after an upgrade (depends on probe 4):** if `SaveAsNewVersion` changes the path to `.ap21_1`, handle `save_project` like `save_project_as`:
- Read `session.CurrentProjectPath`, require exactly one matching `.ap21_1` file, and call `session.AcceptCurrentProjectIdentity()`.
- Return the new `ResolvedProjectPath`.
- In [LifecycleBindingStrategy.cs](../../../TiaMcpServer/ProjectLifecycle/LifecycleBindingStrategy.cs), publish the new verified binding (cursors are invalidated through the existing binding-revision path).
- If the probe shows that the path doesn't change, only the postcondition read is needed.

**Tests:**
- `LifecycleGuardedBehaviorTests`, `ProjectLifecyclePreviewSafetyTests`, `LifecycleMcpProtocolTests` and `LifecyclePayloadContractTests`.
- New FakeWorker scenarios: legacy save refused; opt-in upgrade with and without a path change.
- `ToolOutputContractConformanceTests` schema snapshot.
- Register any new conditional member in `ConditionalMemberRegisterTests`.

## PR 4: Software unit content parity, standard and safety units (independent of PRs 1-3 apart from building on 21.1)

**One shared unit locator.** Add `TiaMcpServer.OpennessWorker/Openness/Plc/SoftwareUnitLocator.cs`.
- Enumerates `PlcUnitProvider.UnitGroup.Units` **and** `.SafetyUnits` as `PlcUnitBase` with a kind (`Standard` or `Safety`).
- `Find(plc, unitName)` searches both compositions. More than one match fails `target_ambiguous` (see probe 7 on uniqueness); none fails `target_not_found`.
- Discovery failures keep each caller's existing lenient or strict policy (`OpennessExceptions.IsRecoverable`, fatal propagation).
- Replace the duplicated `FindSoftwareUnit` and unit loops in:
  - [BlockTargetResolver.cs:97-134,194-208](../../../TiaMcpServer.OpennessWorker/Openness/Block/BlockTargetResolver.cs#L97-L134)
  - [PlcTypeTargetResolver.cs:97-124,179-188](../../../TiaMcpServer.OpennessWorker/Openness/Plc/PlcTypeTargetResolver.cs#L97-L124)
  - [ProjectTreeSnapshotWalker.cs:93-119](../../../TiaMcpServer.OpennessWorker/Openness/Project/ProjectTreeSnapshotWalker.cs#L93-L119)
  - `CrossReferenceReader.cs:90-99`
  - `CrossReferenceTargetResolver.cs:155-164`
- Change `PlcUnit`-typed members to `PlcUnitBase` where only the shared surface is used (BlockGroup, TypeGroup, TagTableGroup, ExternalSourceGroup). Safety units then work wherever standard units already do: block and type read/write, patch, compile-through-import and cross-references.

**Unit tag tables:**
- New optional selector `unitName` on `plc_read` `list_tag_tables` and on every `plc_write` tag operation (`create_tag_table`, `delete_tag_table`, `create_tag`, `update_tag`, `delete_tag`, plus tag-group operations if present).
- Resolution starts from `unit.TagTableGroup` instead of `plcSoftware.TagTableGroup`, in `TagTargetResolver.cs:33`, `TagMutationService.cs:200` and `TagTableReader.cs:22,57`.
- Without `unitName`, `list_tag_tables` inventories the PLC root **and** every unit. Each table gets a new `unitName` member (explicit null at root) in `TagTableInfo` and `TagMutationResultInfo`.
- Add host request validation in `PlcOperationCatalog` and the `PlcWriteItem`/read item records.
- Update `PlcExecutionLedger` and `PlcVerificationPolicy` keys so a tag in unit U never supersedes the same-named root tag, and vice versa. The ledger already carries `UnitName` for blocks and types; extend that to tags.
- Update `PlcWorkingState` (preview simulation) to hold unit tag roots next to `_unitRoots`.

**Tree details:** unit nodes get `Details`:
- `unitKind` (`Standard` or `Safety`), `comment`, `author`, `namespacePreset`
- `relations: [{name, relationType}]`
- each value nullable, with a diagnostic when unreadable

Block and type nodes add `namespace` and `unitAccess` (`Published`/`Unpublished`, per probe 7). All of this is additive to tree v3. Update `ProjectTreeWorkerPayloadContractTests`.

**New read operation** `plc_read` `list_software_units` (`plcName` optional). Per PLC it returns the units with the same fields as tree details, plus counts of blocks, types and tag tables. Register the worker method in `OperationPolicyCatalog` (Observe), `ProjectCapabilityCatalog.OperationFor` (→ `plc_read`) and the worker dispatch switch, and add a typed payload contract.

**VCI:** in [VciScopeResolver.cs:166-171](../../../TiaMcpServer.OpennessWorker/Openness/Vci/VciScopeResolver.cs#L166-L171), `PlcSoftware` also yields each unit from the locator. Add a `PlcUnitBase` case yielding its block, tag-table and type groups, and give `Segment` a `PlcSafetyUnit` arm. Keep the existing safety-OB `SimaticSD` refusal, and check that it also matches OBs inside safety units.

**Library targets:** `LibraryWriteTargets.cs:35,53` resolve `tagTable` and `tagTableGroup` paths through the unit locator when the path carries `Units/<Unit>`. This matches how blocks and types already resolve.

**Compile:** if probe 7 shows `ICompilable` on units, add `compile_check` scope `unit` (`plcName` + `unitName`) in `CompileChecker` and the host catalog. Otherwise document that whole-PLC compile covers units.

## PR 5: Software unit management in `plc_write`

Five new operations on the existing direct-apply pipeline (ADR-0023). They come with the shared contract unchanged: caller order, the 50-item limit, stop at first failure, no rollback, execution evidence, and `dryRun` previews. They are **not** a new tool.

| Operation | Required | Optional | Native call |
|---|---|---|---|
| `create_software_unit` | `plcName`, `unitName` | `comment`, `author`, `namespacePreset` | `PlcUnitComposition.Create(name)`, then setters |
| `update_software_unit` | `plcName`, `unitName` | `newName` (if probe 7 allows), `comment`, `author`, `namespacePreset` | attribute setters with name read-back |
| `delete_software_unit` | `plcName`, `unitName` | n/a | `PlcUnit.Delete()` |
| `create_unit_relation` | `plcName`, `unitName`, `relatedName`, `relationType` (`SoftwareUnit`/`NonUnitDB`/`TODB`) | n/a | `Relations.Create(name, type)` |
| `delete_unit_relation` | `plcName`, `unitName`, `relatedName` | n/a | `PlcUnitRelation.Delete()` |

- **Safety units are allowed in every operation** (maintainer decision). The API exposes no create or delete for `PlcSafetyUnit`, so those two calls on a safety unit reach the native boundary only if probe 7 finds a route. Otherwise the worker reports the missing native operation as `target_kind_unsupported` with the reason, and doesn't invent a block guard. Update and relation operations go straight to Portal.
- **Wiring** (every name goes through the existing single maps):
  - worker methods in `OperationPolicyCatalog` as `ProjectMutation`
  - `ProjectCapabilityCatalog.OperationFor` → `plc_write`
  - `PlcOperationCatalog`
  - `PlcWritePlanner` for previews
  - worker dispatch in `Program.cs`
  - new worker writer `Openness/Plc/SoftwareUnitWriter.cs`
  - reference stub surface for `PlcUnitComposition.Create`, `PlcUnit.Delete`, `PlcUnitRelationComposition.Create`/`Find`, `PlcUnitRelation.Delete`, `PlcUnitBase` setters, and `PlcSafetyUnitComposition`
- **Preview-only info guard:** `plc_deletes_unit_contents`. `delete_software_unit` removes the unit's blocks, types, tag tables and relations. Use the existing content-count pattern of `plc_deletes_table_contents`.
- **Evidence and verification:** `delete_software_unit` supersedes every earlier item keyed under that unit. Create, rename and update are `trusted`. A silently ignored rename fails `postcondition_failed`, the same as `update_tag`.
- `update_software_unit` with `newName` invalidates the host-sealed project-tree cursors through the existing binding revision. This needs no new mechanism, only a test.
- Bump the write contract from `3.0` to `3.1` (additive operations and selector). Document the operations in `docs/SupportedOperations/PLC_OPERATIONS_SUMMARY.md`.

**Tests for PRs 4 and 5:**
- FakeWorker scenarios with a standard unit and a safety unit, covering: unit tag CRUD, root-vs-unit name collisions, `list_software_units`, the unit lifecycle, relation CRUD, delete supersession, and a refused native call as a failed `applied` item.
- `PlcGuardedWriteMcpTests`, `PlcWriteExecutionEvidenceTests`, VCI scope tests and `ConditionalMemberRegisterTests` for new conditional members.
- Add the success and rejection probes required by `ToolOutputContractConformanceTests` for new read operations.

## Documentation (spread across the PRs; required by AGENTS.md)

- **New ADR** `docs/adr/0029-target-tia-portal-v21-1.md`: V21.1 only; how the resolver identifies the install; the extension catalog; the legacy-save opt-in and why the worker never calls parameterless Save. Link it from `docs/adr/README.md`.
- **New ADR** `docs/adr/0030-software-unit-support.md`:
  - one unit locator over standard and safety units
  - safety units are writable, with Portal as the authority
  - the `unitName` selector and key scoping
  - unit management operations
  - the native gaps (no safety-unit create or delete)

  Also update the PLC, VCI and tree sections of `docs/ARCHITECTURE.md` and `docs/SupportedOperations/{PLC,VCI}_OPERATIONS_SUMMARY.md`.
- Change "V21" to "V21.1" and list the extension set in:
  - [AGENTS.md](../../../AGENTS.md): overview, build command at L89, lifecycle bullet `saveAsNewVersion`
  - [README.md](../../../README.md): absolute URLs only
  - `CONTRIBUTING.md`, `SECURITY.md`, `ROADMAP.md`
  - `docs/ARCHITECTURE.md`
  - `docs/guides/{installation,troubleshooting,mcp-client-configuration}.md`
  - `docs/development/{building,local-mcp-testing,packaging}.md`
  - `docs/SupportedOperations/{PROJECT,MULTIUSER,LIBRARY}_OPERATIONS_SUMMARY.md`
  - `.github/pull_request_template.md` and `.github/ISSUE_TEMPLATE/*`
- Leave historical acceptance reports and ADR records untouched.
- `docs/IMPROVEMENT_LOG.md` follow-ups:
  - V21.1 features not yet used: `UserGlobalLibrary` Author/Copyright/Family/Version, `PlcTagValidationInfo`, `ValidateAndRepairService`, block protection providers, OPC UA client, HMI parameter sets
  - library save upgrade opt-in
  - `OpenWithUpgrade` / `RetrieveWithUpgrade` for pre-V21 projects
  - creating a unit from a master copy (`PlcUnitComposition.CreateFrom(MasterCopy)`) through `library_write`
- Run `python -I scripts/verify-docs.py --archive-tag docs-archive-2026-10-30` before pushing docs.

## Verification

1. Offline, on each PR:
   - `dotnet build TiaMcpServer.slnx -m:1 /p:UseTiaPortalReferenceStubs=true`
   - `dotnet test TiaMcpServer.Tests --filter "Category!=Packaging"`
   - in PR 1, also `--filter "Category=Packaging"`
   - `scripts/verify-reference-stubs.ps1`

   The Linux CI job must stay green.
2. Local build against the real API: `dotnet build TiaMcpServer.slnx -m:1` (default `TiaPortalOpennessDir`). Confirm the build log line "TIA Openness compile references: …PublicAPI\V21.1\net48".
3. Doctor:
   - `TiaMcpServer doctor` reports the V21.1 install via the Openness registry source, assemblies 21.1.0.0, and the running V21.1 processes.
   - With `TiaPortalV21Dir` pointed at the V21 folder, doctor reports the version-mismatch failure.
4. Live acceptance against V21.1 through the MCP sandbox (`docs/development/local-mcp-testing.md`):
   - `get_project_status` and `bind_project` on an open `.ap21_1` project
   - browse, `plc_read` and `network_read`
   - `plc_write` dry run and apply on a scratch block
   - `compile_check`
   - `create_project` (gives `.ap21_1`), `save_project_as` (the glob fix), `archive_project` Compressed (gives `.zap21_1`), `close_project`
   - legacy `.ap21`: `open_project`, a compatible edit then `save_project` (succeeds or refuses, as probed), a V21.1-only edit then `save_project` refused with the remediation, `save_project(saveAsNewVersion:true)` dry run shows `project_version_upgrade`, apply in read-write prompts and upgrades, and the binding follows the new path
   - library `open_global` on `.al21_1`, plus HMI/VCI reads as a regression smoke
   - software units, on a scratch PLC:
     - `list_software_units` and browse show the standard and safety units with their details
     - `plc_read`/`plc_write` of a block and a type inside the safety unit
     - unit tag CRUD with a root table of the same name present
     - `create_software_unit` → `create_unit_relation` → `update_software_unit` (rename) → `delete_software_unit` (preview shows `plc_deletes_unit_contents`)
     - update and relation operations on the safety unit
     - a VCI workspace scoped to a unit exports the unit's content
     - `compile_check` (unit scope if available)

   Write the report to `docs/superpowers/acceptance/reports/2026-12-xx-v21-1-retarget-live.md`.
5. Before merge, prune `docs/superpowers/{plans,specs,evidence}` (`docs: prune working files`).
