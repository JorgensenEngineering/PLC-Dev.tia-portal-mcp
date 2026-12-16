# V21 global libraries (M4) live acceptance: explicit V21.1 upgrade on save_global

## Candidate and scope

On 2026-12-11 the candidate was the M4 working tree on `feat/legacy-al21` (on top of `main` at
`7efea9f4`): `library_write` `save_global` `saveAsNewVersion`, the V21-library info guards, the refusal
remediation and write contract `2.2` ([F-0004](../../../adr/fork/F-0004-explicit-v21-library-upgrade.md)).
The Debug build compiled against the installed V21.1 Openness API (`21.1.0.0`); the default suite
(10,198) and the packaging suite (39) passed on this source, and the reference-stub build succeeded.

| Binary under test | SHA-256 |
| --- | --- |
| `TiaMcpServer.dll` | `e6b7dc1d2cd21b26a7c1faadb27a80eefff73dd8004a30c21a03812e8540d4c6` |
| `openness-worker/TiaMcpServer.OpennessWorker.exe` | `a1060d81360e2c4cafe3cfe08aec75ee1aa2198f6a9394f16b86a66e8fccad07` |

The server ran as a child stdio process of the stdlib MCP client used for M1–M3 (no elicitation
capability), in `full` mode, against the user's TIA Portal V21.1 UI instance, which had no project open.
The server opened a copy of the M1 acceptance project (`AcceptanceA.ap21_1`) for the binding and closed it
without saving at the end. The libraries were two fresh copies (`changed`, `clean`) of the V21 fixture
library `LegacyLibV21.al21` (one master-copy folder, built with the V21 API). Raw requests and responses
stay in the private working area. The native probe is in
[inputs/2026-12-11-legacy-al21-probe](inputs/2026-12-11-legacy-al21-probe/README.md).

A first attempt timed out in `open_project` (worker timeout, 5 minutes) while the Openness access
dialog for the rebuilt worker was unanswered; it changed nothing and was stopped. The run below
followed after the dialog was accepted.

## Results

| Check | Outcome |
| --- | --- |
| `open_project` (disposable `.ap21_1`), `get_project_status` | Applied; bound and verified. |
| `open_global` of the `changed` `.al21` | Applied; `alreadyOpen:false`, path `.al21`. |
| `save_global` `saveAsNewVersion:true` dry run, unmodified | Preview without guards. |
| `create_folder M4Live` | Applied; the library is now modified. |
| `save_global` dry run (no opt-in); `close_global` `closeAction:"save"` dry run | Info guard `library_save_requires_upgrade` on each. |
| `save_global` `saveAsNewVersion:true` dry run | Info guard `library_version_upgrade`; effect note "saveAsNewVersion replaces '…\LegacyLibV21.al21' with '…\LegacyLibV21.al21_1'." |
| `save_global` (no opt-in) | Failed item: `engineering_rejected`, `engineeringError.type` `EngineeringProjectVersionException` with Portal's "Saving the project/library would change the minimum required version from TIA Portal V21 to TIA Portal V21.1", followed by the remediation (save with `saveAsNewVersion:true`, or `close_global` with `closeAction:discard`). Root `success:false`, `error:null`. |
| `close_global` `closeAction:"save"` | Failed item with the same type and the close remediation (save first with the opt-in, or discard). The library stayed open. |
| `archive_global` (unsaved changes) | Failed natively: "Operation is not possible while user global library has unsaved changes, please save the library before performing 'Archive'"; no archive written. |
| `save_global` `saveAsNewVersion:true` | Applied: `saved:true`, `library.libraryPath` `…\LegacyLibV21.al21_1`, `upgradedFromPath` `…\LegacyLibV21.al21`; verification `trusted`. The folder holds `LegacyLibV21.al21_1` and no `.al21`. |
| `library_read` after the upgrade | `inspect_library` by the `.al21_1` path: open, `isModified:false`, user library. `list_children` (master copies): `LegacyFolder`, `M4Live`. |
| Change, `save_global` (no opt-in) on the upgraded library | Dry run without guards; applied, path unchanged. |
| `archive_global` `M4Upgraded`; `close_global` save | Archive `M4Upgraded.zal21_1` written; close with `saved:false` (already clean). |
| `clean` copy: `open_global`, `save_global`, `save_global` `saveAsNewVersion:true`, `archive_global M4Clean`, `close_global` discard | All applied; both saves left the path `.al21` without `upgradedFromPath`; the `.al21` file kept its size and write time; archive `M4Clean.zal21_1`. |
| `close_project` `saveBeforeClose:false`; `list_portals` | Applied; the Portal again has no project open and the server holds no binding. |

## Limits

- Read-write prompting of a call with the opt-in (the confirmation names the upgrade) and the
  unreadable-modified-state path are covered by tests only.
- Re-opening an upgraded library in TIA Portal V21 was not tested. That V21 cannot open it rests on
  Portal's refusal text for the library ("would change the minimum required version from TIA Portal V21
  to TIA Portal V21.1") and on probe case V1, where V21 refused upgraded `.ap21_1` projects.
- Local sessions, read-only opened V21 libraries and a library whose path cannot be read were not exercised.
