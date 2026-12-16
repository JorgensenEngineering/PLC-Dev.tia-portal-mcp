# VCI mapped-objects native probe (V21.1, with a V21 control)

This standalone probe finds out why VCI mapping reads fail on a migrated project and what triggers it. It
references neither the MCP host nor the worker. Its kept evidence is in
[inputs/2026-12-14-vci-unavailable-root-drive-probe](../../../docs/superpowers/acceptance/reports/inputs/2026-12-14-vci-unavailable-root-drive-probe/README.md);
the decision it informed is [F-0006](../../../docs/adr/fork/F-0006-vci-unavailable-root-drive.md).

The same `Program.cs` builds twice:

- `VciMappingsProbeV211.exe` against the V21.1 API (`Portal V21.1\PublicAPI\V21.1\net48`).
- `VciMappingsProbeV21.exe` against the V21 API (build property `TiaV21Control=true`), the control. It can open
  V21-format (`.ap21`) projects only.

## Safety

- Every run starts its **own** Portal without a user interface and never attaches to another Portal.
- It works only on copies inside an empty `--scratch` directory; `--fixture` is copied, never opened.
- Projects are closed without saving, except the synthetic fixture it creates itself. Nothing is exported,
  synchronized or imported in an existing project.
- `--drive` maps a free drive letter with `subst` to a scratch folder and always unmaps it at the end.
- Journal entries carry types, formats, step outcomes and exception text. Exception text can contain mapped file
  paths: keep raw journals of a customer project out of the repository and keep a derived summary instead.
- On the first run of each executable TIA Portal shows an Openness access dialog.

## Modes

| Mode | What it does |
| --- | --- |
| `--fixture <project folder> [--with-status]` | Copies the project, opens the copy and reads every mapping in the worker's order (`EngineeringObject`, parent chain, `DirectoryPath`, `FileNameWithoutExtension`, `FileFormat`, optionally `GetStatus`), each step caught separately. |
| `--synthetic` | Creates a project with one tag table exported to a local workspace, then reopens it with the mapped file missing, the root folder missing, and restored, reading `MappedObjects.Count` and enumerating each time. |
| `--synthetic --drive Z:` | The same fixture with the workspace on a `subst` drive letter, reopened with the letter unmapped and mapped again. |

## Run

```powershell
dotnet build scripts/probes/vci-migrated-mappings/VciMigratedMappingsProbe.csproj -c Release
dotnet build scripts/probes/vci-migrated-mappings/VciMigratedMappingsProbe.csproj -c Release -p:TiaV21Control=true

scripts/probes/vci-migrated-mappings/bin/Release/net48/VciMappingsProbeV211.exe --fixture <project folder> --scratch <empty dir> --output <empty dir> [--with-status]
scripts/probes/vci-migrated-mappings/bin/Release/net48/VciMappingsProbeV211.exe --synthetic [--drive <free letter>] --scratch <empty dir> --output <empty dir>
```

Use `bin/v21/Release/net48/VciMappingsProbeV21.exe` with the same arguments for the control. Output:
`journal.jsonl` (every step) and `summary.json`.
