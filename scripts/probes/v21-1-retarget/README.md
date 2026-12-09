# V21.1 retarget native probe (M1.0)

This standalone probe answers the Milestone 1 questions of the V21.1 retarget plan against the
installed TIA Portal V21.1 Openness API (`PublicAPI\V21.1\net48`, assembly 21.1.0.0). It
references neither the MCP host nor the worker.

## Safety

- It starts its **own** Portal instance without a user interface and works only inside an empty
  `--scratch` directory. It never attaches to, opens or changes a Portal or project it did not
  create; other running Portal processes are only listed.
- Created fixtures are throwaway. Nothing outside `--scratch` is written except the evidence in
  `--output`.
- On the first run TIA Portal may show an Openness access dialog for the probe executable.

## Questions

| Case | Question |
| --- | --- |
| C1 | Which Portal processes does `TiaPortal.GetProcesses()` list (path, project, mode)? |
| C2 | What extension and `Version` does `Projects.Create` give a new project? |
| C3 | Fixture: one S7-1500 PLC chosen from the hardware catalog. |
| C4 | Which `<Engineering version>` does a V21.1 block export carry? |
| C5 | Does import accept SCL FC documents declaring `V21`, `V21.1` and the exported header? |
| C6 | Do `Project.Save(ProjectSaveMode.None)` and `Project.Save()` behave the same on a current project? |
| C7 | What does a compressed `Project.Archive` create, with and without a `.zap21_1` name? |
| C8 | What does `Project.SaveAs` create, and do the worker's `*.ap??` and the fixed `*.ap21*` discovery patterns find it (8.3 short names included)? |
| C9 | Global library: created extension, both save forms, compressed archive naming. |

Local sessions are not probed; they need a V21.1-compatible Project Server.

## Evidence rules

Each step records the native return or exception (`nativeOk`, `result`, `error` with the inner
chain) separately from postconditions. A failed step does not prove that nothing changed. A
timeout is unresolved.

## Run

```powershell
dotnet build scripts/probes/v21-1-retarget/V211RetargetProbe.csproj -c Release
scripts/probes/v21-1-retarget/bin/Release/net48/V211RetargetProbe.exe --scratch <empty dir> --output <empty dir>
```

Output: `journal.jsonl` (every step) and `summary.json` (the answers per case).

### Foreign-process mode (probe 1 supplement)

Start an empty, probe-owned Portal of another version first (for example
`Portal V21\Bin\Siemens.Automation.Portal.exe`), then run:

```powershell
scripts/probes/v21-1-retarget/bin/Release/net48/V211RetargetProbe.exe --foreign-processes --output <empty dir>
```

It lists every process the V21.1 API returns and attaches only to listed processes whose executable
is outside `Portal V21.1` (it disposes each attachment immediately). `--no-attach` lists only.

A control build compiles the same list mode against the V21 API, to prove the foreign Portal is
listable at that moment:

```powershell
dotnet build scripts/probes/v21-1-retarget/V211RetargetProbe.csproj -c Release -p:TiaV21Control=true -p:BaseIntermediateOutputPath=obj/v21control/ -p:OutDir=bin/v21control/
scripts/probes/v21-1-retarget/bin/v21control/V21ControlProbe.exe --foreign-processes --no-attach --output <empty dir>
```
