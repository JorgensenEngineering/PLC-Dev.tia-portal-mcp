# Software units (M3) live acceptance: standard and safety units on the V21.1 Openness API

## Candidate and scope

On 2026-12-09 the candidate was `be662c02` on `feat/software-units`: the shared unit locator, unit tag
tables, `plc_read list_software_units`, the `compile_check` unit scope and the five `plc_write` unit
operations ([F-0002](../../../adr/fork/F-0002-software-unit-support.md)), on top of the V21.1 retarget. The
Debug build compiled against the installed V21.1 Openness API (`21.1.0.0`) with zero errors; `doctor`
reported host and worker at the candidate.

| Binary under test | SHA-256 |
| --- | --- |
| `TiaMcpServer.dll` | `7259f8075b4c49b13bdfd0151671dfeaa25a54511b24b8fe76082f36c8d4901b` |
| `openness-worker/TiaMcpServer.OpennessWorker.exe` | `4007dc3b0573c117edd0fd17d5356a3e253293829d6ec5b8c7007105f3870444` |

The server ran as a child stdio process of the stdlib MCP client used for M1 (no elicitation
capability), in `full` mode, one fresh host and worker per run, binding explicitly. The fixture was a
disposable project created by the server in a dedicated scratch folder in the user's V21.1 UI Portal,
which held no project; it was closed without saving at the end and the Portal was left empty. Raw
requests and responses stay in the private working area. The native probe behind the design is in
[inputs/2026-12-09-software-units-probe](inputs/2026-12-09-software-units-probe/README.md).

The first `create_project` timed out after the 5-minute worker timeout while TIA's Openness access
dialog (the first attach after a reboot) waited for the user; nothing was created, which a read-only
`list_portals` and the empty scratch folder confirmed. After the user accepted the dialog the same
call succeeded in 49 s.

## Results

| Check | Outcome |
| --- | --- |
| `create_project`, `add_network_device` S7-1513F-1 PN (`6ES7 513-1FL02-0AB0/V2.9`) | Applied; the project is `.ap21_1`. |
| `list_software_units` on the fresh F-CPU | One unit, `SafetyUnit`, `kind:"Safety"`, empty comment item `en-US`, no relations. |
| `list_tag_tables` (no `unitName`) | Root `Default tag table` (no `unitName`) and the safety unit's own `Default tag table_1` with `unitName:"SafetyUnit"`. |
| `browse_project_tree` | Unit node details `UnitKind:"Safety"`. |
| `plc_write` dry run: `create_software_unit` then `create_unit_relation` on the new unit | Preview; the relation `dependsOn` the creation; no guards. |
| `plc_write` apply: two units created (one with author, namespace preset, comment), two relations (one from the safety unit), safety-unit author/namespace/comment updated | All five succeeded, `appliedProperties` as requested, verification `trusted`; `list_software_units` read every value back. |
| Unit tag tables: table, tag, rename, user constant in a standard unit; root table and tag; table and tag in the safety unit | All eight succeeded. The inventory lists every table with its owner, and each new unit has its own default table. The tag created and then renamed in one call verified as `superseded`. |
| `list_tag_tables` with `unitName:"safetyunit"` | Only the safety unit's two tables, under the unit's actual name. |
| Root tag table named like a unit table | Portal refused: `engineering_rejected`, "An attempt was made to create an object that already exists." |
| Duplicate relation | Portal refused: `engineering_rejected`, "A relation to 'Conveyor' with relation type 'SoftwareUnit' already exists." |
| `create_block` FC in a standard unit and a standard FC in the safety unit | Both accepted by Portal; the unit FC read back as source. |
| `compile_check` `unitName` standard unit | `scope:"unit"`, `Success`, 0 errors. |
| `compile_check` `unitName` safety unit, and the whole PLC | `Error`, one Portal message "No F-runtime group found." (no F-runtime group configured on the fresh F-CPU). |
| `compile_check` with `unitName` and `blockPath` | `validation_error` before the worker. |
| `delete_software_unit` on the safety unit | Dry run: root `target_kind_unsupported`; apply: a failed applied item with the same category; no native call. |
| `delete_software_unit` dry run on a standard unit | Guards `plc_deletes_unit_contents` (1 block, 2 tag tables, 1 tag, 1 user constant, 1 relation; the block listed in `removes`) and `plc_unit_has_incoming_relations` (from the safety unit). |
| `update_software_unit` rename onto another unit's name, with an author change | Portal refused at the `Name` setter: `engineering_rejected`, "A software unit or another object with this name already exists." The author was not applied. |
| Apply: rename, delete the safety unit's relation, delete both standard units | All succeeded; the rename verified `superseded` by the later delete of the renamed unit. Afterwards only `SafetyUnit` remains, with no relations; the deleted unit's tables are gone and the root tables remain; reading the deleted unit's FC fails `target_not_found`. |
| `close_project` without saving; `list_portals` | Applied; the Portal holds no project. |

## Observations

- A colliding software-unit rename throws natively instead of being ignored silently as a colliding
  `update_tag` rename was observed to be. The server's rename read-back stays as protection.
- Portal accepted a standard SCL FC inside the safety unit. Whether such a block is valid in a safety
  program is the safety program's own consistency question, which this acceptance does not assess.

## Not covered

Unit-relation types `NonUnitDB` and `TODB` against real data blocks (the probe created both natively);
comment cultures other than `en-US`; blocks, types and patches in units beyond creation and a source
read; cross-references inside units; VCI and `library_write` unit placement (not implemented); a
project with existing F-runtime groups; legacy `.ap21` projects.
