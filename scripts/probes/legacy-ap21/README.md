# Legacy `.ap21` native probe (M2)

This standalone probe answers how TIA Portal V21.1 treats V21 projects (`.ap21`), archives (`.zap21`)
and global libraries (`.al21`), before the server decides whether to offer an explicit upgrade on save.
It references neither the MCP host nor the worker.

The same `Program.cs` builds twice:

- `LegacyAp21Probe.exe` against the V21.1 API (`Portal V21.1\PublicAPI\V21.1\net48`): runs the cases.
- `LegacyV21Fixture.exe` against the V21 API (`Portal V21\PublicAPI\V21\net48`, build property
  `TiaV21Fixture=true`): creates the V21 fixture, and later re-opens V21.1 results in V21.

## Safety

- Every mode starts its **own** Portal without a user interface and never attaches to another Portal.
- It works only inside an empty `--scratch` directory. The V21.1 cases each run on a fresh copy of the
  fixture; the fixture itself is never opened by V21.1.
- Projects are closed without saving unless a case's own native save is the question.
- Parameterless `Project.Save()` runs last, under a 3-minute watchdog that kills only the probe's own
  Portal if the call does not return.
- On the first run of each executable TIA Portal may show an Openness access dialog.

## Cases

| Case | Question |
| --- | --- |
| F1–F3 | V21 fixture: project `LegacyV21.ap21` with one S7-1500 and a tag table, compressed archive `LegacyArchive.zap21`, global library `LegacyLibV21.al21` with one folder. |
| L1 | Does V21.1 `Projects.Open` open an `.ap21` directly? Path, `Version`, `IsModified`, files written on open. |
| L2 | `Save(ProjectSaveMode.None)` on an unmodified legacy project. |
| L3 | `Save(ProjectSaveMode.None)` after a V21-compatible change (a new tag table). |
| L4 | Parameterless `Save()` after the same change: exception, success or a blocking dialog? |
| L5 | `Save(ProjectSaveMode.SaveAsNewVersion)` after a change: path, extension, old file kept, re-open. |
| L6 | `Save(ProjectSaveMode.SaveAsNewVersion)` without a change. |
| L7 | `Projects.OpenWithUpgrade` on an `.ap21`. |
| L8 | `Project.SaveAs` of a legacy project: extension of the copy. |
| L9 | Compressed `Project.Archive` of a legacy project, with a bare name and a `.zap21_1` name. |
| L10 | `Projects.Retrieve` and `RetrieveWithUpgrade` of the V21 `.zap21`. |
| L11 | `GlobalLibraries.Open` of an `.al21`, `Save(None)` after a change, then `Save(SaveAsNewVersion)`. |
| V1 | V21 re-opens the V21.1 results (`--open-check`): does a `Save(None)` result stay V21-readable, and is an upgraded project refused? |

## Evidence rules

Each step records the native return or exception (`nativeOk`, `result`, `error` with the inner
chain) separately from postconditions (paths, `Version`, `IsModified`, tag tables, file listings with
size and write time). A failed step does not prove that nothing changed. A watchdog timeout is
unresolved.

## Run

```powershell
dotnet build scripts/probes/legacy-ap21/LegacyAp21Probe.csproj -c Release
dotnet build scripts/probes/legacy-ap21/LegacyAp21Probe.csproj -c Release -p:TiaV21Fixture=true

scripts/probes/legacy-ap21/bin/v21/Release/net48/LegacyV21Fixture.exe --make-fixture --scratch <empty fixture dir> --output <empty dir>
scripts/probes/legacy-ap21/bin/Release/net48/LegacyAp21Probe.exe --fixture <fixture dir> --scratch <empty dir> --output <empty dir>
scripts/probes/legacy-ap21/bin/v21/Release/net48/LegacyV21Fixture.exe --open-check --file <project> [--file <project>...] --output <empty dir>
```

Output: `journal.jsonl` (every step) and `summary.json` (the answers per case).
