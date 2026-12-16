# Guard re-qualification native probe (2026-12-11)

Probe: `scripts/probes/guard-requalification/` (standalone, no MCP host or worker). English UI. The same source
builds against the V21.1 API (`GuardProbeV211.exe`) and, as a control, against the V21 API (`GuardProbeV21.exe`).
Every run started its own headless Portal and created its own project in a scratch folder (`<scratch>`): one
S7-1513 (`6ES7 513-1AM03-0AB0`, the newest firmware each catalog offers: V4.2 on V21.1, V4.1 on V21) with tag table
`T` (tags `A`, `B`), Ethernet subnets `SubnetA` and `SubnetB`, and for the VCI case an S7-1513F
(`6ES7 513-1FM03-0AB0`) with a safety runtime group `RTG1` created through `RuntimeGroups.Create`.

| Run | Build | What ran |
| --- | --- | --- |
| `v211-full` | V21.1 | All cases: archive (A0–A4, aftermath), tag rename (T1–T3), subnet rename (N1–N4), VCI (V0–V8). |
| `v211-vci` | V21.1 | VCI cases only (`--only V`), with the worker's backslash-rooted export path; the compile hung and the probe's Portal was stopped. |
| `v21-full` | V21 | All cases, control. |
| `v21-vci` | V21 | VCI cases only, with the worker's export path; ended by the crash. |

Each journal step records the native return or exception separately from postconditions (names read back,
directory trees with sizes and write times, block facts, compiler messages, export files and mappings).

| # | Case | V21 | V21.1 |
| --- | --- | --- | --- |
| A0 | Compressed archive outside the project folder (control) | Written | Written |
| A1–A3 | Compressed archive into the project folder, a subfolder (with a marker file), a nested subfolder | `EngineeringTargetInvocationException`: "Unable to archive the project. Archiving failed. A project directory that already exists cannot be saved. Select a different path." No archive written. | Same |
| A4 | Uncompressed archive into a subfolder | Same refusal | Same refusal |
| A9 | After the T and N cases: save, close, re-open | Subfolders and marker intact throughout | Same |
| T1, T2 | `PlcTag.Name` set to another tag's name, and to a case variant of it | Returned; read-back still the old name | Same |
| T3 | Rename to a unique name (control) | Renamed | Renamed |
| N1, N3 | Subnet rename to another subnet's name / case variant, inside `ExclusiveAccess` + transaction, read inside, `CommitOnDispose` | Returned and committed; name unchanged | Same |
| N2 | Same, without a transaction | Returned; name unchanged | Same |
| N4 | Unique rename in a transaction (control) | Renamed | Renamed |
| V0 | Runtime group `RTG1`: OB `FOB_RTG1` | SCL, `CyclicInterrupt.Safety`, number 123 = `FOBNumber`, inconsistent: matches the worker's guard predicate | Same |
| V2 | Export the OB as `SimaticML` (uncompiled) | Refused: "FOB_RTG1 object(s) is not consistent" | Refused: "Object 'FOB_RTG1' is not exportable" |
| V3 | Export the main safety block (F_FBD) as `SimaticSD` (control) | Exported (`Main_Safety_RTG1.s7dcl`) | Exported |
| V4 | Export the OB as `SimaticSD` (uncompiled) | **`NonRecoverableException`; the probe's Portal ended** | Refused: "not exportable" |
| V5–V8 | Compile the F-PLC (0 errors, OB consistent), then export the OB as `SimaticML`/`SimaticSD` | Not reached | Refused: "not exportable" (`v211-full`); in `v211-vci` the compile after V3's export hung |

Probe defects found and fixed during the runs (no effect on the observations above): the first V21.1 run timed
out at Portal start while the Openness dialog was unanswered; two runs passed the VCI export directory as an
absolute path and then as a relative path without the leading backslash the worker uses (`VciFileKey`), which
V21 rejects as relative and V21.1 as invalid. In `v211-full` and `v21-full` the VCI exports used the
unrooted relative form: the OB's "not exportable" (V21.1) is checked before the path, the other exports there
are path errors. `v211-vci` and `v21-vci` use the worker's form.

Kept for the [guard re-qualification report](../../2026-12-11-guard-requalification.md) and
[F-0005](../../../../../adr/fork/F-0005-v21-1-guard-requalification.md). Each run folder holds `journal.jsonl` and
`summary.json` (the V21 VCI summary lacks the V section because the crash ended the run before it was written;
the journal has every step). No MCP envelopes. Scratch paths replaced by `<scratch>`.
