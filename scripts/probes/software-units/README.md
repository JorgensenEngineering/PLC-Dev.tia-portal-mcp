# Software-unit native probe (M3.0)

This standalone probe answers the M3.0 questions of the software-unit plan (commit `68f136f2`) against
the installed TIA Portal V21.1 Openness API (`PublicAPI\V21.1\net48`). It references neither the MCP
host nor the worker. Its run-1 journal is kept in
[inputs/2026-12-09-software-units-probe](../../../docs/superpowers/acceptance/reports/inputs/2026-12-09-software-units-probe/README.md);
the decisions it informed are in [F-0002](../../../docs/adr/fork/F-0002-software-unit-support.md).

## Safety

- It starts its **own** Portal instance without a user interface, creates a scratch project with one
  F-CPU inside an empty `--scratch` directory, and never attaches to another Portal.
- The project is closed without saving. Nothing outside `--scratch` is written except the evidence in
  `--output`.
- On the first run TIA Portal may show an Openness access dialog for the probe executable.

## Questions

| Case | Question |
| --- | --- |
| U0 | Openness identity, `UnitRelationType` and `UnitAccessType` values; F-CPU fixture from the catalog. |
| U1 | Which units and safety units does a fresh F-CPU have? |
| U2 | `Units.Create`, then rename through `Name`. |
| U3 | `Author`, `NamespacePreset`, `Comment` and `Name` on a standard unit (and on a safety unit if one exists). |
| U4 | `SoftwareUnit` and `NonUnitDB` relations: create, missing target, duplicate, `Find`, `RelatedObject` set, delete. |
| U5 | Can a safety unit be created through `IEngineeringComposition.Create`? Setters, relations and invocations on a safety unit. |
| U6 | Duplicate standard unit name; a standard unit named like the safety unit. |
| U7 | Tag table and tag in a unit, a root table with the same name, an FC imported into a unit, and the block attributes for unit access and namespace. |
| U8 | `ICompilable` on a standard unit and on a safety unit. |
| U9 | Delete a unit with content and an incoming relation; what happens to the relation. |

## Evidence rules

Each step records the native return or exception (`nativeOk`, `result`, `error` with the inner chain)
separately from postconditions. A failed step does not prove that nothing changed.

## Run

```powershell
dotnet build scripts/probes/software-units/SoftwareUnitsProbe.csproj -c Release
scripts/probes/software-units/bin/Release/net48/SoftwareUnitsProbe.exe --scratch <empty dir> --output <empty dir>
```

Output: `journal.jsonl` (every step) and `summary.json` (the answers per case).
