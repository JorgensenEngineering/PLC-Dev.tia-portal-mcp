# Guard re-qualification native probe (V21.1, with a V21 control)

This standalone probe repeats the native operation behind four guards whose evidence came from TIA Portal V21:
archive output inside the project folder, the PLC tag rename collision, the subnet rename collision and the VCI
`SimaticSD` export of a safety runtime group's cyclic-interrupt OB. It references neither the MCP host nor the
worker. Its journals are kept in
[inputs/2026-12-11-guard-requalification-probe](../../../docs/superpowers/acceptance/reports/inputs/2026-12-11-guard-requalification-probe/README.md);
the decision they informed is [F-0005](../../../docs/adr/fork/F-0005-v21-1-guard-requalification.md).

The same `Program.cs` builds twice:

- `GuardProbeV211.exe` against the V21.1 API (`Portal V21.1\PublicAPI\V21.1\net48`).
- `GuardProbeV21.exe` against the V21 API (build property `TiaV21Control=true`), the control.

## Safety

- Every run starts its **own** Portal without a user interface and never attaches to another Portal.
- It creates its own project inside an empty `--scratch` directory and closes it without saving at the end.
- The VCI cases run last: on V21 the `SimaticSD` export of the safety OB ends the probe's own Portal.
- On the first run of each executable TIA Portal shows an Openness access dialog.

## Cases

| Case | Question |
| --- | --- |
| A0–A4 | `Project.Archive` outside the folder (control), into the project folder, a subfolder with a marker file, a nested subfolder, and uncompressed into a subfolder. |
| A9 | After the T and N cases: save, close and re-open; are the subfolders and marker intact? |
| T1–T3 | `PlcTag.Name` set to another tag's name, to a case variant of it, and to a unique name (control); name read back. |
| N1–N4 | Subnet rename to another subnet's name in the worker's shape (`ExclusiveAccess` + transaction, read inside, commit), without a transaction, to a case variant, and to a unique name (control). |
| V0 | An S7-1513F with runtime group `RTG1`: does its OB match the worker's guard predicate (SCL, `CyclicInterrupt.Safety`, `FOBNumber`)? |
| V2–V8 | VCI export with the worker's path form: the OB as `SimaticML` and `SimaticSD`, the main safety block as `SimaticSD` (control), then the same after compiling the F-PLC. `--compile-first` compiles before any export. |

## Run

```powershell
dotnet build scripts/probes/guard-requalification/GuardRequalificationProbe.csproj -c Release
dotnet build scripts/probes/guard-requalification/GuardRequalificationProbe.csproj -c Release -p:TiaV21Control=true

scripts/probes/guard-requalification/bin/Release/net48/GuardProbeV211.exe --scratch <empty dir> --output <empty dir> [--only A|T|N|V] [--compile-first]
scripts/probes/guard-requalification/bin/v21/Release/net48/GuardProbeV21.exe --scratch <empty dir> --output <empty dir> [--only A|T|N|V] [--compile-first]
```

Output: `journal.jsonl` (every step, native result separate from postconditions) and `summary.json`.
