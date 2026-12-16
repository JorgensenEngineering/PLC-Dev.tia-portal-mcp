# F-0008: The fork finds every TIA Portal V21.x that serves its API and reads V21.x file families

**Status:** Proposed
**Decided:** —   **Recorded:** 2026-12-16
**Area:** platform
**Supersedes:** F-0001 in part: its installation lookup (one hard-coded V21.1 key and folder) and its
two-member extension families. The V21.1 build target stays.
**Current home:** [Openness API target](../../ARCHITECTURE.md#openness-api-target-opennessapitarget) (to be
updated with the decision).

## Context

Siemens' "Hints for writing long-term stable code" (TIA Portal V21.1 Openness readme) asks applications to
resolve the Openness assemblies at runtime "using the TIA Portal Openness registry keys with the
AppDomain.CurrentDomain.AssemblyResolve event", never from a fixed installation path. Its two other rules
are already met or out of scope. Code must not assume the depth or order of result classes; the worker
flattens compiler messages generically. An application not rebuilt for V21.1 "will run without any
restrictions", while a rebuild needs "all Siemens.Engineering libraries of V21.1". Mixing modular
assemblies from different versions is not supported.

The registry follows that model. Each installed TIA Portal lists every API version it serves. On the
reference machine:

| Registry key under `HKLM\SOFTWARE\Siemens\Automation\Openness` | `Siemens.Engineering.Base` |
| --- | --- |
| `21.0\PublicAPI\21.0.0.0\net48` | `Portal V21\PublicAPI\V21\net48` |
| `21.1\PublicAPI\21.0.0.0\net48` | `Portal V21.1\PublicAPI\V21\net48` (V21 compatibility copy) |
| `21.1\PublicAPI\21.1.0.0\net48` | `Portal V21.1\PublicAPI\V21.1\net48` |

Each `21.<n>` key carries `PortalVersion=V21.<n>`. An installation's API copy attaches only to that
installation's Portals (F-0001 probe). TIA Portal V21 is the last major version. Later releases are V21.2,
V21.3, …, and their files continue the families `.ap21`, `.ap21_1`, `.ap21_2`, … (the same for `als`, `amc`,
`al`, `zap` and `zal`).

The fork hard-codes V21.1 in five places: one registry key, `_InstalledSW\TIAP21.1`, the default folder,
the running-Portal test that matches `\Portal V21.1\`, and extension constants. Each future V21.x would
need a code change, although Siemens' design lets this build run on it unchanged.

Upstream (`Czarnak/tia-portal-mcp`) builds against API 21.0.0.0. Its issue #290 and roadmap milestone
"M2 · TIA Portal V21.1" plan to detect V21.1 installations and use their V21 compatibility copy. The
reporter of #290 ran reads and network writes on a `.ap21_1` project that way.

## Decision

1. **The build target is unchanged.** The worker still compiles against API `21.1.0.0` (F-0001), the
   first API with `ProjectSaveMode`. The explicit `saveAsNewVersion` opt-ins (F-0003, F-0004) and the
   deterministic `Save(ProjectSaveMode.None)` depend on it. A later move to a newer API is a separate
   decision: recompile against all of its libraries and regenerate the stubs.
2. **The installation lookup goes through the registry.** The worker and the doctor read every
   `Openness\21.<n>\PublicAPI\21.1.0.0\net48` entry in both registry views. They select the newest
   `21.<n>` whose folder holds a `Siemens.Engineering.Base` of exactly `21.1.0.0`, and they load every
   Siemens assembly from that one folder. `TiaPortalOpennessDir` stays the explicit override with the same
   version check. The `_InstalledSW` key and the default folder remain fallbacks only when no Openness key
   qualifies.
3. **The selected installation defines the current version.** Its `PortalVersion` (`V21.<n>`) is the
   current minor. A running Portal is a target when its executable lies under that installation's root,
   not when its path contains `Portal V21.1`.
4. **`EngineeringFileExtensions` parses families.** A file kind is a stem plus major `21` plus an optional
   `_<n>` minor. Input accepts any family member; TIA Portal decides whether it opens it. Majors below 21
   stay on the pre-V21 upgrade path (F-0007). A major above 21 is a request-shape error.
5. **Version rules use the current minor:**
   - An older-minor project or library needs the explicit `saveAsNewVersion` opt-in, instead of
     "the file is exactly `.ap21`".
   - Produced archives use the current minor's archive form.
   - The upgrade rename keeps the stem and takes the current minor.
   - Verified on V21.1 only, with `.ap21` → `.ap21_1` and `.zap21` kept for V21 projects. Other minors stay
     documented as unverified until probed on that release.
6. **The change stays small.** It touches only fork-owned code: `OpennessApiTarget`, the worker
   `AssemblyResolver`, `TiaPortalInstallationLocator`, the doctor checks and `EngineeringFileExtensions`.
   Upstream files stay as they are. When upstream resolves #290, revisit how the two lookups relate at the
   next sync.

Rejected alternatives:
- **Return to upstream's V21 API build.** It would run on every V21.x through the compatibility copies, but
  without `ProjectSaveMode`. The explicit save choices of F-0003/F-0004 would be lost, and V21-API save
  behavior on V21.1 is unverified.
- **Add each new V21.x by hand.** One constant per release contradicts Siemens' runtime-resolution rule.
- **Accept any `.ap*` extension unparsed.** This loses the pre-V21 and older-minor distinctions that decide
  between upgrade and save.

## Consequences

- A future V21.x that serves API `21.1.0.0` works without a rebuild. The selection and the doctor name the
  installation and API folder used.
- With several V21.x installed, the newest one is used by default, and its Portals are the ones the worker
  can see. Attaching to an older V21.x needs `TiaPortalOpennessDir` pointing at that installation's
  `PublicAPI\V21.1\net48`.
- Behavior on an unreleased V21.x is predicted, not verified. This covers whether it serves API
  `21.1.0.0`, the upgrade rename and the archive names. The docs mark these points until a probe on that
  release confirms them.
- Tests cover the parser (families, minors, pre-V21 and above-21 refusal), the registry enumeration and
  selection with fake keys, and the version-dependent rules for a simulated V21.2.

## Evidence

- Registry layout and API-to-Portal visibility on the reference machine: F-0001 and
  [its probe evidence](../../superpowers/acceptance/reports/inputs/2026-12-09-v21-1-retarget-probe/README.md).
- Siemens TIA Portal V21.1 documentation: "Hints for writing long-term stable code", "Major changes for
  long-term stability in TIA Portal Openness V21.1" and "What's new in TIA Portal Openness" (readme for TIA
  Portal Openness, `docs.tia.siemens.cloud`, read 2026-12-16).
- Upstream issue [Czarnak/tia-portal-mcp#290](https://github.com/Czarnak/tia-portal-mcp/issues/290) and
  upstream `ROADMAP.md` milestone M2.
