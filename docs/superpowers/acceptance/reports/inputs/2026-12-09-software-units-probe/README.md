# Software-unit native probe (M3.0, 2026-12-09)

Probe: `scripts/probes/software-units/` (standalone, no MCP host or worker), Openness
`21.1.0.0` from `Portal V21.1\PublicAPI\V21.1\net48`, English UI. `run-1` used a probe-owned headless
Portal and a scratch project with one F-CPU (`6ES7 513-1FL02-0AB0/V2.9`); it was closed without
saving. Each step records the native return or exception separately from postconditions.

Enum values: `UnitRelationType` SoftwareUnit = 0, NonUnitDB = 1, TODB = 2; `UnitAccessType`
Published = 0, Unpublished = 1.

| # | Question | Native outcome | Observation |
| --- | --- | --- | --- |
| U1 | Units on a fresh F-CPU | Returned. | Group `Software units`: no standard units, **one safety unit `SafetyUnit`** present from the start. |
| U2 | Create, rename | `Units.Create` returned twice; `Name` set returned. | Rename read back; `Find` finds only the new name. |
| U3 | Setters, standard unit | All returned. | `Author`, `NamespacePreset`, `Comment` (one `en-US` item) and `Name` read back. |
| U3 | Setters, safety unit | All returned. | The same four read back: a safety unit **can be renamed** and edited. |
| U4 | Relations | `Create` returned for SoftwareUnit → UnitB, NonUnitDB → RootDb and SoftwareUnit → MissingUnit. A duplicate SoftwareUnit → UnitB threw `EngineeringTargetInvocationException` "A relation to 'UnitB' with relation type 'SoftwareUnit' already exists." | Portal does not check that the target exists. `Find` works; `RelatedObject` set to a nonexistent name reads back; `Delete` removes each relation. |
| U4 | Relations on a safety unit | Create and delete returned. | Count 1, then 0. |
| U5 | Create a safety unit | `IEngineeringComposition.Create` threw `EngineeringNotSupportedException` "'Create' is not supported by type '…PlcSafetyUnitComposition'". | **No native create route.** The safety unit exposes no invocations (no delete). |
| U6 | Names | A duplicate `UnitB` and a standard unit named `SafetyUnit` both threw `EngineeringTargetInvocationException` "A software unit or another object with the name '…' already exists." | Unit names are unique across standard and safety units. |
| U7 | Unit content | Tag table plus tag created in the unit; FC imported into the unit. A **root** tag table with the same name as the unit's table threw "An attempt was made to create an object that already exists." | Each unit gets its own default tag table (`Default tag table_3` here). **Tag-table names are unique across the PLC root and all units.** Block unit access is the attribute **`Access`** (`Unpublished` for the new FC); `Namespace` is a property/attribute (empty). |
| U8 | Compile | `GetService<ICompilable>` non-null on a standard and on the safety unit; the standard unit compiled `Success`, 0 errors. | Units are compilable. |
| U9 | Delete with content and an incoming relation | `UnitB.Delete()` returned. | The unit and its content are gone; the **incoming relation in UnitA2 remains**, pointing at the deleted name. |

Kept for the [software-unit live acceptance](../../2026-12-09-software-units-live.md). Files:
`run-1/journal.jsonl` (one line per native step: call, return or exception, elapsed time) and
`run-1/summary.json` (the per-case observations above). No MCP envelopes; no scratch paths.
