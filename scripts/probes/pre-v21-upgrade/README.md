# Pre-V21 project upgrade native probe (V21.1)

This standalone probe records what TIA Portal V21.1 Openness does with projects older than V21. It references
neither the MCP host nor the worker. Its kept evidence is in
[inputs/2026-12-14-pre-v21-upgrade-probe](../../../docs/superpowers/acceptance/reports/inputs/2026-12-14-pre-v21-upgrade-probe/README.md).

## Safety

- Every case starts its **own** Portal without a user interface and never attaches to another Portal.
- `--fixture` is only copied and listed, never opened: each case works on its own copy inside an empty `--scratch`
  directory. The summary records the fixture's snapshot before and after the run.
- An upgrade writes a new project folder, a backup folder and a log next to the copy, and log files into the copy:
  expect the scratch directory to grow to about 2.6 times the source size per case.
- Journal strings replace the scratch path, the fixture folder's name and the project file's name with
  `<scratch>`, `<folder>` and `<project>`. No device, block or other object names are read; check exception text
  before keeping a journal of a customer project anyway.
- Each step runs under a watchdog (`--upgrade-minutes`, default 60) that ends the probe.
- On the first run of each executable TIA Portal shows an Openness access dialog.

## Cases

| Case | Steps |
| --- | --- |
| A | `Open(file)`, `OpenWithUpgrade(file)`, `Save(ProjectSaveMode.None)`, `Close()`, `Open(upgraded file)`, `Close()` |
| B | `OpenWithUpgrade(file)`, `Close()` without saving, `Open(upgraded file)`, `Close()` |
| C | `OpenWithUpgrade(file)`, `Close()`, `OpenWithUpgrade(file)` again while the first destination exists |
| D | Create `<folder>_V21_1\marker.txt`, then `OpenWithUpgrade(file)` |

## Build and run

```powershell
dotnet build scripts/probes/pre-v21-upgrade/PreV21UpgradeProbe.csproj -c Release
scripts/probes/pre-v21-upgrade/bin/Release/net48/PreV21UpgradeProbe.exe `
    --fixture <project folder> --scratch <empty dir> --output <empty dir> [--cases ABCD] [--upgrade-minutes 60]
```

The fixture folder must hold exactly one `*.ap*` project file at its top level.
