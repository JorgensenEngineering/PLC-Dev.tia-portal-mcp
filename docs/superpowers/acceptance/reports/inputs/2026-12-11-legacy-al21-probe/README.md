# V21 (`.al21`) global-library native probe (M4.0, 2026-12-11)

Probe: `scripts/probes/legacy-ap21/` with `--library-cases` (standalone, no MCP host or worker). English UI.
Each run started its own headless TIA Portal V21.1 and worked only in a scratch folder (`<scratch>`) on
fresh copies of the V21 fixture library `LegacyLibV21.al21` (one master-copy folder), built with the V21
API by the earlier `fixture-2` run of the [legacy `.ap21` probe](../2026-12-09-legacy-ap21-probe/README.md).

| Run | What ran |
| --- | --- |
| `run-g` | Cases G1–G6. |
| `run-g7` | Case G7 alone (`--only G7`). |

Each journal step records the native return or exception separately from postconditions (path,
`IsModified`, master-copy folder names, whether the object is still listed in `GlobalLibraries`, file
listings with size and UTC write time).

| # | Case | Native outcome | Postcondition |
| --- | --- | --- | --- |
| G1 | Compressed `Archive` of an unmodified `.al21`: names `LibBare`, `LibNamed.zal21_1`, `LibLegacy.zal21` | All returned. | Portal keeps each requested name exactly: `LibBare` (no extension), `LibNamed.zal21_1`, `LibLegacy.zal21`. Unlike projects (L9), no legacy extension is substituted. |
| G2 | Change (new folder), then `Archive("LibDirty.zal21_1")` | `EngineeringTargetInvocationException`: "Operation is not possible while user global library has unsaved changes, please save the library before performing 'Archive'". | Nothing written; the library stays modified. |
| G3 | `Save(SaveAsNewVersion)`, unmodified | Returned. | No-op: path stays `.al21`, files unchanged; re-opens as `.al21`. |
| G4 | Change, `Save(SaveAsNewVersion)`, second change, `Save(None)`, `Archive("LibUpgraded.zal21_1")` | All returned. | `LegacyLibV21.al21` is replaced by `LegacyLibV21.al21_1`; `library.Path` follows it; the same object stays in `GlobalLibraries` with the new path; `IsModified` false. The later `Save(None)` and archive work (`LibUpgraded.zal21_1`). Re-opening the `.al21_1` shows both changes. |
| G5 | Change, `Close()` | Returned. | The change is discarded: the `.al21` is untouched and re-opens without it. |
| G6 | `Retrieve` and `RetrieveWithUpgrade` of G1's `LibNamed.zal21_1` | Both returned. | Both give `LegacyLibV21.al21`, not modified: the archive extension does not encode the format. |
| G7 | `Save(None)`, unmodified | Returned. | No file changed (same size and write time); re-opens as `.al21`. |

Together with case L11 of the legacy `.ap21` probe (`Save(None)` after a change throws
`EngineeringProjectVersionException`), this backs the [V21 library live acceptance](../../2026-12-11-legacy-al21-live.md)
and [F-0004](../../../../../adr/fork/F-0004-explicit-v21-library-upgrade.md). Each run folder holds
`journal.jsonl` (one line per native step) and `summary.json` (the per-case observations). No MCP
envelopes. Scratch paths replaced by `<scratch>`.
