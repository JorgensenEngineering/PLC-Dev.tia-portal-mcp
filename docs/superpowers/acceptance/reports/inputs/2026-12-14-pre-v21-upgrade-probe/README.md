# Pre-V21 project upgrade native probe (2026-12-14)

Probe: `scripts/probes/pre-v21-upgrade/` (standalone, no MCP host or worker), built against the TIA Portal V21.1
API. English UI. Every case started its own headless V21.1 Portal and worked only on copies of the source
project folder in a scratch folder. The probe replaces the scratch path, the copied project folder's name and the
project file's name with `<scratch>`, `<folder>` and `<project>`; it reads no device, block or other object names.

| Folder | Source | What ran |
| --- | --- | --- |
| `v18` | A V18 customer project (`.ap18`, 126 MB, 259 files, 2 devices) | A: `Open`, `OpenWithUpgrade`, `Save(ProjectSaveMode.None)`, `Close`, reopen the upgraded file. B: `OpenWithUpgrade`, `Close` without saving, reopen. |
| `v20` | A V20 project (`.ap20`, 1.4 GB, 3,969 files, 5 devices; folder and project file named differently) | Cases A and B as for `v18`. |
| `v18-collision` | The V18 project again | C: upgrade, close, then upgrade the same source again. D: upgrade with the destination folder pre-created and holding an unrelated `marker.txt`. |

Each step records the native return or exception separately from a snapshot of the case directory (file count,
bytes, a fingerprint of relative path, size and write time, top-level entries) and the diff to the previous
snapshot. `summary.json` also holds the original source folder's snapshot before and after the run: unchanged in
all three runs.

| Observation | V18 | V20 |
| --- | --- | --- |
| `Projects.Open(<project>.ap18/.ap20)` | Refused, `EngineeringTargetInvocationException`: "Compatibility error. Project … with version 'V18' can only be opened with a software product of the same version. The current product version is 'V21.1'." Nothing written. | Same, version 'V20' |
| `Projects.OpenWithUpgrade` | Succeeded in 161–189 s | Succeeded in 723–764 s |
| Upgraded project | New sibling folder `<folder>_V21_1\<folder>_V21_1.ap21_1`, named after the source **folder**, not the project file | Same (`<project>.ap20` became `<folder>_V21_1.ap21_1`) |
| Written next to it | `<folder>_V21_1.backup\` and the upgrade log `<folder>_V21_1__2101.0.147.1_<n>.txt` in the parent folder | Same |
| Written into the source folder | 2 added and 10 changed files under `<folder>\Logs`; the source project file is kept | Same |
| Opened project after the upgrade | The `.ap21_1`, `IsModified: true`, both devices | The `.ap21_1`, `IsModified: false`, all five devices |
| `Save(ProjectSaveMode.None)` | Saved in place; the reopened project is unmodified | Nothing to save; reopened unmodified |
| `Close()` without saving | The upgraded `.ap21_1` stays on disk and reopens (V18 reopens with `IsModified: true`) | Stays and reopens unmodified |
| Case directory afterwards | 310 MB (126 MB source) | 3.8 GB (1.4 GB source) |
| Destination already holds an earlier upgrade (C) | Upgraded into `<folder>_V21_1_1\<folder>_V21_1_1.ap21_1` with its own `.backup` and log; the earlier upgrade untouched | not run |
| Destination holds an unrelated file (D) | Upgraded into `<folder>_V21_1_1`; `marker.txt` unchanged | not run |

`Project.Version` is the project's own version property ("3.0" in the V20 project, empty in the V18 one), not the
TIA Portal version. No project here needed a UMAC login or reported a missing product. Archives (`.zap18`,
`.zap20`, `RetrieveWithUpgrade`) and versions other than V18 and V20 were not probed. Kept for the pre-V21 projects
item in [`docs/IMPROVEMENT_LOG.md`](../../../../../IMPROVEMENT_LOG.md). No MCP envelopes.
