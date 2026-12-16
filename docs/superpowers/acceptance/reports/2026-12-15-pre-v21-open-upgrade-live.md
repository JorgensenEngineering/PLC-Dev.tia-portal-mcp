# Pre-V21 projects: `open_project` `upgrade:true` live through the MCP server

## Candidate and scope

On 2026-12-15 the candidate was `ec04f627` on `feat/pre-v21-projects`
([F-0007](../../../adr/fork/F-0007-explicit-pre-v21-project-upgrade.md)). The Debug build compiled against the
installed V21.1 Openness API (`PublicAPI\V21.1\net48`, assembly `21.1.0.0`, file version `2101.0.147.1`) with
zero errors. The next commit changed only guard and parameter description text.

| Binary under test | SHA-256 |
| --- | --- |
| `TiaMcpServer.dll` | `48c86a3e440e9bb278d1df3097e8ea4ac79ea0578cbfcd038cbc969569478f41` |
| `openness-worker/TiaMcpServer.OpennessWorker.exe` | `fa694a26bd87f9e911a8269f3e39e76725ee1a4c2757691bbea064012963bbdb` |

The server ran in `read-write` mode as a child stdio process of a stdlib MCP client that declared form
elicitation and accepted every confirmation with `confirm:true`, recording each prompt. The default 5-minute
worker timeout was left in place. Raw requests and responses are not kept.

**Portal.** A standalone helper started its own TIA Portal V21.1 without a user interface and created a throwaway
`Seed.ap21_1` in a scratch folder. A user UI Portal with another project was also running, so the server's
fail-closed selection needed an exact target: `bind_project` with the seed's path and the headless Portal's PID,
then `close_project` on the seed, left the worker attached to the empty headless Portal. The server never
attached to the user's Portal. The helper disposed its Portal at the end.

**Fixture.** A copy of the Siemens Code2Docu demo project for V18 (SIOS entry 109809007; `.ap18`, 9.9 MB,
191 files, no customer data) in a scratch folder renamed `Demo V18`, so folder and project file are named
differently, as in the probe's V20 case.

## Results

| Step | Outcome |
| --- | --- |
| `tools/list` | 21 tools; `open_project` inputs `dryRun`, `forceRebind`, `previewId`, `projectPath`, `upgrade`. |
| `bind_project` seed path + PID | Verified binding on the headless Portal in 8 s; no Openness dialog was needed. |
| `close_project` seed | One prompt; applied. |
| `open_project` `.ap18` without `upgrade` | `validation_error`, `isError:true`, no prompt, no worker call; the message names `upgrade:true`. |
| `open_project` `upgrade:true`, `dryRun:true` | `preview`, contract `2.4`; one info guard `project_upgrade_creates_copy`; `destinationDirectory` `…\Demo V18_V21_1`, `destinationProjectPath` `…\Demo V18_V21_1\Demo V18_V21_1.ap21_1`, `targetExists:false`, `rebindsToDestination:true`. |
| `open_project` `upgrade:true` | One prompt naming the source and the predicted copy; applied in 44 s. `result.projectPath` and the verified binding are `…\Demo V18_V21_1\Demo V18_V21_1.ap21_1`; verification succeeded. The copy opened with `isModified:true`, as the probe's V18 project did. |
| `get_project_status` | The copy, with full metadata. |
| `save_project` | One prompt; applied, verified saved. |
| `close_project` `saveBeforeClose:true` | One prompt; applied; the worker stayed attached to the empty headless Portal. |
| Second `open_project` `upgrade:true`, `dryRun:true` | Guards `project_upgrade_creates_copy` and `project_upgrade_destination_exists` (info); `targetExists:true`, `destinationProjectPath:null`; the prompt text says "in a new suffixed folder". |
| Second `open_project` `upgrade:true` | Applied in 20 s; bound to `…\Demo V18_V21_1_1\Demo V18_V21_1_1.ap21_1`. |
| `close_project` `saveBeforeClose:false` | Acknowledge guard `discards_unsaved_changes` (the copy was modified); one prompt; applied. |

## Files afterwards

- The source `.ap18` is byte-identical (SHA-256 before and after). The upgrade created `Demo V18\Logs` with
  14 files.
- Next to the source folder: `Demo V18_V21_1\Demo V18_V21_1.ap21_1`, `Demo V18_V21_1_1\Demo V18_V21_1_1.ap21_1`,
  `Demo V18_V21_1.backup` and `Demo V18_V21_1_1.backup`.
- Unlike the probe's two larger projects, Portal wrote **no upgrade log** (`<folder>_V21_1__<build>_<n>.txt`) for
  this project; the guard and documentation now say "for some projects also an upgrade log".

## Not covered

A large project and the 60-minute timeout path through MCP, a second collision (`_V21_1_1` also taken), versions
other than V18 and V20, UMAC-protected projects, missing products, and full mode (the lifecycle path is shared and
covered by the FakeWorker protocol tests).
