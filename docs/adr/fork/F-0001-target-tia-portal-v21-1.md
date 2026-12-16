# F-0001: This fork targets the TIA Portal V21.1 Openness API

**Status:** Accepted; the installation lookup and the extension families are narrowed by
[F-0008](F-0008-v21x-installation-and-file-families.md)
**Decided:** 2026-12-09   **Recorded:** 2026-12-09
**Area:** platform
**Current home:** [Openness API target](../../ARCHITECTURE.md#openness-api-target-opennessapitarget).

## Context

The upstream server targets the TIA Portal V21 Openness API (assembly 21.0.0.0). The Jorgensen
Engineering fork works with projects created in TIA Portal V21.1 (`.ap21_1`). Native probes on a
machine with both versions installed (commit `29e5ad07`) showed that each API lists only its own
Portal version: the V21 API never sees a V21.1 Portal, and the V21.1 API never sees a V21 one.
A V21.1 installation also ships a V21 compatibility API (21.0.0.0), which attaches to V21.1 Portals
but exposes only the V21 surface. V21.1 adds `ProjectSaveMode`: a save that would require upgrading
a V21 project to the V21.1 format can be refused instead of performed silently.

## Decision

- The worker compiles and runs against the V21.1 API (21.1.0.0) only. One Siemens-free class names
  the target version, its installed folder, the registry values that locate it and the environment
  variables, for both the worker resolver and the doctor.
- An API folder qualifies only when its `Siemens.Engineering.Base` has exactly the target version,
  so neither a V21 installation nor the compatibility copy inside V21.1 is ever selected. The worker
  selects the folder once per process.
- The build reads only the version-neutral folder property; the former V21 property is ignored with
  a warning. The committed reference stubs carry the 21.1.0.0 identity, and package verification
  checks the worker's compiled reference.
- The worker saves projects and global libraries only with an explicit `ProjectSaveMode.None`.
  Upgrading a V21 project to the V21.1 format is a separate, explicit caller decision.
- Input accepts both engineering-file extension families; produced archive names use the V21.1
  extensions.
- The change stays in the fork and is not proposed upstream; version-neutral parts can be.

## Rejected alternatives

- **Use the V21 compatibility API inside V21.1.** It attaches to V21.1 Portals without recompiling,
  but keeps the V21 surface and does not meet the goal of building on the current API.
- **Support V21 and V21.1 with two worker builds.** This doubles the stubs, packaging, CI and live
  acceptance for a version the fork does not use.
- **Keep honoring the V21 folder property at build time.** MSBuild imports environment variables as
  properties, so a leftover V21 folder could silently produce a worker bound to 21.0.0.0, which then
  fails at runtime.

## Consequences

- Machines with only TIA Portal V21 are unsupported. The doctor reports a version mismatch in the
  API folder and warns when only Portals of another version are running.
- Native-behavior guards that rest on V21 evidence stay in place until re-qualified on V21.1.
- Upstream merges regenerate the reference stubs when they conflict; the routine is in
  [building from source](../../development/building.md#merging-upstream).
- `.ap21` projects remain accepted input, but their behavior in V21.1 is unqualified, including
  whether saving them requires an upgrade.
