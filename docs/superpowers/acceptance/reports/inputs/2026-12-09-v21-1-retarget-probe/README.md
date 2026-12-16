# Native probe evidence: V21.1 retarget (2026-12-09)

Backs the [V21.1 retarget live acceptance](../../2026-12-09-v21-1-ap21-1-live.md) and
[F-0001](../../../../../adr/fork/F-0001-target-tia-portal-v21-1.md). Each `journal.jsonl` records every
direct Openness step (native return or exception, separate from postconditions); `summary.json` holds
the answers per case. There are no MCP envelopes.

Probe: `scripts/probes/v21-1-retarget/` (standalone, no MCP host or worker). Openness API
`Siemens.Engineering.Base, Version=21.1.0.0` from `Portal V21.1\PublicAPI\V21.1\net48`; English UI.
Scratch paths are replaced by `<scratch>` (`<scratch-8.3>` for the short form). Volume `C:` has 8.3
short-name creation enabled.

| Run | What ran |
| --- | --- |
| `run-1` | Full probe: own headless V21.1 Portal, scratch project, PLC fixture, cases C1–C9. No other Portal was running. |
| `run-2-foreign-processes` | List mode (V21.1 API) while a probe-started, empty **V21** Portal (UI) was open. |
| `run-3-control-v21-api` | Control: the same list mode compiled against the **V21** API, `--no-attach`, same V21 Portal. |
| `run-4-foreign-processes-recheck` | V21.1 list mode again, immediately after the control. |
| `run-5-user-portals-v211-api` | V21.1 list mode, `--no-attach`, with two user-started Portals open (one V21, one V21.1; no project open in either). |
| `run-6-user-portals-v21-api` | V21 control list mode, `--no-attach`, same two Portals. |
| `run-7-full-with-user-portals` | Full probe again with the same two user Portals open (scratch folder `v211-phase0-run7`). It listed the user V21.1 Portal and its own headless one, not the V21 Portal. Every C2–C9 answer is identical to `run-1`. |

All native steps returned, except one expected refusal (C4 below).

## Results

| # | Question | Native outcome | Postcondition / observation |
| --- | --- | --- | --- |
| 1 | Does the V21.1 API list a V21 Portal? | `GetProcesses()` returned `[]` (runs 2 and 4). | Control (run 3): the V21 API listed the same Portal (`Portal V21\bin\Siemens.Automation.Portal.exe`, `WithUserInterface`). **The V21.1 API does not see V21 Portals**, so no attach was attempted. The V21.1 API listed its own headless Portal with path `Portal V21.1\bin\Siemens.Automation.Portal.exe`. With user-started V21 and V21.1 Portals both open (runs 5 and 6), **each API listed only its own version's Portal**: V21.1 listed only the V21.1 UI Portal, and V21 listed only the V21 one. The shipped V21 worker therefore can't see V21.1 Portals. |
| 2a | `Projects.Create` extension | Returned. | `ProbeV211.ap21_1`. The project folder holds `ProbeV211.ap21_1`, `ProbeV211.info` and `ProjectInfo.txt`. **`project.Version` is `""` (empty)** for a new V21.1 project. |
| 2b | Compressed `Project.Archive` naming | Both calls returned. | A bare name `ProbeArchiveNoExt` produces a file **without an extension**, as on V21. The name `ProbeArchiveExt.zap21_1` produces exactly that file. The server must append `.zap21_1`. |
| 2c | `Project.SaveAs` naming | Returned. | The copy is `<copyDir>\ProbeV211Copy.ap21_1`, and the open project switches to it. The worker's `*.ap??` pattern **did** find it, but only through the 8.3 short name `PROBEV~1.AP2`. `*.ap21*` also finds it. |
| 2d | Global library | Create, both saves, archive and close all returned. | The library is `ProbeLibV211.al21_1`. A compressed archive with a bare name has **no extension**, so the server must append `.zal21_1`. |
| 3 | SimaticML | Export of uncompiled `Main` refused: `EngineeringTargetInvocationException` "Inconsistent blocks and PLC data types (UDT) cannot be exported." It exported after a diagnostic compile. | Export header: **`<Engineering version="V21.1">`**. The `.ap21_1` project accepted SCL FC imports declaring **both `V21` and `V21.1`** (each block exists afterwards). |
| 4 | `Save(ProjectSaveMode.None)` vs `Save()` on `.ap21_1` | Both returned. | Identical: `IsModified` true → false, path unchanged, `Version` still `""`. The same holds for `UserGlobalLibrary` saves. |
| — | Local session (`.als21_1`, engineering extension) | Not probed. | Needs a V21.1-compatible Project Server and server project. `.amc21_1` remains unconfirmed. |

## How the retarget used these results (PR #1)

- **Portal selection:** no V21-process filter was added, because the V21.1 API never lists V21 Portals. The doctor warns when only Portals of another version are running.
- **SimaticML:** `BlockSourceGenerator.EngineeringVersion` stays `"V21"`; V21.1 accepts it for `.ap21_1` projects. Exports carry `V21.1`.
- **Saves:** the switch to `Save(ProjectSaveMode.None)` is behavior-neutral on `.ap21_1` projects and libraries.
- **Archives:** the server appends `.zap21_1` / `.zal21_1`, because Portal adds no extension itself.
- **Save-as discovery:** fixed, because the old `*.ap??` pattern only works where 8.3 names exist.
- **Local-session engineering extension:** unresolved; `.amc21` and `.amc21_1` are both accepted until a local-session probe confirms the form.
- **Legacy detection:** `project.Version` is empty for a current project, so the `.ap21` extension stays the primary signal for a legacy project.
