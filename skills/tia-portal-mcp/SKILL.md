---
name: tia-portal-mcp
description: >
  TIA Portal MCP server (tools such as bind_project, plc_read, plc_write, open_project): use before
  calling its tools to read or change a TIA Portal V21.1 project, to save or upgrade a V21 or older
  project, or when a tool name such as execute_read_batch or preview_write_batch is not found.
---

# TIA Portal MCP server

The server works on a project that is open in a running TIA Portal V21.1 on this computer. Use it for
inspection and bounded changes. For loops, bulk generation or anything its tools do not offer, use TIA
Openness (C# or Python) instead. Each tool's own description and schema name its operations and
parameters; this skill adds the order of calls, the safety rules and the current names of retired tools.

## Tools by access mode

The server starts in one access mode; the tool list shows which one.

| Mode | Tools |
| --- | --- |
| read-only, the default (9) | `get_project_status`, `bind_project`, `browse_project_tree`, `plc_read`, `network_read`, `hmi_read`, `vci_read`, `library_read`, `read_cross_references` |
| read-write and full (21) | the nine above, plus `compile_check`, `plc_write`, `network_write`, `hmi_write`, `vci_write`, `library_write`, `open_project`, `create_project`, `save_project`, `save_project_as`, `archive_project`, `close_project` |

When a write tool is missing, the server runs read-only. The user changes that with `--access-mode`
(`read-write` or `full`) or `TIA_MCP_ACCESS_MODE`, then restarts the client.

## Start every session with a binding

1. `get_project_status` (no arguments) shows the bound project, or the only open one.
2. `bind_project` attaches the session to a project that is already open. Without arguments it binds
   the only open project or lists the candidates; pass `projectPath` to choose one, and
   `forceRebind:true` to move to a different project. Binding never opens, saves or changes a project.
3. Every content tool needs the binding. `binding_conflict` means: call `bind_project`, then repeat.

The first attach of a new server build makes TIA Portal show its Openness access dialog. Tell the user
to accept it (preferably "Yes to all"); the call waits for it until the worker timeout.

## Reading

- Read tools take `operations`: up to 50 items, each with a unique `operationId`. Items run
  independently, so one failed item leaves the others intact.
- Find objects first with `browse_project_tree`, then read them with the domain tool: `plc_read`
  (blocks, types, tag tables, software units), `network_read`, `hmi_read`, `vci_read`, `library_read`,
  `read_cross_references`.
- A result too large for the response budget is omitted whole, with guidance: narrow the request or
  repeat that item in its own call.

## Changing project content

`plc_write`, `network_write`, `hmi_write`, `vci_write` and `library_write` apply immediately when
`dryRun` is omitted, and they show the user no prompt. Work in two steps:

1. Call the tool with `dryRun:true` and show the user the effects and guards.
2. After the user agrees, call the same tool with only `previewId` from that preview. It replays the
   exact previewed request, re-checks the current state and stays valid for 10 minutes on the same
   binding. A preview that reports a `block` guard has no `previewId`: resolve the guard first.

Items run in caller order and stop at the first failure without rollback: earlier items stay applied.
A response with `success:false` and `error:null` means items were attempted, so read the current state
before trying again. `isError:true` means the request was rejected before anything ran.

- **PLC block or type content:** read it with `plc_read` and keep its `contentHash`. Write it back
  with `update_block_logic` or `update_type_content`, passing `content` and that hash as
  `expectedContentHash`, or change parts of a block with `patch_block_logic`. Then run `compile_check`.
- **Library type content:** `plc_read` the linked instance, then `library_write` `create_type_version`
  and `release_type_version`. A `plc_write` on a linked instance can remove its library linkage.

## Project lifecycle

`open_project`, `create_project`, `save_project`, `save_project_as`, `archive_project` and
`close_project`. In read-write mode each actual call asks the user to confirm it; in full mode it runs
directly. `dryRun:true` describes the effects without changing anything. Only `open_project` and
`create_project` open a project; reads and `bind_project` never do. The project open in the user's
Portal is the user's work: save, close or replace it only when the user asks.

- **V21 projects (`.ap21`)** open directly, but TIA Portal V21.1 refuses to save any change to them in
  the V21 format. Ask the user which way to go:
  - `save_project` with `saveAsNewVersion:true` turns `X.ap21` into `X.ap21_1`, which V21 can no
    longer open;
  - `save_project_as` saves a V21.1 copy and leaves the V21 project unchanged;
  - `close_project` with `saveBeforeClose:false` discards the changes.
- **Projects from V20 and older (`.ap20`, `.ap18`, …)** open only with `open_project` `upgrade:true`.
  Siemens documents V14 to V20 as upgradable; for older projects TIA Portal decides. It writes an
  upgraded copy, `<folder>_V21_1\<folder>_V21_1.ap21_1` next to the source folder (suffixed `_1` when
  that name is taken), keeps the source project file, and the session binds to the copy. A large
  project takes many minutes; the call waits up to 60 minutes. `dryRun:true` names the expected copy.

## Failures

| Category | Meaning and next step |
| --- | --- |
| `validation_error` | The request shape is wrong; correct it from the message. |
| `binding_conflict` | No usable binding; call `bind_project`. |
| `state_changed` | The object changed since it was read, for example a stale `expectedContentHash`; read again. |
| `engineering_rejected`, `worker_operation_failed` | TIA Portal refused. `engineeringError` carries its exception type and message, in the Portal's UI language. |
| `access_denied` | A lifecycle confirmation was declined or cancelled, or the client cannot show one. |
| `portal_lost` | TIA Portal went away; the binding is gone. Bind again before anything else. |
| `worker_timeout`, `worker_crashed` | The outcome is unknown. Read the current state before deciding on a new call. |

## Retired names

Older guidance may name tools this server no longer has. Map them like this:

| Retired | Current |
| --- | --- |
| `execute_read_batch` | `plc_read` (`get_block_content`, `get_type_content`, `list_tag_tables`), `network_read` (`read_hardware_config`, `search_equipment_catalog`), `read_cross_references`, `browse_project_tree`, `get_project_status`, `compile_check` (read-write) |
| `preview_write_batch`, then `apply_write_batch` | the domain write tool with `dryRun:true`, then `previewId` |
| `safetyToken`, `confirm:true` | none: previews use `previewId`; lifecycle prompts come from the server |
| `yamlContent`, `sourceContent` | `content` with `expectedContentHash` |
| `projectPath` on reads or `get_project_status` | `bind_project` |
| `start_plc`, `stop_plc` | removed: no mode controls a PLC |
